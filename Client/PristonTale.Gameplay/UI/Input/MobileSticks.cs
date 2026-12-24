using Microsoft.Xna.Framework;

namespace PristonTale.Gameplay.UI.Input;

// Contact ownership is fixed on Down; moving across another control never transfers ownership.
// Coordinates and layout are in drawable pixels, independent of the internal scene resolution.
public sealed class MobileSticks
{
    private struct Stick
    {
        public bool Held;
        public long Device;
        public long Finger;
        public Vector2 Axis;

        public readonly bool Owns(TouchContact contact) => Held && Device == contact.Device && Finger == contact.Finger;
    }

    private readonly MobileShortcutBar _shortcuts = new();
    private Stick _movement;
    private Stick _camera;
    private readonly MobileCameraPinch _pinch = new();
    private readonly MobileWorldGesture _world = new();
    public Func<Point, bool> WorldTouchAllowed { get; set; }
    public float TakeZoom() => Math.Clamp(_pinch.Take() + _world.TakeZoom(), -0.15f, 0.15f);
    public Point? TakeWorldTap() => _world.TakeTap();
    public MobileShortcutAction HeldShortcuts => _shortcuts.Held();
    private readonly MobileControlEditor _editor = new();
    public MobileControlLayout Layout => _editor.Layout;
    public bool Editing => _editor.Editing;
    public bool EditingIndividual => _editor.Individual;
    internal bool MinimapVisible { set => _editor.MinimapVisible = value; }

    public void Configure(MobileControlLayout layout) => _editor.Configure(layout);
    public bool TryTakeLayout(out MobileControlLayout layout) => _editor.TryTakeLayout(out layout);

    public void BeginEditing()
    {
        if (!Enabled || Editing)
        {
            return;
        }
        Reset();
        _editor.BeginEditing();
    }

    public bool Enabled { get; private set; }
    public Vector2 Movement => _movement.Axis;
    public Vector2 Orbit => _pinch.Active ? Vector2.Zero : _camera.Axis;
    public MobileShortcutAction TakeShortcuts() => _shortcuts.Take();

    public void SetEnabled(bool enabled)
    {
        if (Enabled != enabled)
        {
            Reset();
            Enabled = enabled;
        }
    }

    public void Reset()
    {
        _movement = default;
        _camera = default;
        _pinch.Reset();
        _world.Reset();
        _shortcuts.Reset();
        _editor.Reset();
    }

    public static Rectangle Bounds(int width, int height, bool camera)
    {
        if (width <= 0 || height <= 0)
        {
            return Rectangle.Empty;
        }

        var shortSide = Math.Min(width, height);
        var size = Math.Max(1, shortSide / 5);
        var margin = Math.Max(0, shortSide / 20);
        var x = camera ? width - size - margin : margin;
        // Leave the bottom HUD strip available to the original widgets.
        var y = Math.Max(0, height - size - shortSide / 4);
        return new Rectangle(x, y, size, size);
    }

    public bool Consume(TouchContact contact, int width, int height)
    {
        if (contact.Phase == TouchPhase.Reset || !float.IsFinite(contact.X) || !float.IsFinite(contact.Y))
        {
            Reset();
            return false;
        }

        if (!Enabled || width <= 0 || height <= 0)
        {
            return false;
        }

        var point = new Vector2(Math.Clamp(contact.X, 0f, 1f) * width, Math.Clamp(contact.Y, 0f, 1f) * height);
        if (_editor.CapturesContacts)
        {
            return _editor.Consume(contact, point, width, height);
        }
        if (_world.ConsumeExisting(contact, point, width, height))
        {
            return true;
        }
        if (_movement.Owns(contact))
        {
            Update(ref _movement, contact, point, Layout.StickBounds(width, height, false));
            return true;
        }

        if (_pinch.Consume(contact, point, width, height))
        {
            if (_camera.Owns(contact) && contact.Phase == TouchPhase.Up)
            {
                _camera = default;
            }
            return true;
        }
        if (_camera.Owns(contact))
        {
            Update(ref _camera, contact, point, Layout.StickBounds(width, height, true));
            _pinch.TrackPrimary(contact, point);
            return true;
        }

        if (_shortcuts.Consume(contact, point, width, height, Layout))
        {
            return true;
        }

        if (contact.Phase != TouchPhase.Down)
        {
            return false;
        }

        if (TryClaim(ref _movement, contact, point, Layout.StickBounds(width, height, false)))
        {
            return true;
        }

        var cameraBounds = Layout.StickBounds(width, height, true);
        if (_pinch.Active && cameraBounds.Contains((int)point.X, (int)point.Y))
        {
            return true;
        }
        if (_camera.Held && cameraBounds.Contains((int)point.X, (int)point.Y))
        {
            _pinch.BeginSecond(contact, point);
            _camera.Axis = Vector2.Zero;
            return true;
        }
        if (TryClaim(ref _camera, contact, point, cameraBounds))
        {
            _pinch.TrackPrimary(contact, point);
            return true;
        }
        if (WorldTouchAllowed?.Invoke(new Point((int)point.X, (int)point.Y)) == true)
        {
            _world.Begin(contact, point);
            return true;
        }
        return false;
    }

    private static bool TryClaim(ref Stick stick, TouchContact contact, Vector2 point, Rectangle bounds)
    {
        if (!bounds.Contains((int)point.X, (int)point.Y))
        {
            return false;
        }

        if (!stick.Held)
        {
            stick.Held = true;
            stick.Device = contact.Device;
            stick.Finger = contact.Finger;
            Update(ref stick, contact, point, bounds);
        }

        // A second Down inside an occupied stick is not a world click.
        return true;
    }

    private static void Update(ref Stick stick, TouchContact contact, Vector2 point, Rectangle bounds)
    {
        if (contact.Phase == TouchPhase.Up)
        {
            stick = default;
            return;
        }

        var radius = Math.Max(1f, bounds.Width * 0.5f);
        var axis = new Vector2((point.X - bounds.Center.X) / radius, (bounds.Center.Y - point.Y) / radius);
        var length = axis.Length();
        const float deadZone = 0.15f;
        stick.Axis = length <= deadZone ? Vector2.Zero : axis / length * Math.Clamp((length - deadZone) / (1f - deadZone), 0f, 1f);
    }
}
