using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace PristonTale.Engine3D.Rendering;

// A static mesh's geometry on the GPU: its own vertex and index buffers, or its range of a stage's shared buffers
// (PristonStaticArena), drawn from BaseVertex and StartIndex.
internal sealed class PristonGpuMesh : IDisposable
{
    private readonly bool _ownsBuffers;

    public PristonGpuMesh(
        VertexBuffer vertexBuffer,
        IndexBuffer indexBuffer,
        int primitiveCount,
        int vertexCount,
        int indexCount,
        bool hasNormals,
        PristonMeshDiagnostics diagnostics,
        BoundingBox bounds,
        bool opaqueVertices)
        : this(primitiveCount, vertexCount, indexCount, hasNormals, diagnostics, bounds, opaqueVertices)
    {
        VertexBuffer = vertexBuffer;
        IndexBuffer = indexBuffer;
        _ownsBuffers = true;
    }

    // A mesh of a stage's shared buffers, placed there by the arena before the stage is drawn.
    public PristonGpuMesh(PristonGpuMeshBuilder.PreparedMesh prepared)
        : this(prepared.Indices.Length / 3, prepared.Vertices.Length, prepared.Indices.Length, true, prepared.Diagnostics,
            prepared.Bounds, prepared.OpaqueVertices)
    {
    }

    private PristonGpuMesh(
        int primitiveCount,
        int vertexCount,
        int indexCount,
        bool hasNormals,
        PristonMeshDiagnostics diagnostics,
        BoundingBox bounds,
        bool opaqueVertices)
    {
        PrimitiveCount = primitiveCount;
        VertexCount = vertexCount;
        IndexCount = indexCount;
        HasNormals = hasNormals;
        Diagnostics = diagnostics;
        Bounds = bounds;
        OpaqueVertices = opaqueVertices;
    }

    public VertexBuffer VertexBuffer { get; private set; }
    public IndexBuffer IndexBuffer { get; private set; }
    public int BaseVertex { get; private set; }
    public int StartIndex { get; private set; }
    public int PrimitiveCount { get; }
    public int VertexCount { get; }
    public int IndexCount { get; }
    public bool HasNormals { get; }
    public PristonMeshDiagnostics Diagnostics { get; }
    public BoundingBox Bounds { get; }
    // Every vertex colour has full alpha (PristonGpuMeshBuilder.PreparedMesh).
    public bool OpaqueVertices { get; }

    internal void Place(VertexBuffer vertexBuffer, IndexBuffer indexBuffer, int baseVertex, int startIndex)
    {
        VertexBuffer = vertexBuffer;
        IndexBuffer = indexBuffer;
        BaseVertex = baseVertex;
        StartIndex = startIndex;
    }

    public void Dispose()
    {
        if (_ownsBuffers)
        {
            VertexBuffer.Dispose();
            IndexBuffer.Dispose();
        }
    }
}
