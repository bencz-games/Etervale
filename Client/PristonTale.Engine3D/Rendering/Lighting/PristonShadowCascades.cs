using Microsoft.Xna.Framework;

namespace PristonTale.Engine3D.Rendering.Lighting;

// Stabilized cascaded shadow maps of the sun (or the moon): the view frustum split by view depth (the practical
// scheme: a blend of logarithmic and uniform splits), each slice enclosed in its bounding sphere, so a cascade's size
// does not change as the camera turns, and its light-space position moved by whole texels only, so shadow edges do not
// crawl as the camera moves (FollowFocus). The cascades share one atlas (a 2x2 grid of tiles from two cascades up). Far cascades
// refresh less often than near ones (UpdateMask).
internal sealed class PristonShadowCascades
{
    public const int MaxCascades = 4;
    // View depth covered by the shadows and the share of logarithmic splits.
    public const float ShadowDistance = 9000f;
    public const float NearDepth = 60f;
    private const float SplitLambda = 0.8f;
    // Casters up to this far beyond a cascade's sphere toward the light still cast into it (towers, cliffs).
    private const float CasterReach = 4000f;

    private readonly Matrix[] _viewProjections = new Matrix[MaxCascades];
    private readonly Vector4[] _atlasRects = new Vector4[MaxCascades];
    private readonly float[] _texelWorldSizes = new float[MaxCascades];
    private readonly float[] _depthRanges = new float[MaxCascades];
    private readonly float[] _splits = new float[MaxCascades];
    private readonly FocusSnap[] _snaps = new FocusSnap[MaxCascades];
    private readonly ReceiverFootprint[] _footprints = new ReceiverFootprint[MaxCascades];
    private readonly Vector3[] _fittedEyes = new Vector3[MaxCascades];
    private readonly float[] _receiverNears = new float[MaxCascades];
    private readonly bool[] _fitted = new bool[MaxCascades];
    // The share of a slice, at its far end, that also reads the next cascade (Shading.hlsli CascadeBlendBand).
    private const float BlendBand = 0.12f;
    // Texels a receiver's sample reaches around its point: the PCSS disk (9) and the tent clamp (6.5), the normal offset
    // (2.4) and a margin (Shading.hlsli).
    private const float FilterReachTexels = 24f;
    // How far the eye may move from where a cascade was fitted before it is refitted (EyeMoved): within it, a receiver
    // that reads the cascade stays at least its near depth less this from the fitted eye (ReachesReceivers).
    public const float EyeTravel = 100f;

    // Where a cascade's receivers lie for its light: its view (the light's LookAt), the light-space rectangle their samples
    // reach and the farthest receiver from the light. A caster outside the rectangle, or entirely beyond that depth,
    // shadows none of them. SlicePlanes (inward normal xyz, offset w: inside where dot(n, p) + w >= 0), when given, bound
    // the camera slice itself, widened by the filter's reach: a caster wholly outside one of them, whose shadow (swept
    // along Travel, the light's direction) never turns toward its inside, shadows none of the slice's receivers either.
    internal readonly record struct ReceiverFootprint(Matrix LightView, Vector2 Min, Vector2 Max, float FarthestDepth,
        Vector4[] SlicePlanes = null, Vector3 Travel = default)
    {
        public bool Shadows(BoundingBox caster)
        {
            if (SlicePlanes is not null && OutsideSlice(caster))
            {
                return false;
            }

            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? caster.Min.X : caster.Max.X,
                    (corner & 2) == 0 ? caster.Min.Y : caster.Max.Y,
                    (corner & 4) == 0 ? caster.Min.Z : caster.Max.Z);
                var p = Vector3.Transform(point, LightView);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            // LookAt views along -z: a point's depth from the light is -z.
            return max.X >= Min.X && min.X <= Max.X && max.Y >= Min.Y && min.Y <= Max.Y && -max.Z <= FarthestDepth;
        }

        private bool OutsideSlice(BoundingBox caster)
        {
            foreach (var plane in SlicePlanes)
            {
                var normal = new Vector3(plane.X, plane.Y, plane.Z);
                if (Vector3.Dot(normal, Travel) > 0f)
                {
                    continue;
                }

                // The box's corner farthest along the normal: when even it lies outside, the whole box does.
                var corner = new Vector3(
                    normal.X >= 0f ? caster.Max.X : caster.Min.X,
                    normal.Y >= 0f ? caster.Max.Y : caster.Min.Y,
                    normal.Z >= 0f ? caster.Max.Z : caster.Min.Z);
                if (Vector3.Dot(normal, corner) + plane.W < 0f)
                {
                    return true;
                }
            }

            return false;
        }
    }
    private uint _refreshCount;

    internal struct FocusSnap
    {
        public bool Valid;
        public Vector3 Previous;
        public float WorldPerTexel;
        public double ResidualX;
        public double ResidualY;
    }

    public int Count { get; private set; } = MaxCascades;

    // The shaders always read MaxCascades: the slots past Count repeat the last cascade.
    public int Padded(int slot) => Math.Min(slot, Count - 1);
    public int AtlasSize { get; private set; }
    public int TileSize => Count == 1 ? AtlasSize : AtlasSize / 2;
    public IReadOnlyList<Matrix> ViewProjections => _viewProjections;
    public IReadOnlyList<Vector4> AtlasRects => _atlasRects;
    public IReadOnlyList<float> TexelWorldSizes => _texelWorldSizes;
    public IReadOnlyList<float> DepthRanges => _depthRanges;

    // The receivers of each cascade at its last fit (Fit): valid to cull casters only while the camera is the one fitted.
    public IReadOnlyList<ReceiverFootprint> Footprints => _footprints;

    // Far view depth of each cascade.
    public IReadOnlyList<float> Splits => _splits;

    public void Configure(int count, int atlasSize)
    {
        Count = Math.Clamp(count, 1, MaxCascades);
        AtlasSize = atlasSize;
        for (var cascade = 0; cascade < MaxCascades; cascade++)
        {
            _atlasRects[cascade] = Count == 1
                ? new Vector4(0f, 0f, 1f, 1f)
                : new Vector4(cascade % 2 * 0.5f, cascade / 2 * 0.5f, 0.5f, 0.5f);
        }

        for (var cascade = 0; cascade < Count; cascade++)
        {
            _splits[cascade] = SplitDepth(cascade + 1, Count);
        }

        for (var cascade = Count; cascade < MaxCascades; cascade++)
        {
            _splits[cascade] = _splits[Count - 1];
        }

        _refreshCount = 0;
        Array.Clear(_snaps);
        Array.Clear(_fitted);
    }

    // Practical split scheme (Zhang et al. 2006): lambda * logarithmic + (1 - lambda) * uniform.
    public static float SplitDepth(int index, int count)
    {
        var t = (float)index / count;
        var logarithmic = NearDepth * MathF.Pow(ShadowDistance / NearDepth, t);
        var uniform = NearDepth + (ShadowDistance - NearDepth) * t;
        return MathHelper.Lerp(uniform, logarithmic, SplitLambda);
    }

    // The near cascades: redrawn every frame between refreshes, so the actors in them cast from their current pose.
    public const int NearMask = 0b0011;
    // Above SecondCascadeHalfRateFps the second cascade redraws on every other frame instead, still at least 60 times a
    // second, while the first keeps every frame; below LeaveHalfRateFps it is back to every frame (the gap keeps a frame
    // rate near the threshold from switching back and forth). The frame rate is smoothed over about 20 frames.
    public const float SecondCascadeHalfRateFps = 125f;
    public const float LeaveHalfRateFps = 115f;
    private const float FrameSmoothing = 0.05f;
    private float _smoothedFrameSeconds;
    private bool _secondHalfRate;
    // Entering the half rate: the second cascade's last draw was culled to that frame's receivers, so the next frame
    // redraws it whole before it is kept for a frame.
    private bool _secondRedrawDue;

    // Takes a frame's duration (seconds) into the smoothed frame rate that decides the second cascade's rate.
    public void ObserveFrame(float seconds)
    {
        if (!(seconds > 0f) || !float.IsFinite(seconds))
        {
            return;
        }

        _smoothedFrameSeconds = _smoothedFrameSeconds > 0f ? MathHelper.Lerp(_smoothedFrameSeconds, seconds, FrameSmoothing) : seconds;
        var fps = 1f / _smoothedFrameSeconds;
        var halfRate = _secondHalfRate ? fps >= LeaveHalfRateFps : fps > SecondCascadeHalfRateFps;
        _secondRedrawDue |= halfRate && !_secondHalfRate;
        _secondHalfRate = halfRate;
    }

    // The cascades redrawn on every frame (only these may be culled to one frame's receivers), and those a frame redraws
    // between refreshes: the second cascade on every other frame while the frame rate is high.
    public int EveryFrameMask => _secondHalfRate ? 0b0001 : NearMask;

    public int NearMaskFor(uint frame)
    {
        if (_secondRedrawDue)
        {
            _secondRedrawDue = false;
            return NearMask;
        }

        return _secondHalfRate && frame % 2 == 0 ? 0b0001 : NearMask;
    }

    // The cascades this refresh updates: the first every time, the second every time or, at a high frame rate, on odd
    // refreshes (NearMaskFor), the third every second (even) and the fourth every fourth refresh, on an odd one, so no
    // refresh draws more than three tiles. A full refresh (teleports, a new light direction) updates all.
    public int UpdateMask(bool full)
    {
        var refresh = _refreshCount++;
        if (full)
        {
            return (1 << Count) - 1;
        }

        var mask = NearMaskFor(refresh);
        if (refresh % 2 == 0)
        {
            mask |= 0b0100;
        }

        if (refresh % 4 == 1)
        {
            mask |= 0b1000;
        }

        return mask & ((1 << Count) - 1);
    }

    // Fits a cascade to the camera slice [near split, far split] for a light travelling along lightDirection.
    public void Fit(int cascade, Matrix cameraView, Matrix cameraProjection, Vector3 lightDirection)
    {
        var near = cascade == 0 ? NearDepth * 0.5f : _splits[cascade - 1];
        var far = _splits[cascade];
        var inverseView = Matrix.Invert(cameraView);
        var eye = inverseView.Translation;
        var forward = Vector3.Normalize(-new Vector3(inverseView.M31, inverseView.M32, inverseView.M33));
        var tanX = 1f / cameraProjection.M11;
        var tanY = 1f / cameraProjection.M22;
        var k2 = tanX * tanX + tanY * tanY;
        // The smallest sphere around the slice, centred on the view axis.
        var t = MathF.Min((near + far) * 0.5f * (1f + k2), far);
        var radius = MathF.Sqrt(MathF.Max((far - t) * (far - t) + far * far * k2, (t - near) * (t - near) + near * near * k2));
        // Quantized so the cascade's texel size never changes between frames.
        radius = MathF.Ceiling(radius / 16f) * 16f;
        var direction = Vector3.Normalize(lightDirection);
        var up = MathF.Abs(Vector3.Dot(direction, Vector3.Up)) > 0.95f ? Vector3.Forward : Vector3.Up;
        var depthRange = 2f * radius + CasterReach;
        var centre = FollowFocus(ref _snaps[cascade], eye + forward * t, direction, up, 2f * radius / TileSize);
        var view = Matrix.CreateLookAt(centre - direction * (radius + CasterReach), centre, up);
        var projection = Matrix.CreateOrthographic(2f * radius, 2f * radius, 0f, depthRange);
        _viewProjections[cascade] = view * projection;
        _texelWorldSizes[cascade] = 2f * radius / TileSize;
        _depthRanges[cascade] = depthRange;
        _fittedEyes[cascade] = eye;
        _receiverNears[cascade] = ReceiverNear(cascade);
        _fitted[cascade] = true;
        _footprints[cascade] = Footprint(cascade, view, eye, forward, inverseView, tanX, tanY, direction);
    }

    // The light-space footprint of the cascade's receivers: the camera slice it is chosen for (from view depth 0 for the
    // first, Shading.hlsli SunShadow) and the previous slice's blend band, which reads it too, widened by the filter's reach.
    private ReceiverFootprint Footprint(int cascade, Matrix lightView, Vector3 eye, Vector3 forward, Matrix inverseView, float tanX, float tanY,
        Vector3 travel)
    {
        var right = Vector3.Normalize(new Vector3(inverseView.M11, inverseView.M12, inverseView.M13));
        var upward = Vector3.Normalize(new Vector3(inverseView.M21, inverseView.M22, inverseView.M23));
        var near = ReceiverNear(cascade);
        var far = _splits[cascade];
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        var farthest = float.MinValue;
        foreach (var depth in (ReadOnlySpan<float>)[near, far])
        {
            for (var corner = 0; corner < 4; corner++)
            {
                var x = (corner & 1) == 0 ? -tanX : tanX;
                var y = (corner & 2) == 0 ? -tanY : tanY;
                var point = Vector3.Transform(eye + (forward + right * x + upward * y) * depth, lightView);
                min = Vector2.Min(min, new Vector2(point.X, point.Y));
                max = Vector2.Max(max, new Vector2(point.X, point.Y));
                farthest = MathF.Max(farthest, -point.Z);
            }
        }

        var reach = _texelWorldSizes[cascade] * FilterReachTexels;
        // The slice's planes: its near and far view depths and the four sides through the eye, each moved out by the reach.
        Vector3 Ray(float x, float y) => forward + right * (x * tanX) + upward * (y * tanY);
        Vector4 Side(Vector3 a, Vector3 b)
        {
            var normal = Vector3.Normalize(Vector3.Cross(a, b));
            normal = Vector3.Dot(normal, forward) < 0f ? -normal : normal;
            return new Vector4(normal, -Vector3.Dot(normal, eye) + reach);
        }

        Vector4[] planes =
        [
            new(forward, -Vector3.Dot(forward, eye) - near + reach),
            new(-forward, Vector3.Dot(forward, eye) + far + reach),
            Side(Ray(-1f, -1f), Ray(-1f, 1f)),
            Side(Ray(1f, -1f), Ray(1f, 1f)),
            Side(Ray(-1f, -1f), Ray(1f, -1f)),
            Side(Ray(-1f, 1f), Ray(1f, 1f)),
        ];
        return new ReceiverFootprint(lightView, min - new Vector2(reach), max + new Vector2(reach), farthest + reach, planes, travel);
    }

    // The least view depth that reads the cascade: its slice's start, less the previous slice's blend band (Shading.hlsli
    // SunShadow; the volumetric march reads a cascade only from its split on).
    private float ReceiverNear(int cascade)
    {
        if (cascade == 0)
        {
            return 0f;
        }

        var start = _splits[cascade - 1];
        return start - (start - (cascade == 1 ? 0f : _splits[cascade - 2])) * BlendBand;
    }

    // Whether the eye has moved more than EyeTravel from where the cascade was last fitted.
    public bool EyeMoved(int cascade, Vector3 eye) => _fitted[cascade] && Vector3.DistanceSquared(eye, _fittedEyes[cascade]) > EyeTravel * EyeTravel;

    // Whether a caster can shadow a receiver that reads the cascade, whatever way the camera turns until its next refit.
    // A receiver reads it only at a view depth of its near or more, so (view depth never exceeding the distance to the eye,
    // and the eye staying within EyeTravel of where it was fitted) at least near - EyeTravel from the fitted eye. The
    // caster's shadow lies in its box swept along the light (travel, a unit vector) down to the lowest receiver, widened by
    // the filter's reach: when every point of that lies nearer the fitted eye, the cascade's receivers never see it.
    public bool ReachesReceivers(int cascade, BoundingBox caster, Vector3 travel, float lowestReceiver)
    {
        var near = _receiverNears[cascade] - EyeTravel;
        if (cascade == 0 || !_fitted[cascade] || near <= 0f || travel.Y > -0.05f)
        {
            return true;
        }

        var reach = _texelWorldSizes[cascade] * FilterReachTexels;
        var sweep = travel * MathF.Max((caster.Max.Y - lowestReceiver) / -travel.Y, 0f);
        var eye = _fittedEyes[cascade];
        var farthest = MathF.Max(FarthestCorner(caster, eye), FarthestCorner(new BoundingBox(caster.Min + sweep, caster.Max + sweep), eye));
        return farthest + reach >= near;
    }

    private static float FarthestCorner(BoundingBox box, Vector3 point)
    {
        var x = MathF.Max(MathF.Abs(box.Min.X - point.X), MathF.Abs(box.Max.X - point.X));
        var y = MathF.Max(MathF.Abs(box.Min.Y - point.Y), MathF.Abs(box.Max.Y - point.Y));
        var z = MathF.Max(MathF.Abs(box.Min.Z - point.Z), MathF.Abs(box.Max.Z - point.Z));
        return MathF.Sqrt(x * x + y * y + z * z);
    }

    // The cascade's centre: the focus moved back by the sub-texel part of how far the focus has travelled across the
    // light, so the centre advances by whole texels and a still receiver keeps its place in the texel grid. The grid is
    // anchored at the focus, never at a far world anchor, so a turn of the sun pivots it about the characters and leaves
    // still shadow edges in place.
    internal static Vector3 FollowFocus(ref FocusSnap snap, Vector3 focus, Vector3 direction, Vector3 up, float worldPerTexel)
    {
        var right = Vector3.Normalize(Vector3.Cross(up, -direction));
        var lightUp = Vector3.Cross(-direction, right);
        if (!snap.Valid || snap.WorldPerTexel != worldPerTexel)
        {
            snap = new FocusSnap { Valid = true, Previous = focus, WorldPerTexel = worldPerTexel };
        }

        var moved = focus - snap.Previous;
        snap.ResidualX += Vector3.Dot(moved, right) / worldPerTexel;
        snap.ResidualY += Vector3.Dot(moved, lightUp) / worldPerTexel;
        snap.ResidualX -= Math.Floor(snap.ResidualX + 0.5);
        snap.ResidualY -= Math.Floor(snap.ResidualY + 0.5);
        snap.Previous = focus;
        return focus - right * (float)(snap.ResidualX * worldPerTexel) - lightUp * (float)(snap.ResidualY * worldPerTexel);
    }

    // The pixel rectangle of a cascade's tile in the atlas.
    public Rectangle TileRectangle(int cascade)
    {
        var rect = _atlasRects[cascade];
        return new Rectangle((int)(rect.X * AtlasSize), (int)(rect.Y * AtlasSize), TileSize, TileSize);
    }
}
