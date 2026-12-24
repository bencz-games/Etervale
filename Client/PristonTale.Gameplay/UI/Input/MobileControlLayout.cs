using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Rendering;
using PristonTale.Gameplay.UI.Widgets;

namespace PristonTale.Gameplay.UI.Input;

public readonly record struct MobileControlLayout(float LeftX, float LeftY, float RightX, float RightY,
    int Size = 0, int Opacity = 0, MobileControlPositions Positions = default, bool LeftHanded = false)
{
    public static MobileControlLayout From(ClientSettings settings) => new(settings.MobileLeftX, settings.MobileLeftY,
        settings.MobileRightX, settings.MobileRightY,
        settings.MobileControlSize == 100 ? 0 : settings.MobileControlSize,
        settings.MobileControlOpacity == 100 ? 0 : settings.MobileControlOpacity, settings.MobilePositions, settings.MobileLeftHanded);

    public ClientSettings Apply(ClientSettings settings) => settings with
    {
        MobileLeftX = LeftX, MobileLeftY = LeftY, MobileRightX = RightX, MobileRightY = RightY,
        MobileControlSize = ClientSettings.ValidMobileSize(Size),
        MobileControlOpacity = ClientSettings.ValidMobileOpacity(Opacity), MobilePositions = Positions, MobileLeftHanded = LeftHanded
    };

    internal const int MovementIndex = MobileShortcutBar.Count;
    internal const int CameraIndex = MovementIndex + 1;
    public float Alpha => ClientSettings.ValidMobileOpacity(Opacity) / 100f;

    public Rectangle StickBounds(int width, int height, bool camera) => ControlBounds(width, height, camera ? CameraIndex : MovementIndex);
    public Rectangle ShortcutBounds(int width, int height, int index) => ControlBounds(width, height, index);

    internal Rectangle MinimapHitBounds(int width, int height)
    {
        var layout = HudLayout.Create(width, height, mobile: true);
        return layout.ToPhysical(HudMinimap.Footprint(HudMinimap.Box(layout, Positions.Minimap)));
    }

    internal MobileControlLayout DragMinimap(int width, int height, Vector2 delta)
    {
        var layout = HudLayout.Create(width, height, mobile: true);
        var origin = HudMinimap.Box(layout);
        var current = HudMinimap.Box(layout, Positions.Minimap);
        var offset = new MobileControlOffset((current.X - origin.X + delta.X / layout.PixelScale) / layout.Width,
            (current.Y - origin.Y + delta.Y / layout.PixelScale) / layout.Height).Validated();
        var placed = HudMinimap.Box(layout, offset);
        var clamped = new MobileControlOffset((placed.X - origin.X) / (float)layout.Width, (placed.Y - origin.Y) / (float)layout.Height);
        return this with { Positions = Positions with { Minimap = clamped } };
    }

    private static bool Active(int index) => index >= MovementIndex || MobileShortcutBar.IsDirect(index);

    private static bool Right(int index) => index == CameraIndex || index < MovementIndex && !MobileShortcutBar.IsLeft(index);

    private Rectangle BaseBounds(int width, int height, int index)
    {
        var right = Right(index);
        var box = index >= MovementIndex ? MobileSticks.Bounds(width, height, right) : MobileShortcutBar.Bounds(width, height, index);
        box = Translate(box, Offset(width, height, right));
        var size = Math.Max(1, box.Width * ClientSettings.ValidMobileSize(Size) / 100);
        return new Rectangle(box.Center.X - size / 2, box.Center.Y - size / 2, size, size);
    }

    private Rectangle Candidate(int width, int height, int index)
    {
        var box = BaseBounds(width, height, index);
        var offset = Positions.Get(index).Validated();
        var scale = Math.Min(width, height);
        var right = Right(index);
        var minX = right ? width / 2 : 0;
        var maxX = (right ? width : width / 2) - box.Width;
        var minY = scale / 10;
        var maxY = height - scale / 4 - box.Height;
        if (offset == default || minX > maxX || minY > maxY)
        {
            return box;
        }
        return new Rectangle(Math.Clamp(box.X + (int)(offset.X * scale), minX, maxX),
            Math.Clamp(box.Y + (int)(offset.Y * scale), minY, maxY), box.Width, box.Height);
    }

    internal Rectangle ControlBounds(int width, int height, int index)
    {
        var box = LogicalBounds(width, height, index);
        return LeftHanded && !box.IsEmpty ? new Rectangle(width - box.Right, box.Y, box.Width, box.Height) : box;
    }

    private Rectangle LogicalBounds(int width, int height, int index)
    {
        if (width <= 0 || height <= 0 || (uint)index >= MobileControlPositions.Count)
        {
            return Rectangle.Empty;
        }
        var baseline = BaseBounds(width, height, index);
        if (Positions.Get(index) == default)
        {
            return baseline;
        }
        var candidate = Candidate(width, height, index);
        for (var other = 0; other < MobileControlPositions.Count; other++)
        {
            if (other != index && Active(other) && (candidate.Intersects(BaseBounds(width, height, other)) || candidate.Intersects(Candidate(width, height, other))))
            {
                return baseline;
            }
        }
        return candidate;
    }

    internal int Hit(int width, int height, Point point)
    {
        for (var index = 0; index < MobileControlPositions.Count; index++)
        {
            if (Active(index) && ControlBounds(width, height, index).Contains(point.X, point.Y))
            {
                return index;
            }
        }
        return -1;
    }

    internal MobileControlLayout DragControl(int width, int height, int index, Vector2 delta)
    {
        var scale = Math.Max(1, Math.Min(width, height));
        var baseline = BaseBounds(width, height, index);
        var current = LogicalBounds(width, height, index);
        if (LeftHanded)
        {
            delta.X = -delta.X;
        }
        var offset = new MobileControlOffset((current.X - baseline.X + delta.X) / scale, (current.Y - baseline.Y + delta.Y) / scale).Validated();
        var next = this with { Positions = Positions.With(index, offset) };
        return next.LogicalBounds(width, height, index) == next.Candidate(width, height, index) ? next : this;
    }

    internal MobileControlLayout NextSize() => this with { Size = Size switch { 80 => 90, 90 => 0, _ => 80 } };
    internal MobileControlLayout NextOpacity() => this with { Opacity = Opacity switch { 40 => 55, 55 => 70, 70 => 85, 85 => 0, _ => 40 } };

    private static Rectangle Group(int width, int height, bool right)
    {
        var result = MobileSticks.Bounds(width, height, right);
        for (var index = 0; index < MobileShortcutBar.Count; index++)
        {
            if (MobileShortcutBar.IsDirect(index) && MobileShortcutBar.IsLeft(index) != right)
            {
                result = Rectangle.Union(result, MobileShortcutBar.Bounds(width, height, index));
            }
        }
        return result;
    }

    private Point Offset(int width, int height, bool right)
    {
        var shortSide = Math.Min(width, height);
        if (shortSide < 64 || (right ? RightX == 0f && RightY == 0f : LeftX == 0f && LeftY == 0f))
        {
            return Point.Zero;
        }
        var group = Group(width, height, right);
        // Each group stays in its own half, below the editor commands and above the original bottom bar.
        var minimumX = (right ? width / 2 : 0) - group.Left;
        var maximumX = (right ? width : width / 2) - group.Right;
        var minimumY = shortSide / 10 - group.Top;
        var maximumY = height - shortSide / 4 - group.Bottom;
        return new Point(ClampOffset(right ? RightX : LeftX, shortSide, minimumX, maximumX),
            ClampOffset(right ? RightY : LeftY, shortSide, minimumY, maximumY));
    }

    private static int ClampOffset(float value, int scale, int minimum, int maximum) => minimum <= maximum
        ? Math.Clamp((int)(ClientSettings.ValidMobileOffset(value) * scale), minimum, maximum) : 0;

    private static Rectangle Translate(Rectangle box, Point offset) => new(box.X + offset.X, box.Y + offset.Y, box.Width, box.Height);

    internal MobileControlLayout Drag(int width, int height, bool right, Vector2 delta)
    {
        var side = Math.Max(1, Math.Min(width, height));
        var start = Offset(width, height, right);
        var candidate = right ? this with { RightX = (start.X + delta.X) / side, RightY = (start.Y + delta.Y) / side }
            : this with { LeftX = (start.X + delta.X) / side, LeftY = (start.Y + delta.Y) / side };
        var clamped = candidate.Offset(width, height, right);
        return right ? this with { RightX = clamped.X / (float)side, RightY = clamped.Y / (float)side }
            : this with { LeftX = clamped.X / (float)side, LeftY = clamped.Y / (float)side };
    }

    internal static Rectangle EditorButton(int width, int height, int index)
    {
        var shortSide = Math.Min(width, height);
        var size = Math.Max(1, shortSide / 10);
        var gap = Math.Max(1, shortSide / 100);
        const int count = 7;
        return new Rectangle(width / 2 - (count * size + (count - 1) * gap) / 2 + index * (size + gap), 0, size, size);
    }
}
