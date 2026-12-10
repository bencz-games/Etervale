using Microsoft.Xna.Framework;
using PristonTale.Assets;
using PristonTale.Engine3D.Numerics;

namespace PristonTale.Tests;

internal static class SimdTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("the vector matrix product equals Matrix's operator bit for bit", MultiplyAsync);
        yield return ("the vector palette bounds equal the scalar bounds bit for bit", BoundsAsync);
        yield return ("BMP rows of 24 and 32 bits convert to the scalar opaque colours", BgrAsync);
        yield return ("the vector unmask equals the byte-by-byte XOR at every length", UnmaskAsync);
        yield return ("the vector coverage count equals the scalar count at every length", CoverageAsync);
    }

    private static Task CoverageAsync()
    {
        var random = new Random(77);
        for (var length = 0; length <= 41; length++)
        {
            var texels = new Vector4[length];
            for (var index = 0; index < length; index++)
            {
                texels[index] = new Vector4(Value(random), Value(random), Value(random), random.NextSingle());
            }

            foreach (var scale in new[] { 0.5f, 1f, 1.37f, 8f })
            {
                var expected = 0;
                foreach (var texel in texels)
                {
                    expected += texel.W * scale >= 0.5f ? 1 : 0;
                }

                Assert.True(PristonSimd.CountAlphaAtLeast(texels, scale, 0.5f) == expected, $"{length} texels at scale {scale}");
            }
        }

        return Task.CompletedTask;
    }

    private static Task BgrAsync()
    {
        var random = new Random(4242);
        foreach (var bytesPerPixel in new[] { 3, 4 })
        {
            for (var width = 1; width <= 37; width++)
            {
                // Rows padded to 4 bytes, the last one ending the buffer, as in a BMP file.
                var stride = (width * bytesPerPixel + 3) & ~3;
                var source = new byte[stride * 2];
                random.NextBytes(source);
                for (var row = 0; row < 2; row++)
                {
                    var pixels = new Color[width];
                    PristonSimd.BgrToOpaque(source.AsSpan(row * stride), bytesPerPixel, pixels);
                    for (var x = 0; x < width; x++)
                    {
                        var offset = row * stride + x * bytesPerPixel;
                        var expected = new Color(source[offset + 2], source[offset + 1], source[offset], (byte)255);
                        Assert.True(pixels[x] == expected, $"{bytesPerPixel * 8}-bit row of {width}, texel {x}");
                    }
                }
            }
        }

        return Task.CompletedTask;
    }

    private static Task UnmaskAsync()
    {
        var random = new Random(130);
        for (var length = 0; length <= 130; length++)
        {
            var data = new byte[length];
            random.NextBytes(data);
            var expected = (byte[])data.Clone();
            for (var index = 0; index < expected.Length; index++)
            {
                expected[index] ^= AssetMask.Key;
            }

            AssetMask.Unmask(data);
            Assert.True(data.AsSpan().SequenceEqual(expected), $"unmasking {length} bytes");
        }

        return Task.CompletedTask;
    }

    private static Task MultiplyAsync()
    {
        var random = new Random(1729);
        for (var sample = 0; sample < 4096; sample++)
        {
            var left = Sample(random, sample);
            var right = Sample(random, sample + 1);
            Assert.True(SameBits(PristonSimd.Multiply(left, right), left * right),
                $"product {sample} differs from the scalar one ({PristonSimd.Width})");
        }

        return Task.CompletedTask;
    }

    private static Task BoundsAsync()
    {
        var random = new Random(271828);
        var palette = new Matrix[64];
        for (var sample = 0; sample < 256; sample++)
        {
            for (var index = 0; index < palette.Length; index++)
            {
                palette[index] = Sample(random, sample + index);
            }

            var min = new Vector3(Value(random), Value(random), Value(random));
            var bind = new BoundingBox(min, min + new Vector3(MathF.Abs(Value(random)), MathF.Abs(Value(random)), MathF.Abs(Value(random))));
            var count = 1 + sample % palette.Length;
            var vector = PristonSimd.TransformBounds(bind, palette.AsSpan(0, count));
            var scalar = PristonSimd.TransformBoundsScalar((bind.Min + bind.Max) * 0.5f, (bind.Max - bind.Min) * 0.5f, palette.AsSpan(0, count));
            Assert.True(SameBits(vector.Min, scalar.Min) && SameBits(vector.Max, scalar.Max), $"bounds {sample} differ from the scalar ones");
        }

        return Task.CompletedTask;
    }

    // Rigid bone chains (rotation, scale, translation) and arbitrary matrices with mixed magnitudes and signed zeros.
    private static Matrix Sample(Random random, int kind)
    {
        if (kind % 3 == 0)
        {
            return Matrix.CreateScale(0.5f + random.NextSingle() * 2f)
                * Matrix.CreateFromYawPitchRoll(Value(random), Value(random), Value(random))
                * Matrix.CreateTranslation(Value(random) * 400f, Value(random) * 400f, Value(random) * 400f);
        }

        var matrix = new Matrix();
        for (var element = 0; element < 16; element++)
        {
            matrix[element] = (kind + element) % 11 == 0 ? -0f : Value(random) * MathF.Pow(10f, random.Next(-6, 7));
        }

        return matrix;
    }

    private static float Value(Random random) => random.NextSingle() * 2f - 1f;

    private static bool SameBits(Matrix a, Matrix b)
    {
        for (var element = 0; element < 16; element++)
        {
            if (BitConverter.SingleToInt32Bits(a[element]) != BitConverter.SingleToInt32Bits(b[element]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameBits(Vector3 a, Vector3 b) =>
        BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X)
        && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y)
        && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z);
}
