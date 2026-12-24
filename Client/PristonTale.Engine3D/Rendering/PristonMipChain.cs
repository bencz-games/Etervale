using System.Buffers;
using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Numerics;

namespace PristonTale.Engine3D.Rendering;

// Builds a full mip chain on the CPU. Colour is averaged in linear light and weighted by alpha so transparent
// texels do not bleed their key colour into visible edges. Cutout textures keep the base level's alpha-test
// coverage on every level (Castaño 2010), otherwise box-filtered alpha erodes foliage below the cutoff at range.
internal static class PristonMipChain
{
    private const int LinearToSrgbSteps = 16384;
    private const int CoverageSearchIterations = 12;
    private const float MaxCoverageScale = 8f;
    private static readonly float[] SrgbToLinearTable = BuildSrgbToLinear();
    private static readonly byte[] LinearToSrgbTable = BuildLinearToSrgb();

    // Chains of up to 1024x1024 texels share pooled working buffers (16 MB each at most); a larger texture allocates its
    // own, so the pool never keeps the buffers of the few large ones.
    private const int PooledTexels = 1024 * 1024;

    public static Color[][] Build(Color[] pixels, int width, int height, byte alphaCutoff)
    {
        var levels = new Color[LevelCount(width, height)][];
        levels[0] = pixels;
        var baseCoverage = alphaCutoff == 0 ? -1f : Coverage(pixels, alphaCutoff);
        var preserveCoverage = baseCoverage is > 0f and < 1f;
        var premultipliedBuffer = RentTexels(pixels.Length);
        var straightBuffer = RentTexels(pixels.Length);
        try
        {
            var premultiplied = ToLinear(pixels, premultipliedBuffer, premultiply: true);
            var straight = ToLinear(pixels, straightBuffer, premultiply: false);
            for (var level = 1; level < levels.Length; level++)
            {
                var nextWidth = Math.Max(1, width / 2);
                var nextHeight = Math.Max(1, height / 2);
                premultiplied = Downsample(premultiplied, width, height, nextWidth, nextHeight);
                straight = Downsample(straight, width, height, nextWidth, nextHeight);
                var alphaScale = preserveCoverage ? FindCoverageScale(premultiplied, baseCoverage, alphaCutoff) : 1f;
                levels[level] = ToColors(premultiplied, straight, alphaScale);
                width = nextWidth;
                height = nextHeight;
            }
        }
        finally
        {
            ReturnTexels(premultipliedBuffer);
            ReturnTexels(straightBuffer);
        }

        return levels;
    }

    // A chain of data rather than colour (roughness, metallic, occlusion): the stored values averaged as they are.
    public static Color[][] BuildData(Color[] pixels, int width, int height)
    {
        var levels = new Color[LevelCount(width, height)][];
        levels[0] = pixels;
        var buffer = RentTexels(pixels.Length);
        try
        {
            var texels = buffer.AsSpan(0, pixels.Length);
            for (var index = 0; index < pixels.Length; index++)
            {
                texels[index] = pixels[index].ToVector4();
            }

            for (var level = 1; level < levels.Length; level++)
            {
                var nextWidth = Math.Max(1, width / 2);
                var nextHeight = Math.Max(1, height / 2);
                texels = Downsample(texels, width, height, nextWidth, nextHeight);
                var colours = new Color[texels.Length];
                for (var index = 0; index < colours.Length; index++)
                {
                    colours[index] = new Color(texels[index]);
                }

                levels[level] = colours;
                width = nextWidth;
                height = nextHeight;
            }
        }
        finally
        {
            ReturnTexels(buffer);
        }

        return levels;
    }

    // A chain of sRGB colour averaged in linear light beside an alpha of data (another map packed in it) averaged as
    // stored; neither weights the other.
    public static Color[][] BuildColourAndData(Color[] pixels, int width, int height)
    {
        var levels = new Color[LevelCount(width, height)][];
        levels[0] = pixels;
        var buffer = RentTexels(pixels.Length);
        try
        {
            var texels = ToLinear(pixels, buffer, premultiply: false);
            for (var level = 1; level < levels.Length; level++)
            {
                var nextWidth = Math.Max(1, width / 2);
                var nextHeight = Math.Max(1, height / 2);
                texels = Downsample(texels, width, height, nextWidth, nextHeight);
                var colours = new Color[texels.Length];
                for (var index = 0; index < colours.Length; index++)
                {
                    var texel = texels[index];
                    colours[index] = new Color(LinearToSrgb(texel.X), LinearToSrgb(texel.Y), LinearToSrgb(texel.Z),
                        (byte)(Math.Clamp(texel.W, 0f, 1f) * 255f + 0.5f));
                }

                levels[level] = colours;
                width = nextWidth;
                height = nextHeight;
            }
        }
        finally
        {
            ReturnTexels(buffer);
        }

        return levels;
    }

    // A chain of two tangent-space normal maps packed as XY pairs (RG and BA; Z is rebuilt from them, as the shader
    // does): each pair is averaged as a whole direction and made unit length again on every level.
    public static Color[][] BuildNormalPairs(Color[] pixels, int width, int height)
    {
        var levels = new Color[LevelCount(width, height)][];
        levels[0] = pixels;
        var firstBuffer = RentTexels(pixels.Length);
        var secondBuffer = RentTexels(pixels.Length);
        try
        {
            var first = firstBuffer.AsSpan(0, pixels.Length);
            var second = secondBuffer.AsSpan(0, pixels.Length);
            for (var index = 0; index < pixels.Length; index++)
            {
                var texel = pixels[index].ToVector4();
                first[index] = Direction(texel.X, texel.Y);
                second[index] = Direction(texel.Z, texel.W);
            }

            for (var level = 1; level < levels.Length; level++)
            {
                var nextWidth = Math.Max(1, width / 2);
                var nextHeight = Math.Max(1, height / 2);
                first = Downsample(first, width, height, nextWidth, nextHeight);
                second = Downsample(second, width, height, nextWidth, nextHeight);
                var colours = new Color[first.Length];
                for (var index = 0; index < colours.Length; index++)
                {
                    first[index] = Unit(first[index]);
                    second[index] = Unit(second[index]);
                    colours[index] = new Color(new Vector4(first[index].X, first[index].Y, second[index].X, second[index].Y) * 0.5f + new Vector4(0.5f));
                }

                levels[level] = colours;
                width = nextWidth;
                height = nextHeight;
            }
        }
        finally
        {
            ReturnTexels(firstBuffer);
            ReturnTexels(secondBuffer);
        }

        return levels;

        static Vector4 Direction(float x, float y)
        {
            var xy = new Vector2(x, y) * 2f - Vector2.One;
            return new Vector4(xy, MathF.Sqrt(MathF.Max(0f, 1f - xy.LengthSquared())), 0f);
        }

        static Vector4 Unit(Vector4 direction) => direction.LengthSquared() > 1e-8f ? Vector4.Normalize(direction) : Vector4.UnitZ;
    }

    public static int LevelCount(int width, int height)
    {
        var count = 1;
        while (width > 1 || height > 1)
        {
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
            count++;
        }

        return count;
    }

    internal static float SrgbToLinear(byte value) => SrgbToLinearTable[value];

    internal static byte LinearToSrgb(float value)
    {
        var index = (int)(Math.Clamp(value, 0f, 1f) * (LinearToSrgbSteps - 1) + 0.5f);
        return LinearToSrgbTable[index];
    }

    private static Vector4[] RentTexels(int count) => count <= PooledTexels ? ArrayPool<Vector4>.Shared.Rent(count) : new Vector4[count];

    private static void ReturnTexels(Vector4[] buffer)
    {
        if (buffer.Length <= PooledTexels)
        {
            ArrayPool<Vector4>.Shared.Return(buffer);
        }
    }

    private static Span<Vector4> ToLinear(Color[] pixels, Vector4[] buffer, bool premultiply)
    {
        var result = buffer.AsSpan(0, pixels.Length);
        for (var index = 0; index < pixels.Length; index++)
        {
            var pixel = pixels[index];
            var alpha = pixel.A / 255f;
            var weight = premultiply ? alpha : 1f;
            result[index] = new Vector4(
                SrgbToLinearTable[pixel.R] * weight,
                SrgbToLinearTable[pixel.G] * weight,
                SrgbToLinearTable[pixel.B] * weight,
                alpha);
        }

        return result;
    }

    // The next level written over the front of the same texels: output texel (x, y) reads from (2x, 2y) onward, never
    // below its own index, so every texel is read before it is overwritten.
    private static Span<Vector4> Downsample(Span<Vector4> texels, int width, int height, int nextWidth, int nextHeight)
    {
        for (var y = 0; y < nextHeight; y++)
        {
            var y0 = Math.Min(y * 2, height - 1);
            var y1 = Math.Min(y0 + 1, height - 1);
            for (var x = 0; x < nextWidth; x++)
            {
                var x0 = Math.Min(x * 2, width - 1);
                var x1 = Math.Min(x0 + 1, width - 1);
                var sum = texels[y0 * width + x0] + texels[y0 * width + x1] + texels[y1 * width + x0] + texels[y1 * width + x1];
                texels[y * nextWidth + x] = sum * 0.25f;
            }
        }

        return texels[..(nextWidth * nextHeight)];
    }

    // A fully transparent footprint has no weighted colour; it keeps the unweighted average so bilinear filtering
    // next to cutout edges still sees the authored colour.
    private static Color[] ToColors(ReadOnlySpan<Vector4> premultiplied, ReadOnlySpan<Vector4> straight, float alphaScale)
    {
        var result = new Color[premultiplied.Length];
        for (var index = 0; index < premultiplied.Length; index++)
        {
            var texel = premultiplied[index];
            var alpha = texel.W;
            var colour = alpha > 1e-6f
                ? new Vector3(texel.X, texel.Y, texel.Z) / alpha
                : new Vector3(straight[index].X, straight[index].Y, straight[index].Z);
            var scaledAlpha = Math.Clamp(alpha * alphaScale, 0f, 1f);
            result[index] = new Color(
                LinearToSrgb(colour.X),
                LinearToSrgb(colour.Y),
                LinearToSrgb(colour.Z),
                (byte)(scaledAlpha * 255f + 0.5f));
        }

        return result;
    }

    private static float Coverage(Color[] pixels, byte cutoff)
    {
        var covered = 0;
        for (var index = 0; index < pixels.Length; index++)
        {
            if (pixels[index].A >= cutoff)
            {
                covered++;
            }
        }

        return covered / (float)pixels.Length;
    }

    private static float Coverage(ReadOnlySpan<Vector4> texels, float threshold, float scale) =>
        PristonSimd.CountAlphaAtLeast(texels, scale, threshold) / (float)texels.Length;

    private static float FindCoverageScale(ReadOnlySpan<Vector4> texels, float targetCoverage, byte cutoff)
    {
        var threshold = (cutoff - 0.5f) / 255f;
        var low = 0f;
        var high = MaxCoverageScale;
        for (var iteration = 0; iteration < CoverageSearchIterations; iteration++)
        {
            var middle = (low + high) * 0.5f;
            if (Coverage(texels, threshold, middle) < targetCoverage)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return high;
    }

    private static float[] BuildSrgbToLinear()
    {
        var table = new float[256];
        for (var index = 0; index < table.Length; index++)
        {
            table[index] = PristonColorSpace.SrgbToLinear(index / 255f);
        }

        return table;
    }

    private static byte[] BuildLinearToSrgb()
    {
        var table = new byte[LinearToSrgbSteps];
        for (var index = 0; index < table.Length; index++)
        {
            var encoded = PristonColorSpace.LinearToSrgb(index / (float)(LinearToSrgbSteps - 1));
            table[index] = (byte)Math.Clamp((int)MathF.Round(encoded * 255f), 0, 255);
        }

        return table;
    }
}
