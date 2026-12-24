using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace PristonTale.Engine3D.Rendering;

// Every skinned pose of a frame in one float texture the vertex shaders read (Shaders/Vertex/SkinningDecl.hlsli): a
// palette is written once a frame (PristonPaletteRows) and a draw passes only the rows where it starts instead of
// copying the whole palette into its constants. The renderer places the palettes of a queue and uploads them before
// its first pass; a pose packed or placed for another motion frame after that is placed again and uploaded at once.
// The upload is recorded in the frame's commands after every draw before it, so rows rewritten the next frame never
// reach a frame still on the GPU.
internal sealed class PristonPaletteAtlas : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly PristonPaletteRows _rows = new();
    private Texture2D _texture;
    private int _uploaded;

    public PristonPaletteAtlas(GraphicsDevice device)
    {
        _device = device;
        _texture = NewTexture(_rows.Rows.Length / PristonPaletteRows.Width);
    }

    public Texture2D Texture => _texture;

    // Palettes placed and uploaded again after the queue's placement, since BeginFrame.
    public int LatePlacements { get; private set; }

    public uint MotionFrame
    {
        set => _rows.MotionFrame = value;
    }

    public void BeginFrame(uint motionFrame)
    {
        _rows.BeginFrame(motionFrame);
        _uploaded = 0;
        LatePlacements = 0;
    }

    public void PlaceQueue(IReadOnlyList<PristonRenderQueueItem<RenderBatch>> items)
    {
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index].Batch.SkinPalette is { } palette)
            {
                _rows.Place(palette);
            }
        }
    }

    // Where the palette's pose and previous pose start; placed and uploaded first if it is not.
    public Vector4 Bases(PristonSkinPalette palette)
    {
        if (_rows.Place(palette))
        {
            LatePlacements++;
            Upload();
        }

        return PristonPaletteRows.Bases(palette);
    }

    // The lines holding the rows placed since the last upload.
    public void Upload()
    {
        if (_uploaded == _rows.Count)
        {
            return;
        }

        var width = PristonPaletteRows.Width;
        var lines = (_rows.Count + width - 1) / width;
        if (lines > _texture.Height)
        {
            _texture.Dispose();
            _texture = NewTexture(_rows.Rows.Length / width);
            _uploaded = 0;
        }

        var first = _uploaded / width;
        _texture.SetData(0, new Rectangle(0, first, width, lines - first), _rows.Rows, first * width, (lines - first) * width);
        _uploaded = _rows.Count;
    }

    public void Dispose() => _texture.Dispose();

    private Texture2D NewTexture(int lines) => new(_device, PristonPaletteRows.Width, lines, false, SurfaceFormat.Vector4);
}
