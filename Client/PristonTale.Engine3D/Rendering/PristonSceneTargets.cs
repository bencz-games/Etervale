using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.Rendering.Post;

namespace PristonTale.Engine3D.Rendering;

// The HDR scene: a HalfVector4 colour target with depth, drawn by the renderer and by the effects after it, then
// composed into the caller's target through the post chain (Post/PristonPostProcessor). With MSAA the colour target is
// multisampled (Vulkan resolves float targets). With temporal anti-aliasing it is single-sampled and a second target
// takes the opaque surfaces' screen motion and depths (HalfVector4: uv motion, previous view depth, view depth), bound
// with the colour as MRT for the opaque passes (BindTemporal) and left out for blended passes (Bind).
// With the depth pre-pass (single-sampled scenes) two more targets take the opaque surfaces' linear view depth (R32F)
// and world normal (RGBA8) for the screen-space occlusion (Post/PristonScreenOcclusion); the pre-pass shares the
// colour target's depth buffer, so the lit pass shades each pixel once (BindPrepass).
// The caller's render targets and viewport are captured when the scene begins and restored when it is composed, so the
// scene can be drawn into the back buffer or any 8-bit target. With temporal anti-aliasing and a viewport covering the
// caller's target the scene may render at a share of its size (Begin's scale, ClientSettings.RenderScale): its targets
// and its viewport (Viewport) are the caller's scaled, and the temporal resolve reconstructs the caller's size before
// the post chain. The sky dome is composed display-referred in its own
// target (its layers are authored for sRGB blending, so its values are sRGB codes; half floats keep its slow gradients
// from banding) and decoded behind the scene (Shaders/Passes/SkyComposite.fx), which also fills the temporal targets;
// the realistic sky draws into the scene targets itself (PristonPhysicalSky.DrawScene).
internal sealed class PristonSceneTargets : IDisposable
{
    public const string SkyCompositeAsset = "Effects/SkyComposite";

    private readonly GraphicsDevice _device;
    private readonly PristonFullscreenTriangle _triangle;
    private readonly Effect _skyComposite;
    private readonly EffectTechnique _skyTechnique;
    private readonly EffectTechnique _backgroundTechnique;
    private readonly EffectParameter _skyColor;
    private readonly EffectParameter _skyExposure;
    private readonly EffectParameter _skySourceRect;
    private readonly EffectParameter _backgroundRadiance;
    private readonly PristonPostProcessor _post;
    private readonly PristonTemporalAntiAliasing _temporal;
    private readonly PristonBoundTargets _callerTargets = new();
    private readonly RenderTargetBinding[] _temporalBinding = new RenderTargetBinding[2];
    private readonly RenderTargetBinding[] _prepassBinding = new RenderTargetBinding[3];
    private readonly RenderTargetBinding[] _prepassTemporalBinding = new RenderTargetBinding[4];
    private readonly Action _bindCaller;

    // Bind as a delegate made once, for the passes that rebind the scene after their own targets.
    public Action BindAction { get; }
    private Viewport _callerViewport;
    private Viewport _sceneViewport;
    private int _outputWidth;
    private int _outputHeight;
    private bool _temporalUpscale;
    private RenderTarget2D _color;
    private RenderTarget2D _motion;
    private RenderTarget2D _linearDepth;
    private RenderTarget2D _normals;
    private RenderTarget2D _sky;
    private int _requestedSamples;

    public PristonSceneTargets(GraphicsDevice device, ContentManager content, IClientLog log)
    {
        _device = device;
        _triangle = new PristonFullscreenTriangle(device);
        _skyComposite = PristonShaderLibrary.LoadRequired(content, SkyCompositeAsset, log);
        _skyTechnique = _skyComposite.Techniques["SkyComposite"];
        _backgroundTechnique = _skyComposite.Techniques["Background"];
        _skyColor = _skyComposite.Parameters["SkyColor"];
        _skyExposure = _skyComposite.Parameters["SkyExposure"];
        _skySourceRect = _skyComposite.Parameters["SkySourceRect"];
        _backgroundRadiance = _skyComposite.Parameters["BackgroundRadiance"];
        _post = new PristonPostProcessor(device, content, log, _triangle);
        _temporal = new PristonTemporalAntiAliasing(device, _triangle,
            PristonShaderLibrary.LoadRequired(content, PristonTemporalAntiAliasing.Asset, log));
        _bindCaller = BindCaller;
        BindAction = Bind;
    }

    public bool Active { get; private set; }

    public int EffectiveMultiSampleCount => _color?.MultiSampleCount ?? 0;

    // True while the scene keeps motion and depth targets for the temporal resolve.
    public bool Temporal => _motion is not null;

    public int Width => _color?.Width ?? 0;

    public int Height => _color?.Height ?? 0;

    public PristonPostProcessor Post => _post;

    public PristonFullscreenTriangle Triangle => _triangle;

    // True while the scene keeps the pre-pass targets (linear depth and normals).
    public bool Prepass => _linearDepth is not null;

    public Texture2D LinearDepth => _linearDepth;

    public RenderTarget2D Color => _color;

    public Texture2D Normals => _normals;

    // Binds the scene target in place of the caller's, at the caller's target size and viewport times scale (temporal
    // only; 1 otherwise).
public void Begin(
    int multiSampleCount,
    bool temporal,
    bool prepass = false,
    int scalePercent = 100,
    float scale = 1f)
{
    _callerTargets.Save(_device);
    _callerViewport = _device.Viewport;
    _sceneViewport = _callerViewport;

    int width;
    int height;

    if (_callerTargets.First is { } target)
    {
        width = target.Width;
        height = target.Height;
    }
    else
    {
        var parameters = _device.PresentationParameters;
        width = parameters.BackBufferWidth;
        height = parameters.BackBufferHeight;
    }

    _outputWidth = Math.Max(width, 1);
    _outputHeight = Math.Max(height, 1);

    var whole = _callerViewport.X == 0
        && _callerViewport.Y == 0
        && _callerViewport.Width == _outputWidth
        && _callerViewport.Height == _outputHeight;

    scale = temporal && whole
        ? Math.Clamp(scale, ClientSettings.MinRenderScale / 100f, 1f)
        : 1f;

    _temporalUpscale = temporal && whole && scale < 1f;

    int sceneWidth = _outputWidth;
    int sceneHeight = _outputHeight;

    if (_temporalUpscale)
    {
        sceneWidth = Math.Max(
            1, (int)MathF.Round(_outputWidth * scale));

        sceneHeight = Math.Max(
            1, (int)MathF.Round(_outputHeight * scale));
    }
    else if (whole && _device.RenderTargetCount == 0)
    {
        sceneWidth = SceneRenderScale.Dimension(
            _outputWidth, scalePercent);

        sceneHeight = SceneRenderScale.Dimension(
            _outputHeight, scalePercent);
    }

    _sceneViewport =
        sceneWidth == _outputWidth && sceneHeight == _outputHeight
        ? _callerViewport
        : new Viewport(
            0, 0, sceneWidth, sceneHeight,
            _callerViewport.MinDepth,
            _callerViewport.MaxDepth);

    var samples = temporal || prepass ? 0 : multiSampleCount;

    EnsureTargets(
        sceneWidth,
        sceneHeight,
        samples,
        temporal,
        prepass && samples == 0);

    _device.SetRenderTarget(_color);
    _device.Viewport = _sceneViewport;
    Active = true;
}


    // The scene's viewport: the caller's, scaled with the scene.
    public Viewport Viewport => _sceneViewport;

    // The scene's share of the caller's width (1 unless a temporal scene renders smaller).
    public float Scale => _outputWidth > 0 ? (float)Width / _outputWidth : 1f;

    // The caller's target size, which the composed scene fills.
    public int OutputWidth => _outputWidth;

    public int OutputHeight => _outputHeight;

    // Binds the colour target alone (blended passes, effects) after an off-screen pass inside the frame.
    public void Bind()
    {
        _device.SetRenderTarget(_color);
        _device.Viewport = _sceneViewport;
    }

    // Binds colour, motion and depth for the opaque passes; the colour alone without temporal targets.
    public void BindTemporal()
    {
        if (_motion is null)
        {
            Bind();
            return;
        }

        _device.SetRenderTargets(_temporalBinding);
        _device.Viewport = _sceneViewport;
    }

    // Binds the pre-pass targets: the colour (its depth buffer; the pre-pass masks its colour writes), linear depth,
    // normals and, with temporal anti-aliasing, the motion. The linear depth is cleared to the sky's depth first.
    public void BindPrepass()
    {
        _device.SetRenderTarget(_linearDepth);
        _device.Clear(ClearOptions.Target, new Vector4(SkyDepth), 1f, 0);
        _device.SetRenderTargets(_motion is null ? _prepassBinding : _prepassTemporalBinding);
        _device.Viewport = _sceneViewport;
    }

    internal const float SkyDepth = 65000f;

    // Binds the sky target, cleared to the sRGB colour behind the dome, for the dome's layers.
    public void BeginSky(Color background)
    {
        if (_sky is null || _sky.Width != _color.Width || _sky.Height != _color.Height)
        {
            _sky?.Dispose();
            _sky = new RenderTarget2D(_device, _color.Width, _color.Height, false, SurfaceFormat.HalfVector4, DepthFormat.None, 0,
                RenderTargetUsage.PreserveContents);
        }

        _device.SetRenderTarget(_sky);
        _device.Viewport = _sceneViewport;
        _device.Clear(background);
    }

    // Starts the scene: binds colour and motion (BindTemporal) and clears depth (PristonDepth). The scene's colour is
    // then filled by Fill or by the realistic sky (PristonPhysicalSky.DrawScene).
    public void BeginScene()
    {
        BindTemporal();
        _device.Clear(ClearOptions.DepthBuffer, Vector4.Zero, PristonDepth.Clear, 0);
    }

    // Fills every scene target bound by BeginScene with the sky dome composed by BeginSky (sky true) or a flat radiance,
    // behind everything.
    public void Fill(bool sky, float displayScale, Vector3 backgroundRadiance)
    {
        _device.BlendState = BlendState.Opaque;
        _skyComposite.CurrentTechnique = sky ? _skyTechnique : _backgroundTechnique;
        if (sky)
        {
            _skyColor.SetValue(_sky);
        }

        _skyExposure.SetValue(displayScale);
        _skySourceRect.SetValue(SourceRect(_sceneViewport, _color.Width, _color.Height));
        _backgroundRadiance.SetValue(backgroundRadiance);
        _triangle.Draw(_skyComposite);
    }

    private static Vector4 SourceRect(Viewport viewport, int width, int height) => new(
        (float)viewport.X / width,
        (float)viewport.Y / height,
        (float)viewport.Width / width,
        (float)viewport.Height / height);

    // Resolves the scene (temporal resolve when on), runs the post chain and writes the display image into the caller's
    // targets over the caller's viewport.
 public void Compose(
    in PristonPostFrame frame,
    in PristonTemporalFrame temporal,
    PristonFrameProfiler profiler)
{
    if (!Active)
    {
        return;
    }

    Active = false;

    Texture2D scene = _color;
    var sourceViewport = _sceneViewport;

    if (_motion is not null)
    {
        profiler?.Begin(RenderSection.Temporal);

        scene = _temporal.Resolve(
            _color,
            _motion,
            temporal,
            _temporalUpscale ? _outputWidth : _color.Width,
            _temporalUpscale ? _outputHeight : _color.Height);

        if (_temporalUpscale)
        {
            sourceViewport = _callerViewport;
        }

        profiler?.End(RenderSection.Temporal);
    }

    _post.Profiler = profiler;

    _post.Process(
        scene,
        frame with
        {
            SourceRect = SourceRect(
                sourceViewport, scene.Width, scene.Height),
            Viewport = _callerViewport
        },
        _bindCaller);
}

    public void InvalidateHistory() => _temporal.Invalidate();

    private void BindCaller()
    {
        _callerTargets.Restore(_device);
        _device.Viewport = _callerViewport;
    }

    private void EnsureTargets(int width, int height, int multiSampleCount, bool temporal, bool prepass)
    {
        var sizeMatches = _color is not null && _color.Width == width && _color.Height == height;
        if (sizeMatches && _requestedSamples == multiSampleCount && (_motion is not null) == temporal && (_linearDepth is not null) == prepass)
        {
            return;
        }

        _color?.Dispose();
        _motion?.Dispose();
        _linearDepth?.Dispose();
        _normals?.Dispose();
        _motion = null;
        _linearDepth = null;
        _normals = null;
        // PreserveContents: MonoGame clears a DiscardContents target whenever it is bound, which would open a render
        // pass (and waste a clear) on every rebind inside the frame; the scene is filled explicitly instead.
        var supportedSamples = _device.GetSupportedRenderTarget2DMultiSampleCount(SurfaceFormat.HalfVector4, PristonDepth.Format, multiSampleCount);
        _color = new RenderTarget2D(
            _device,
            width,
            height,
            false,
            SurfaceFormat.HalfVector4,
            PristonDepth.Format,
            supportedSamples,
            RenderTargetUsage.PreserveContents);
        _requestedSamples = multiSampleCount;
        if (temporal)
        {
            _motion = new RenderTarget2D(_device, width, height, false, SurfaceFormat.HalfVector4, DepthFormat.None, 0,
                RenderTargetUsage.PreserveContents);
            _temporalBinding[0] = new RenderTargetBinding(_color);
            _temporalBinding[1] = new RenderTargetBinding(_motion);
            _temporal.Invalidate();
        }

        if (prepass)
        {
            _linearDepth = new RenderTarget2D(_device, width, height, false, SurfaceFormat.Single, DepthFormat.None, 0,
                RenderTargetUsage.PreserveContents);
            _normals = new RenderTarget2D(_device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0,
                RenderTargetUsage.PreserveContents);
            _prepassBinding[0] = new RenderTargetBinding(_color);
            _prepassBinding[1] = new RenderTargetBinding(_linearDepth);
            _prepassBinding[2] = new RenderTargetBinding(_normals);
            _prepassTemporalBinding[0] = _prepassBinding[0];
            _prepassTemporalBinding[1] = _prepassBinding[1];
            _prepassTemporalBinding[2] = _prepassBinding[2];
            _prepassTemporalBinding[3] = temporal ? new RenderTargetBinding(_motion) : _prepassBinding[2];
        }

        _post.Exposure.Snap();
    }

    public void Dispose()
    {
        _color?.Dispose();
        _motion?.Dispose();
        _linearDepth?.Dispose();
        _normals?.Dispose();
        _sky?.Dispose();
        _post.Dispose();
        _temporal.Dispose();
        _triangle.Dispose();
        _skyComposite.Dispose();
    }
}
