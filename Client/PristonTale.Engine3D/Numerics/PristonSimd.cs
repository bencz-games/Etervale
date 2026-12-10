using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Microsoft.Xna.Framework;
using BitOperations = System.Numerics.BitOperations;

namespace PristonTale.Engine3D.Numerics;

// Vector kernels written once over the cross-platform vector API: Vector128 is SSE on x64 and NEON on ARM64, and the
// wider types are taken only where the JIT reports them accelerated (Vector512 is off on processors that slow down
// under it). Each kernel keeps the scalar code's operations and their order, and never fuses a multiply and an add, so
// every width gives the scalar result bit for bit; the scalar path is the fallback where nothing is accelerated.
public static class PristonSimd
{
    // The widest accelerated vector, for the startup log.
    public static string Width =>
        Vector512.IsHardwareAccelerated ? "512-bit"
        : Vector256.IsHardwareAccelerated ? "256-bit"
        : Vector128.IsHardwareAccelerated ? "128-bit"
        : "scalar";

    // left * right as Matrix's operator computes it: each element sums its four products from the first to the last.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Matrix Multiply(in Matrix left, in Matrix right)
    {
        if (!Vector128.IsHardwareAccelerated)
        {
            return left * right;
        }

        ref var r = ref Unsafe.As<Matrix, float>(ref Unsafe.AsRef(in right));
        var r1 = Vector128.LoadUnsafe(ref r);
        var r2 = Vector128.LoadUnsafe(ref r, 4);
        var r3 = Vector128.LoadUnsafe(ref r, 8);
        var r4 = Vector128.LoadUnsafe(ref r, 12);
        ref var l = ref Unsafe.As<Matrix, float>(ref Unsafe.AsRef(in left));
        Unsafe.SkipInit(out Matrix result);
        ref var o = ref Unsafe.As<Matrix, float>(ref result);
        for (nuint row = 0; row < 16; row += 4)
        {
            var product = r1 * Vector128.Create(Unsafe.Add(ref l, row))
                + r2 * Vector128.Create(Unsafe.Add(ref l, row + 1))
                + r3 * Vector128.Create(Unsafe.Add(ref l, row + 2))
                + r4 * Vector128.Create(Unsafe.Add(ref l, row + 3));
            product.StoreUnsafe(ref o, row);
        }

        return result;
    }

    // The world box of a bind box carried rigidly by every matrix of a palette: each matrix moves the box's centre and
    // spans its half extent by the absolute linear part, the same sums as Vector3.Transform and the scalar spans, and the
    // minimum and maximum keep the first operand only when it is strictly beyond the second, as Vector3.Min/Max do.
    public static BoundingBox TransformBounds(BoundingBox bind, ReadOnlySpan<Matrix> palette)
    {
        var center = (bind.Min + bind.Max) * 0.5f;
        var extent = (bind.Max - bind.Min) * 0.5f;
        if (!Vector128.IsHardwareAccelerated)
        {
            return TransformBoundsScalar(center, extent, palette);
        }

        var cx = Vector128.Create(center.X);
        var cy = Vector128.Create(center.Y);
        var cz = Vector128.Create(center.Z);
        var ex = Vector128.Create(extent.X);
        var ey = Vector128.Create(extent.Y);
        var ez = Vector128.Create(extent.Z);
        var min = Vector128.Create(float.MaxValue);
        var max = Vector128.Create(float.MinValue);
        for (var index = 0; index < palette.Length; index++)
        {
            ref var m = ref Unsafe.As<Matrix, float>(ref Unsafe.AsRef(in palette[index]));
            var r1 = Vector128.LoadUnsafe(ref m);
            var r2 = Vector128.LoadUnsafe(ref m, 4);
            var r3 = Vector128.LoadUnsafe(ref m, 8);
            var r4 = Vector128.LoadUnsafe(ref m, 12);
            var moved = r1 * cx + r2 * cy + r3 * cz + r4;
            var span = ex * Vector128.Abs(r1) + ey * Vector128.Abs(r2) + ez * Vector128.Abs(r3);
            var low = moved - span;
            var high = moved + span;
            min = Vector128.ConditionalSelect(Vector128.LessThan(min, low), min, low);
            max = Vector128.ConditionalSelect(Vector128.GreaterThan(max, high), max, high);
        }

        return new BoundingBox(new Vector3(min.GetElement(0), min.GetElement(1), min.GetElement(2)),
            new Vector3(max.GetElement(0), max.GetElement(1), max.GetElement(2)));
    }

    // How many texels have W * scale >= threshold: the same product and comparison as the scalar loop, over one, two or
    // four texels a step (the W lanes of the compare mask).
    public static int CountAlphaAtLeast(ReadOnlySpan<Vector4> texels, float scale, float threshold)
    {
        ref var values = ref Unsafe.As<Vector4, float>(ref MemoryMarshal.GetReference(texels));
        var index = 0;
        var count = 0;
        if (Vector512.IsHardwareAccelerated)
        {
            var scales = Vector512.Create(scale);
            var thresholds = Vector512.Create(threshold);
            for (; index + 4 <= texels.Length; index += 4)
            {
                var passed = Vector512.GreaterThanOrEqual(Vector512.LoadUnsafe(ref values, (nuint)index * 4) * scales, thresholds);
                count += BitOperations.PopCount(passed.ExtractMostSignificantBits() & 0x8888ul);
            }
        }

        if (Vector256.IsHardwareAccelerated)
        {
            var scales = Vector256.Create(scale);
            var thresholds = Vector256.Create(threshold);
            for (; index + 2 <= texels.Length; index += 2)
            {
                var passed = Vector256.GreaterThanOrEqual(Vector256.LoadUnsafe(ref values, (nuint)index * 4) * scales, thresholds);
                count += BitOperations.PopCount(passed.ExtractMostSignificantBits() & 0x88u);
            }
        }

        for (; index < texels.Length; index++)
        {
            if (texels[index].W * scale >= threshold)
            {
                count++;
            }
        }

        return count;
    }

    // Blue-green-red texels of 3 or 4 bytes (a BMP row; the fourth byte ignored) as opaque colours, four a step by one
    // byte shuffle (SSSE3 pshufb, NEON TBL). A step reads 16 bytes, so it runs while the source holds them.
    public static void BgrToOpaque(ReadOnlySpan<byte> source, int bytesPerPixel, Span<Color> destination)
    {
        var x = 0;
        if (Vector128.IsHardwareAccelerated)
        {
            // Constant shuffle indices, so each loop compiles to the single shuffle instruction.
            var output = MemoryMarshal.AsBytes(destination);
            var alpha = Vector128.Create(0xFF000000u).AsByte();
            if (bytesPerPixel == 3)
            {
                for (; x + 4 <= destination.Length && x * 3 + 16 <= source.Length; x += 4)
                {
                    var texels = Vector128.Create(source.Slice(x * 3, 16));
                    var opaque = Vector128.Shuffle(texels, Vector128.Create((byte)2, 1, 0, 0x80, 5, 4, 3, 0x80, 8, 7, 6, 0x80, 11, 10, 9, 0x80)) | alpha;
                    opaque.CopyTo(output.Slice(x * 4, 16));
                }
            }
            else
            {
                for (; x + 4 <= destination.Length && x * 4 + 16 <= source.Length; x += 4)
                {
                    var texels = Vector128.Create(source.Slice(x * 4, 16));
                    var opaque = Vector128.Shuffle(texels, Vector128.Create((byte)2, 1, 0, 0x80, 6, 5, 4, 0x80, 10, 9, 8, 0x80, 14, 13, 12, 0x80)) | alpha;
                    opaque.CopyTo(output.Slice(x * 4, 16));
                }
            }
        }

        for (; x < destination.Length; x++)
        {
            var offset = x * bytesPerPixel;
            destination[x] = new Color(source[offset + 2], source[offset + 1], source[offset], (byte)255);
        }
    }

    internal static BoundingBox TransformBoundsScalar(Vector3 center, Vector3 extent, ReadOnlySpan<Matrix> palette)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var index = 0; index < palette.Length; index++)
        {
            var bone = palette[index];
            var transformedCenter = Vector3.Transform(center, bone);
            var transformedExtent = new Vector3(
                extent.X * MathF.Abs(bone.M11) + extent.Y * MathF.Abs(bone.M21) + extent.Z * MathF.Abs(bone.M31),
                extent.X * MathF.Abs(bone.M12) + extent.Y * MathF.Abs(bone.M22) + extent.Z * MathF.Abs(bone.M32),
                extent.X * MathF.Abs(bone.M13) + extent.Y * MathF.Abs(bone.M23) + extent.Z * MathF.Abs(bone.M33));
            min = Vector3.Min(min, transformedCenter - transformedExtent);
            max = Vector3.Max(max, transformedCenter + transformedExtent);
        }

        return new BoundingBox(min, max);
    }
}
