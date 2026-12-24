using Microsoft.Xna.Framework;

namespace PristonTale.Gameplay.UI.Input;

internal sealed class MobileControlEditor
{
    private MobileControlLayout _acceptedLayout;
    private MobileControlLayout _dragStartLayout;
    private Vector2 _dragStart;
    private bool _dragging;
    private bool _dragRight;
    private int _dragIndex = -1;
    private bool _dragMinimap;
    public bool MinimapVisible { get; set; }
    public bool Individual { get; private set; }
    private long _editDevice;
    private long _editFinger;
    private bool _layoutSaved;
    private bool _editFinished;
    public bool CapturesContacts => Editing || _editFinished;
    public MobileControlLayout Layout { get; private set; }
    public bool Editing { get; private set; }

    public void Configure(MobileControlLayout layout)
    {
        if (!Editing && !_layoutSaved)
        {
            Layout = _acceptedLayout = layout;
        }
    }

    public bool TryTakeLayout(out MobileControlLayout layout)
    {
        layout = _acceptedLayout;
        var saved = _layoutSaved;
        _layoutSaved = false;
        _editFinished = false;
        return saved;
    }

    public void BeginEditing()
    {
        if (Editing)
        {
            return;
        }
        Reset();
        Editing = true;
    }

    private void EndEditing(bool save)
    {
        if (save)
        {
            _acceptedLayout = Layout;
        }
        Reset();
        _layoutSaved = save;
        _editFinished = true;
    }

    public bool Consume(TouchContact contact, Vector2 point, int width, int height)
    {
        if (_editFinished)
        {
            return true;
        }
        if (_dragging && _editDevice == contact.Device && _editFinger == contact.Finger)
        {
            Layout = _dragMinimap ? _dragStartLayout.DragMinimap(width, height, point - _dragStart)
                : _dragIndex >= 0 ? _dragStartLayout.DragControl(width, height, _dragIndex, point - _dragStart)
                : _dragStartLayout.Drag(width, height, _dragRight, GroupDelta(point - _dragStart));
            if (contact.Phase == TouchPhase.Up)
            {
                _dragging = false;
            }
            return true;
        }
        if (_dragging || contact.Phase != TouchPhase.Down)
        {
            return true;
        }
        for (var index = 0; index < 7; index++)
        {
            if (!MobileControlLayout.EditorButton(width, height, index).Contains((int)point.X, (int)point.Y))
            {
                continue;
            }
            if (index == 1)
            {
                Layout = default;
            }
            else if (index == 3)
            {
                Layout = Layout.NextSize();
            }
            else if (index == 4)
            {
                Layout = Layout.NextOpacity();
            }
            else if (index == 5)
            {
                Individual = !Individual;
            }
            else if (index == 6)
            {
                Layout = Layout with { LeftHanded = !Layout.LeftHanded };
            }
            else
            {
                EndEditing(index == 0);
            }
            return true;
        }
        // Drag either half as a group; an editing contact never reaches the world pointer.
        var hit = new Point((int)point.X, (int)point.Y);
        _dragMinimap = MinimapVisible && Layout.MinimapHitBounds(width, height).Contains(hit);
        _dragIndex = Individual && !_dragMinimap ? Layout.Hit(width, height, hit) : -1;
        if (Individual && !_dragMinimap && _dragIndex < 0)
        {
            return true;
        }
        _dragRight = (point.X >= width / 2f) != Layout.LeftHanded;
        _dragStart = point;
        _dragStartLayout = Layout;
        _editDevice = contact.Device;
        _editFinger = contact.Finger;
        _dragging = true;
        return true;
    }

    private Vector2 GroupDelta(Vector2 delta)
    {
        if (_dragStartLayout.LeftHanded)
        {
            delta.X = -delta.X;
        }
        return delta;
    }

    public void Reset()
    {
        Editing = false;
        Individual = false;
        _dragIndex = -1;
        _dragMinimap = false;
        _dragging = false;
        _editFinished = false;
        _layoutSaved = false;
        Layout = _acceptedLayout;
    }
}
