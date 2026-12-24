namespace PristonTale.Engine3D.Rendering;

// Reorders a triangle list so the GPU's post-transform cache reuses more vertices (Forsyth, "Linear-Speed Vertex Cache
// Optimisation", 2006): each step emits the remaining triangle whose vertices score highest, a vertex scoring by its place
// in a simulated LRU cache and a boost for the few triangles it still has left. The triangles and each one's vertex order
// (its winding) are kept; only the order of the triangles changes.
public static class PristonVertexCacheOrder
{
    private const int CacheSize = 32;
    private const float CacheDecayPower = 1.5f;
    private const float LastTriangleScore = 0.75f;
    private const float ValenceBoostScale = 2f;
    private const float ValenceBoostPower = 0.5f;

    public static void Optimize(Span<int> indices, int vertexCount)
    {
        var triangleCount = indices.Length / 3;
        if (triangleCount < 2 || vertexCount <= 0)
        {
            return;
        }

        // Each vertex's triangles, as offsets into one array.
        var triangleStart = new int[vertexCount + 1];
        foreach (var vertex in indices[..(triangleCount * 3)])
        {
            triangleStart[vertex + 1]++;
        }

        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            triangleStart[vertex + 1] += triangleStart[vertex];
        }

        var vertexTriangles = new int[triangleCount * 3];
        var fill = new int[vertexCount];
        for (var triangle = 0; triangle < triangleCount; triangle++)
        {
            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = indices[triangle * 3 + corner];
                vertexTriangles[triangleStart[vertex] + fill[vertex]++] = triangle;
            }
        }

        var remaining = new int[vertexCount];
        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            remaining[vertex] = triangleStart[vertex + 1] - triangleStart[vertex];
        }

        var cachePosition = new int[vertexCount];
        Array.Fill(cachePosition, -1);
        var vertexScore = new float[vertexCount];
        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            vertexScore[vertex] = Score(-1, remaining[vertex]);
        }

        var triangleScore = new float[triangleCount];
        var emitted = new bool[triangleCount];
        for (var triangle = 0; triangle < triangleCount; triangle++)
        {
            triangleScore[triangle] = vertexScore[indices[triangle * 3]] + vertexScore[indices[triangle * 3 + 1]] + vertexScore[indices[triangle * 3 + 2]];
        }

        var source = indices[..(triangleCount * 3)].ToArray();
        var cache = new List<int>(CacheSize + 3);
        var next = new List<int>(CacheSize + 3);
        var best = BestRemaining(triangleScore, emitted, 0);
        var scan = 0;
        for (var output = 0; output < triangleCount; output++)
        {
            if (best < 0)
            {
                // No triangle of a cached vertex is left: take the best of the rest.
                while (emitted[scan])
                {
                    scan++;
                }

                best = BestRemaining(triangleScore, emitted, scan);
            }

            emitted[best] = true;
            next.Clear();
            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = source[best * 3 + corner];
                indices[output * 3 + corner] = vertex;
                remaining[vertex]--;
                RemoveTriangle(vertexTriangles, triangleStart[vertex], remaining[vertex], best);
                next.Add(vertex);
            }

            foreach (var vertex in cache)
            {
                if (!next.Contains(vertex))
                {
                    next.Add(vertex);
                }
            }

            foreach (var vertex in cache)
            {
                cachePosition[vertex] = -1;
            }

            (cache, next) = (next, cache);
            best = -1;
            var bestScore = float.MinValue;
            for (var position = 0; position < cache.Count; position++)
            {
                var vertex = cache[position];
                cachePosition[vertex] = position < CacheSize ? position : -1;
                vertexScore[vertex] = Score(cachePosition[vertex], remaining[vertex]);
            }

            foreach (var vertex in cache)
            {
                for (var k = 0; k < remaining[vertex]; k++)
                {
                    var triangle = vertexTriangles[triangleStart[vertex] + k];
                    var score = vertexScore[source[triangle * 3]] + vertexScore[source[triangle * 3 + 1]] + vertexScore[source[triangle * 3 + 2]];
                    triangleScore[triangle] = score;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = triangle;
                    }
                }
            }

            if (cache.Count > CacheSize)
            {
                cache.RemoveRange(CacheSize, cache.Count - CacheSize);
            }
        }
    }

    // The average number of vertices transformed per triangle through an LRU cache of cacheSize entries (the average
    // cache miss ratio): 3 with no reuse, near 0.5 for a regular grid at its best.
    public static float MissRatio(ReadOnlySpan<int> indices, int cacheSize = 16)
    {
        var cache = new List<int>(cacheSize + 1);
        var misses = 0;
        foreach (var vertex in indices)
        {
            var at = cache.IndexOf(vertex);
            if (at < 0)
            {
                misses++;
                cache.Insert(0, vertex);
                if (cache.Count > cacheSize)
                {
                    cache.RemoveAt(cacheSize);
                }
            }
            else
            {
                cache.RemoveAt(at);
                cache.Insert(0, vertex);
            }
        }

        return indices.Length < 3 ? 0f : misses / (float)(indices.Length / 3);
    }

    private static float Score(int cachePosition, int remainingTriangles)
    {
        if (remainingTriangles == 0)
        {
            return -1f;
        }

        var score = 0f;
        if (cachePosition >= 0)
        {
            score = cachePosition < 3
                ? LastTriangleScore
                : MathF.Pow(1f - (cachePosition - 3) / (float)(CacheSize - 3), CacheDecayPower);
        }

        return score + ValenceBoostScale * MathF.Pow(remainingTriangles, -ValenceBoostPower);
    }

    private static int BestRemaining(float[] scores, bool[] emitted, int from)
    {
        var best = -1;
        var bestScore = float.MinValue;
        for (var triangle = from; triangle < scores.Length; triangle++)
        {
            if (!emitted[triangle] && scores[triangle] > bestScore)
            {
                bestScore = scores[triangle];
                best = triangle;
            }
        }

        return best;
    }

    // Removes triangle from the vertex's list of remaining triangles (its first `count` + 1 entries before the removal).
    private static void RemoveTriangle(int[] vertexTriangles, int start, int count, int triangle)
    {
        for (var k = 0; k <= count; k++)
        {
            if (vertexTriangles[start + k] == triangle)
            {
                vertexTriangles[start + k] = vertexTriangles[start + count];
                return;
            }
        }
    }
}
