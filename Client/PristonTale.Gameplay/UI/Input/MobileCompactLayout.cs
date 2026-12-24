using Microsoft.Xna.Framework;
using PristonTale.Gameplay.UI.Widgets;

namespace PristonTale.Gameplay.UI.Input;

// Draw and hit testing use the same logical HUD coordinates. The control overlay reserves the bottom quarter of the short side.
internal static class MobileCompactLayout
{
    private static int ShortSide(HudLayout layout) => Math.Max(1, Math.Min(layout.Width, layout.Height));
    private static int Gap(HudLayout layout) => Math.Max(1, ShortSide(layout) / 160);

    private static int SlotSize(HudLayout layout) => Math.Max(1, Math.Min(84,
        Math.Min(ShortSide(layout) / 10, (layout.Width - 7 * Gap(layout)) / HudSkillBindings.ShortcutCount)));

    internal static Rectangle Central(HudLayout layout)
    {
        var source = HudBar.MobileCentralSource;
        var height = Math.Max(1, Math.Min(source.Height, ShortSide(layout) / 4 - SlotSize(layout) - 2 * Gap(layout)));
        var width = Math.Max(1, Math.Min(layout.Width, height * source.Width / source.Height));
        return new Rectangle((layout.Width - width) / 2, layout.Height - height, width, height);
    }

    internal static Rectangle Slot(HudLayout layout, int index, bool assigning)
    {
        if ((uint)index >= HudSkillBindings.ShortcutCount)
        {
            return Rectangle.Empty;
        }
        var size = SlotSize(layout);
        var gap = Gap(layout);
        var width = HudSkillBindings.ShortcutCount * size + (HudSkillBindings.ShortcutCount - 1) * gap;
        var panelTop = layout.Mobile ? (layout.Height - 200) / 2 : layout.Height - 200;
        var top = assigning ? panelTop - size - gap : Central(layout).Top - size - gap;
        return new Rectangle((layout.Width - width) / 2 + index * (size + gap), Math.Max(0, top), size, size);
    }

    internal static int SlotAt(HudLayout layout, Point pointer, bool assigning)
    {
        for (var index = 0; index < HudSkillBindings.ShortcutCount; index++)
        {
            if (Slot(layout, index, assigning).Contains(pointer))
            {
                return index;
            }
        }
        return -1;
    }

    internal static bool TryCentralPoint(HudLayout layout, Point pointer, out Point design)
    {
        var target = Central(layout);
        if (!target.Contains(pointer))
        {
            design = default;
            return false;
        }
        var source = HudBar.MobileCentralSource;
        design = new Point(source.X + (int)((long)(pointer.X - target.X) * source.Width / target.Width),
            source.Y + (int)((long)(pointer.Y - target.Y) * source.Height / target.Height));
        return true;
    }
}
