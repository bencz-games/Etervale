using PristonTale.Engine3D.Rendering;

namespace PristonTale.Tests;

internal static class VertexCacheOrderTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("the vertex cache order keeps every triangle and its winding and transforms far fewer vertices", OrderAsync);
    }

    private static Task OrderAsync()
    {
        // A 40x40 grid of quads, its triangles shuffled.
        const int size = 41;
        var triangles = new List<int[]>();
        for (var y = 0; y < size - 1; y++)
        {
            for (var x = 0; x < size - 1; x++)
            {
                var a = y * size + x;
                triangles.Add([a, a + 1, a + size]);
                triangles.Add([a + 1, a + size + 1, a + size]);
            }
        }

        var random = new Random(7);
        var indices = triangles.OrderBy(_ => random.Next()).SelectMany(static triangle => triangle).ToArray();
        var before = PristonVertexCacheOrder.MissRatio(indices);
        var reordered = (int[])indices.Clone();
        PristonVertexCacheOrder.Optimize(reordered, size * size);
        var after = PristonVertexCacheOrder.MissRatio(reordered);
        Assert.True(Canonical(reordered).SequenceEqual(Canonical(indices)), "the reorder lost, added or turned a triangle");
        Assert.True(before > 2f && after < 0.9f, $"the miss ratio went from {before:F2} to {after:F2}");

        var single = new[] { 0, 1, 2 };
        PristonVertexCacheOrder.Optimize(single, 3);
        Assert.True(single.SequenceEqual([0, 1, 2]), "a single triangle changed");
        return Task.CompletedTask;
    }

    // Each triangle rotated to start at its smallest index (the same winding), sorted.
    private static IEnumerable<(int, int, int)> Canonical(int[] indices) =>
        Enumerable.Range(0, indices.Length / 3)
            .Select(triangle =>
            {
                var (a, b, c) = (indices[triangle * 3], indices[triangle * 3 + 1], indices[triangle * 3 + 2]);
                return a <= b && a <= c ? (a, b, c) : b <= a && b <= c ? (b, c, a) : (c, a, b);
            })
            .OrderBy(static triangle => triangle);
}
