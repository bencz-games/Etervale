using Microsoft.Xna.Framework.Input;

namespace PristonTale.Gameplay.UI.Input;

public enum TouchPhase { Down = 1, Move = 2, Up = 3, Reset = 4 }

public readonly record struct TouchContact(TouchPhase Phase, long Device, long Finger, float X, float Y);

// A single pointer for the existing mouse-driven UI. Do not promote a second finger that is already down.
// A down/up pair in one SDL poll is exposed over two updates so edge-based widgets see both transitions.
public sealed class TouchPointer
{
    public const int Capacity = 512;
    private readonly Queue<TouchContact> _pending = new(Capacity);
    private bool _held;
    private bool _release;
    private long _device;
    private long _finger;
    private float _x;
    private float _y;

    public void Push(TouchContact contact)
    {
        if (contact.Phase == TouchPhase.Reset || !float.IsFinite(contact.X) || !float.IsFinite(contact.Y))
        {
            Reset();
            return;
        }

        if (_pending.Count == Capacity)
        {
            Reset();
            return;
        }

        _pending.Enqueue(contact);
    }

    public void Reset()
    {
        _pending.Clear();
        _release |= _held;
        _held = false;
    }

    public MouseState? ReadFrame(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            Reset();
            return null;
        }

        if (_release)
        {
            _release = false;
            return State(width, height, false);
        }

        while (_pending.TryDequeue(out var contact))
        {
            if (!_held)
            {
                if (contact.Phase != TouchPhase.Down)
                {
                    continue;
                }

                _device = contact.Device;
                _finger = contact.Finger;
                _held = true;
                SetPosition(contact);
                return State(width, height, true);
            }

            if (contact.Device != _device || contact.Finger != _finger)
            {
                continue;
            }

            if (contact.Phase == TouchPhase.Move)
            {
                SetPosition(contact);
            }
            else if (contact.Phase == TouchPhase.Up)
            {
                SetPosition(contact);
                _held = false;
                return State(width, height, false);
            }
        }

        return _held ? State(width, height, true) : null;
    }

    private void SetPosition(TouchContact contact)
    {
        _x = Math.Clamp(contact.X, 0f, 1f);
        _y = Math.Clamp(contact.Y, 0f, 1f);
    }

    private MouseState State(int width, int height, bool pressed)
    {
        var x = Math.Clamp((int)(_x * width), 0, width - 1);
        var y = Math.Clamp((int)(_y * height), 0, height - 1);
        return new MouseState(x, y, 0, pressed ? ButtonState.Pressed : ButtonState.Released,
            ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
    }
}
