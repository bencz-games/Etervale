using Microsoft.Xna.Framework.Graphics;
using PristonTale.Engine3D.Diagnostics;

namespace PristonTale.Engine3D.Rendering;

// The static meshes of a stage (its batches and its shadow aggregates) in one vertex buffer and one index buffer, each
// mesh at its own base vertex and start index, its indices relative to it: what the stage's draws bind is one pair of
// buffers, and a draw list on the GPU can name any mesh by offsets. Meshes are added while the stage is built, the
// buffers created once every mesh is known, and each mesh copied in its own step (one upload a frame while streaming).
internal sealed class PristonStaticArena : IDisposable
{
    private readonly List<Entry> _entries = [];
    private int _uploaded;

    private sealed record Entry(PristonGpuMesh Mesh, PristonGpuMeshBuilder.PreparedMesh Prepared, StreamingStep Step);

    // Where each mesh lies, in elements: 16-bit indices while every mesh has at most ushort.MaxValue vertices (the
    // indices are relative to the base vertex), 32-bit otherwise.
    internal readonly record struct Placement(int[] BaseVertices, int[] StartIndices, int VertexCount, int IndexCount, bool SixteenBits);

    public VertexBuffer Vertices { get; private set; }
    public IndexBuffer Indices { get; private set; }

    public PristonGpuMesh Add(PristonGpuMeshBuilder.PreparedMesh prepared, StreamingStep step = StreamingStep.StaticMeshUpload)
    {
        if (Vertices is not null)
        {
            throw new InvalidOperationException("The arena's buffers were already created.");
        }

        var mesh = new PristonGpuMesh(prepared);
        _entries.Add(new Entry(mesh, prepared, step));
        return mesh;
    }

    internal static Placement Layout(IReadOnlyList<PristonGpuMeshBuilder.PreparedMesh> meshes)
    {
        var baseVertices = new int[meshes.Count];
        var startIndices = new int[meshes.Count];
        var vertices = 0;
        var indices = 0;
        var sixteenBits = true;
        for (var index = 0; index < meshes.Count; index++)
        {
            baseVertices[index] = vertices;
            startIndices[index] = indices;
            vertices = checked(vertices + meshes[index].Vertices.Length);
            indices = checked(indices + meshes[index].Indices.Length);
            sixteenBits &= PristonGpuMeshBuilder.FitsSixteenBits(meshes[index].Vertices.Length);
        }

        return new Placement(baseVertices, startIndices, vertices, indices, sixteenBits);
    }

    // Creates the buffers for every mesh added and places each mesh in them; the copies follow (Upload).
    public void Allocate(GraphicsDevice device)
    {
        if (Vertices is not null || _entries.Count == 0)
        {
            return;
        }

        var placement = Layout(_entries.ConvertAll(static entry => entry.Prepared));
        Vertices = new VertexBuffer(device, PristonStaticVertex.VertexDeclaration, Math.Max(placement.VertexCount, 1), BufferUsage.WriteOnly);
        Indices = new IndexBuffer(
            device,
            placement.SixteenBits ? IndexElementSize.SixteenBits : IndexElementSize.ThirtyTwoBits,
            Math.Max(placement.IndexCount, 1),
            BufferUsage.WriteOnly);
        for (var index = 0; index < _entries.Count; index++)
        {
            _entries[index].Mesh.Place(Vertices, Indices, placement.BaseVertices[index], placement.StartIndices[index]);
        }
    }

    public bool HasPendingUploads => Vertices is not null && _uploaded < _entries.Count;

    // Copies the next mesh into the buffers, then drops its CPU copy: its step and the bytes copied.
    public (StreamingStep Step, long Bytes) UploadNext()
    {
        var index = _uploaded++;
        var entry = _entries[index];
        var prepared = entry.Prepared;
        var stride = PristonStaticVertex.VertexDeclaration.VertexStride;
        Vertices.SetData(entry.Mesh.BaseVertex * stride, prepared.Vertices, 0, prepared.Vertices.Length, stride);
        int indexSize;
        if (Indices.IndexElementSize == IndexElementSize.SixteenBits)
        {
            indexSize = sizeof(ushort);
            var shortIndices = PristonGpuMeshBuilder.ToShortIndices(prepared.Indices);
            Indices.SetData(entry.Mesh.StartIndex * indexSize, shortIndices, 0, shortIndices.Length);
        }
        else
        {
            indexSize = sizeof(int);
            Indices.SetData(entry.Mesh.StartIndex * indexSize, prepared.Indices, 0, prepared.Indices.Length);
        }

        _entries[index] = entry with { Prepared = null };
        return (entry.Step, (long)prepared.Vertices.Length * stride + (long)prepared.Indices.Length * indexSize);
    }

    public void UploadAll()
    {
        while (HasPendingUploads)
        {
            UploadNext();
        }
    }

    public void Dispose()
    {
        Vertices?.Dispose();
        Indices?.Dispose();
    }
}
