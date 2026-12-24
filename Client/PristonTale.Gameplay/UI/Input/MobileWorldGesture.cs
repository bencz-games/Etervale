using Microsoft.Xna.Framework;

namespace PristonTale.Gameplay.UI.Input;

// World contacts are independent of HUD pointer contacts. A second contact cancels tap selection until all contacts end.
internal sealed class MobileWorldGesture
{
    private struct Finger
    {
        public bool Held;
        public long Device, Id;
        public Vector2 Position;
    }

    private readonly Finger[] _fingers = new Finger[16];
    private int _count;
    private bool _multitouch, _dragged;
    private Vector2 _start;
    private Point? _tap;
    private float _zoom;

    public void Begin(TouchContact contact, Vector2 point)
    {
        if (_count == 0)
        {
            _start = point;
            _dragged = _multitouch = false;
        }
        else
        {
            _multitouch = true;
        }
        for (var i = 0; i < _fingers.Length; i++)
        {
            if (!_fingers[i].Held)
            {
                _fingers[i] = new Finger { Held = true, Device = contact.Device, Id = contact.Finger, Position = point };
                _count++;
                return;
            }
        }
    }

    public bool ConsumeExisting(TouchContact contact, Vector2 point, int width, int height)
    {
        for (var i = 0; i < _fingers.Length; i++)
        {
            ref var finger = ref _fingers[i];
            if (!finger.Held || finger.Device != contact.Device || finger.Id != contact.Finger)
            {
                continue;
            }
            var scale = Math.Max(1, Math.Min(width, height));
            if (_count == 1 && Vector2.DistanceSquared(_start, point) > scale * scale * 0.0004f)
            {
                _dragged = true;
            }
            if (_count == 2 && contact.Phase == TouchPhase.Move)
            {
                for (var other = 0; other < _fingers.Length; other++)
                {
                    if (other != i && _fingers[other].Held)
                    {
                        var at = _fingers[other].Position;
                        _zoom = Math.Clamp(_zoom + (Vector2.Distance(point, at) - Vector2.Distance(finger.Position, at)) / scale, -0.15f, 0.15f);
                        break;
                    }
                }
            }
            if (contact.Phase == TouchPhase.Up)
            {
                if (_count == 1 && !_multitouch && !_dragged)
                {
                    _tap = new Point(Math.Clamp((int)MathF.Round(point.X), 0, width - 1), Math.Clamp((int)MathF.Round(point.Y), 0, height - 1));
                }
                finger = default;
                _count--;
            }
            else if (contact.Phase == TouchPhase.Move)
            {
                finger.Position = point;
            }
            return true;
        }
        return false;
    }

    public Point? TakeTap()
    {
        var tap = _tap;
        _tap = null;
        return tap;
    }

    public float TakeZoom()
    {
        var zoom = _zoom;
        _zoom = 0f;
        return zoom;
    }

    public void Reset()
    {
        Array.Clear(_fingers);
        _count = 0;
        _tap = null;
        _zoom = 0f;
        _multitouch = _dragged = false;
    }
}
