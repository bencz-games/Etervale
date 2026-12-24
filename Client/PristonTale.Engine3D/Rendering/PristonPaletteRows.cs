using Microsoft.Xna.Framework;

namespace PristonTale.Engine3D.Rendering;

// The rows of the palette atlas (PristonPaletteAtlas) on the CPU: each placed palette's rows (three per bone), then its
// previous frame's pose unless it did not move, appended in placement order from row 0 each frame. A palette stays placed while its frame (an
// epoch unique across every atlas), its pose's revision and the motion frame are those it was placed for.
internal sealed class PristonPaletteRows
{
    public const int Width = 1024;     // rows to a line (Shaders/Vertex/SkinningDecl.hlsli PALETTE_ATLAS_WIDTH)
    private const int InitialLines = 64;

    private static uint s_epochs;

    private Vector4[] _rows = new Vector4[Width * InitialLines];
    private uint _epoch = Interlocked.Increment(ref s_epochs);

    public Vector4[] Rows => _rows;

    // The rows placed this frame.
    public int Count { get; private set; }

    // The motion frame whose previous poses the placed rows hold (PristonSkinPalette.PreviousRows).
    public uint MotionFrame { get; set; }

    public void BeginFrame(uint motionFrame)
    {
        _epoch = Interlocked.Increment(ref s_epochs);
        MotionFrame = motionFrame;
        Count = 0;
    }

    public bool IsPlaced(PristonSkinPalette palette) =>
        palette.AtlasEpoch == _epoch && palette.AtlasRevision == palette.Revision && palette.AtlasMotionFrame == MotionFrame;

    // False when the palette was already placed.
    public bool Place(PristonSkinPalette palette)
    {
        if (IsPlaced(palette))
        {
            return false;
        }

        // A palette not packed in this motion frame (a pose the crowd level of detail kept) did not move: its previous pose
        // is its pose, placed once and read from the same rows.
        var rows = palette.Count * 3;
        var previous = palette.PreviousRows(MotionFrame);
        var moved = !ReferenceEquals(previous, palette.ShaderRows);
        EnsureRows(Count + rows * (moved ? 2 : 1));
        Array.Copy(palette.ShaderRows, 0, _rows, Count, rows);
        if (moved)
        {
            Array.Copy(previous, 0, _rows, Count + rows, rows);
        }

        palette.AtlasEpoch = _epoch;
        palette.AtlasRevision = palette.Revision;
        palette.AtlasMotionFrame = MotionFrame;
        palette.AtlasBase = Count;
        palette.AtlasPreviousBase = moved ? Count + rows : Count;
        Count += rows * (moved ? 2 : 1);
        return true;
    }

    // x the row where the palette's pose starts, y its previous frame's pose.
    public static Vector4 Bases(PristonSkinPalette palette) =>
        new(palette.AtlasBase, palette.AtlasPreviousBase, 0f, 0f);

    private void EnsureRows(int count)
    {
        if (count <= _rows.Length)
        {
            return;
        }

        var lines = _rows.Length / Width;
        while (lines * Width < count)
        {
            lines *= 2;
        }

        Array.Resize(ref _rows, lines * Width);
    }
}
