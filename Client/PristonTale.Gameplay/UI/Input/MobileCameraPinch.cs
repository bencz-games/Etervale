using Microsoft.Xna.Framework;

namespace PristonTale.Gameplay.UI.Input;

// A second contact starting in the camera pad turns orbit into zoom. Both contacts remain owned until release.
internal sealed class MobileCameraPinch
{
    private TouchContact _first, _second;
    private Vector2 _a, _b;
    private bool _primary, _secondary, _gesture;
    private float _delta;
    public bool Active => _gesture;

    private static bool Same(TouchContact a, TouchContact b) => a.Device == b.Device && a.Finger == b.Finger;

    public void TrackPrimary(TouchContact contact, Vector2 point)
    {
        _first = contact;
        _a = point;
        _primary = contact.Phase != TouchPhase.Up;
    }

    public void BeginSecond(TouchContact contact, Vector2 point)
    {
        if (!_primary || _gesture || Same(_first, contact))
        {
            return;
        }
        _second = contact;
        _b = point;
        _secondary = _gesture = true;
    }

    public bool Consume(TouchContact contact, Vector2 point, int width, int height)
    {
        if (!_gesture)
        {
            return false;
        }
        var first = _primary && Same(_first, contact);
        var second = _secondary && Same(_second, contact);
        if (!first && !second)
        {
            return false;
        }
        var before = Vector2.Distance(_a, _b);
        if (first)
        {
            _a = point;
            _primary = contact.Phase != TouchPhase.Up;
        }
        else
        {
            _b = point;
            _secondary = contact.Phase != TouchPhase.Up;
        }
        if (_primary && _secondary && contact.Phase == TouchPhase.Move)
        {
            var scale = Math.Max(1, Math.Min(width, height));
            _delta = Math.Clamp(_delta + (Vector2.Distance(_a, _b) - before) / scale, -0.15f, 0.15f);
        }
        _gesture = _primary || _secondary;
        return true;
    }

    public float Take()
    {
        var result = _delta;
        _delta = 0f;
        return result;
    }

    public void Reset()
    {
        _primary = _secondary = _gesture = false;
        _delta = 0f;
    }
}
