using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Rendering;
using PristonTale.Engine3D.Numerics;

namespace PristonTale.Tests;

internal static class SkinPaletteTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("shared skin palettes preserve affine positions, normals, tails and reuse", PackingAsync);
        yield return ("affine palette bounds match scalar corner expansion", BoundsAsync);
        yield return ("an actor's bounds from boxes per bone hold every vertex and are tighter than the bind box under every bone", BoneBoundsAsync);
        yield return ("the palette atlas places a pose and its previous pose once a frame, again after a change, and a still pose once", AtlasRowsAsync);
    }

    private static Task AtlasRowsAsync()
    {
        var first = new PristonSkinPalette(2);
        var second = new PristonSkinPalette(1);
        first.Matrices[0] = Matrix.CreateTranslation(1f, 0f, 0f);
        first.Pack(1);
        first.Matrices[0] = Matrix.CreateTranslation(2f, 0f, 0f);
        first.Pack(2);
        second.Pack(2);

        var rows = new PristonPaletteRows();
        rows.BeginFrame(2);
        Assert.True(rows.Place(first) && rows.Place(second) && !rows.Place(first), "a palette is placed once a frame");
        Assert.True(PristonPaletteRows.Bases(first) == new Vector4(0f, 6f, 0f, 0f), "the first pose starts the frame's rows");
        Assert.True(PristonPaletteRows.Bases(second) == new Vector4(12f, 15f, 0f, 0f), "the next palette follows both poses");
        Assert.True(rows.Count == 18, $"18 rows placed, not {rows.Count}");
        Assert.True(rows.Rows[0].W == 2f && rows.Rows[6].W == 1f, "the current pose, then the previous frame's");

        first.Pack(2);
        Assert.True(rows.Place(first) && PristonPaletteRows.Bases(first).X == 18f, "a pose packed again is placed again");
        rows.MotionFrame = 3;
        var placed = rows.Count;
        Assert.True(rows.Place(second), "another motion frame places the palette again");
        Assert.True(PristonPaletteRows.Bases(second) == new Vector4(placed, placed, 0f, 0f) && rows.Count == placed + 3,
            "a palette not packed in the motion frame did not move: its pose is placed once and is its previous pose too");

        var other = new PristonPaletteRows();
        other.BeginFrame(2);
        Assert.True(other.Place(first) && PristonPaletteRows.Bases(first).X == 0f, "a second atlas places what the first did");
        rows.BeginFrame(3);
        Assert.True(rows.Place(second) && PristonPaletteRows.Bases(second).X == 0f, "a new frame starts the rows over");
        return Task.CompletedTask;
    }

    private static Task BoundsAsync()
    {
        var bind = new BoundingBox(new Vector3(-7, -3, -11), new Vector3(13, 17, 5));
        Matrix[] palette =
        [
            Matrix.CreateScale(1.5f, 0.75f, 2f) * Matrix.CreateRotationY(0.63f) * Matrix.CreateTranslation(120, -30, 44),
            Matrix.CreateScale(0.8f, 1.2f, 0.6f) * Matrix.CreateRotationX(-0.41f) * Matrix.CreateTranslation(-8, 70, 19)
        ];
        var optimized = PristonSimd.TransformBounds(bind, palette);
        var expected = ScalarBounds(bind, palette);
        Assert.Near(expected.Min.X, optimized.Min.X, 0.001f);
        Assert.Near(expected.Min.Y, optimized.Min.Y, 0.001f);
        Assert.Near(expected.Min.Z, optimized.Min.Z, 0.001f);
        Assert.Near(expected.Max.X, optimized.Max.X, 0.001f);
        Assert.Near(expected.Max.Y, optimized.Max.Y, 0.001f);
        Assert.Near(expected.Max.Z, optimized.Max.Z, 0.001f);
        return Task.CompletedTask;
    }

    private static Task BoneBoundsAsync()
    {
        // Two bones far apart, each moving its own vertices: an arm out to the side and a leg below.
        var random = new Random(3);
        var vertices = Enumerable.Range(0, 200).Select(index => new PristonSkinnedVertex(
            new Vector3(random.NextSingle() * 10f, random.NextSingle() * 10f, random.NextSingle() * 10f) + (index % 2 == 0 ? Vector3.Zero : new Vector3(0f, 40f, 0f)),
            Vector3.Up, Color.White, Vector2.Zero, index % 2)).ToArray();
        var (boxes, bones) = PristonActorBounds.ForBones([vertices], 3);
        Matrix[] palette =
        [
            Matrix.CreateRotationZ(0.7f) * Matrix.CreateTranslation(100f, 0f, 0f),
            Matrix.CreateRotationX(-1.1f) * Matrix.CreateTranslation(100f, -60f, 5f),
            Matrix.Identity
        ];
        var world = PristonActorBounds.World(boxes, bones, palette);
        Assert.True(bones.SequenceEqual([0, 1]), "an unused bone was boxed");
        Assert.True(vertices.All(vertex => world.Contains(Vector3.Transform(vertex.Position, palette[(int)vertex.BoneIndex])) == ContainmentType.Contains),
            "a vertex fell outside its actor's bounds");
        var bind = BoundingBox.CreateFromPoints(vertices.Select(static vertex => vertex.Position));
        var loose = PristonSimd.TransformBounds(bind, palette.AsSpan(0, 2));
        static float Volume(BoundingBox box) => (box.Max.X - box.Min.X) * (box.Max.Y - box.Min.Y) * (box.Max.Z - box.Min.Z);
        Assert.True(Volume(world) < Volume(loose) * 0.8f, $"the bounds per bone ({Volume(world):F0}) are not tighter than the bind box under every bone ({Volume(loose):F0})");
        return Task.CompletedTask;
    }

    private static BoundingBox ScalarBounds(BoundingBox bind, IReadOnlyList<Matrix> palette)
    {
        var corners = bind.GetCorners();
        var minimum = new Vector3(float.MaxValue);
        var maximum = new Vector3(float.MinValue);
        for (var bone = 0; bone < palette.Count; bone++)
        {
            for (var corner = 0; corner < corners.Length; corner++)
            {
                var transformed = Vector3.Transform(corners[corner], palette[bone]);
                minimum = Vector3.Min(minimum, transformed);
                maximum = Vector3.Max(maximum, transformed);
            }
        }

        return new BoundingBox(minimum, maximum);
    }

    private static Task PackingAsync()
    {
        foreach (var count in new[] { 0, 1, 31, 48, 64 })
        {
            var palette = new PristonSkinPalette(count);
            var rows = palette.ShaderRows;
            Assert.True(rows.Length == count * 3, "palette reserved shader rows for unused bones");
            for (var frame = 0; frame < 3; frame++)
            {
                for (var bone = 0; bone < count; bone++)
                {
                    palette.Matrices[bone] = Matrix.CreateScale(1 + bone * 0.01f)
                        * Matrix.CreateRotationY(frame * 0.4f + bone * 0.1f)
                        * Matrix.CreateTranslation(bone * 100, frame * 50, -bone * 17);
                }

                var previousRevision = palette.Revision;
                palette.Pack();
                Assert.True(palette.Revision == previousRevision + 1, "packing did not advance the palette revision");
                Assert.True(ReferenceEquals(rows, palette.ShaderRows), "packing allocated a replacement shader buffer");
                for (var bone = 0; bone < count; bone++)
                {
                    Verify(new Vector4(3, -5, 7, 1), palette.Matrices[bone], rows, bone);
                    Verify(new Vector4(0, 1, 0, 0), palette.Matrices[bone], rows, bone);
                }
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread();
            palette.Pack();
            Assert.True(GC.GetAllocatedBytesForCurrentThread() == allocated, "pose packing allocated on the frame path");
        }

        return Task.CompletedTask;
    }

    private static void Verify(Vector4 input, Matrix matrix, Vector4[] rows, int bone)
    {
        var reference = Vector4.Transform(input, matrix);
        var row = bone * 3;
        Assert.Near(reference.X, Vector4.Dot(rows[row], input), 0.001f);
        Assert.Near(reference.Y, Vector4.Dot(rows[row + 1], input), 0.001f);
        Assert.Near(reference.Z, Vector4.Dot(rows[row + 2], input), 0.001f);
    }
}
