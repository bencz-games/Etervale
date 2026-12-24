using Microsoft.Xna.Framework;

namespace PristonTale.Gameplay.UI.Input;

[Flags]
public enum MobileShortcutAction
{
    None = 0,
    Potion1 = 1 << 0,
    Potion2 = 1 << 1,
    Potion3 = 1 << 2,
    Run = 1 << 3,
    Inventory = 1 << 4,
    Skills = 1 << 5,
    Status = 1 << 6,
    Quest = 1 << 7,
    Party = 1 << 8,
    System = 1 << 9,
    Edit = 1 << 10,
    Graphics = 1 << 11,
    Telemetry = 1 << 12,
    Target = 1 << 13,
    Attack = 1 << 14,
    Skill = 1 << 15,
    Chat = 1 << 16,
    Talk = 1 << 17,
    Item = 1 << 18,
    Loot = 1 << 19,
    Map = 1 << 20
}

// A shortcut claims its contact until Up. It emits one action on Down, never on a drag or a repeat.
// A fixed-size contact table bounds memory; repeated actions in the same frame are coalesced.
internal sealed class MobileShortcutBar
{
    internal const int Count = 21;
    private const int Capacity = 16;
    private struct Contact
    {
        public bool Held;
        public long Device;
        public long Finger;
        public MobileShortcutAction Action;
    }

    private readonly Contact[] _contacts = new Contact[Capacity];
    private MobileShortcutAction _pending;

    internal static MobileShortcutAction Action(int index) => (MobileShortcutAction)(1 << index);

    // Keep saved position indices stable. System's direct slot opens the context menu.
    internal static bool IsDirect(int index) => index is 0 or 1 or 2 or 9 or 13 or 14 or 15 or 16 or 17 or 19;

    // Both button rendering and hit testing use the same drawable-pixel rectangles.
    internal static Rectangle Bounds(int width, int height, int index)
    {
        if (width <= 0 || height <= 0 || (uint)index >= Count)
        {
            return Rectangle.Empty;
        }

        var shortSide = Math.Min(width, height);
        var size = Math.Max(1, shortSide / 10);
        var gap = Math.Max(1, shortSide / 100);
        var left = IsLeft(index);
        var local = index switch
        {
            10 => 4, 11 => 5, 12 => 6, 13 => 7, 14 => 8, 15 => 9,
            16 => 6, 17 => 7, 18 => 10, 19 => 11, 20 => 8, _ => left ? index : index - 4
        };
        const int columns = 3;
        var stick = MobileSticks.Bounds(width, height, !left);
        var x = left ? stick.Left : Math.Max(0, stick.Right - columns * size - (columns - 1) * gap);
        var y = Math.Max(0, stick.Top - 4 * (size + gap));
        return new Rectangle(x + local % columns * (size + gap), y + local / columns * (size + gap), size, size);
    }

    internal static bool IsLeft(int index) => index < 4 || index is 10 or 11 or 16 or 17 or 20;

    internal bool Consume(TouchContact touch, Vector2 point, int width, int height, MobileControlLayout layout)
    {
        var free = -1;
        for (var i = 0; i < _contacts.Length; i++)
        {
            ref var contact = ref _contacts[i];
            if (!contact.Held)
            {
                if (free < 0)
                {
                    free = i;
                }
            }
            else if (contact.Device == touch.Device && contact.Finger == touch.Finger)
            {
                if (touch.Phase == TouchPhase.Up)
                {
                    contact = default;
                }
                return true;
            }
        }

        if (touch.Phase != TouchPhase.Down)
        {
            return false;
        }

        for (var i = 0; i < Count; i++)
        {
            if (!IsDirect(i) || !layout.ShortcutBounds(width, height, i).Contains((int)point.X, (int)point.Y))
            {
                continue;
            }
            if (free >= 0)
            {
                _contacts[free] = new Contact { Held = true, Device = touch.Device, Finger = touch.Finger, Action = Action(i) };
                _pending |= Action(i);
            }
            // An excess contact is dropped rather than becoming a world click.
            return true;
        }
        return false;
    }

    internal MobileShortcutAction Held()
    {
        var result = MobileShortcutAction.None;
        foreach (var contact in _contacts)
        {
            if (contact.Held)
            {
                result |= contact.Action;
            }
        }
        return result;
    }

    internal MobileShortcutAction Take()
    {
        var result = _pending;
        _pending = MobileShortcutAction.None;
        return result;
    }

    internal void Reset()
    {
        Array.Clear(_contacts);
        _pending = MobileShortcutAction.None;
    }
}
