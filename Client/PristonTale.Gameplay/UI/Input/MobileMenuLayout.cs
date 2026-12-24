using Microsoft.Xna.Framework;

namespace PristonTale.Gameplay.UI.Input;

internal static class MobileMenuLayout
{
    private static readonly (MobileShortcutAction Action, string Label)[] Entries =
    [
        (MobileShortcutAction.Run, "Run"), (MobileShortcutAction.Edit, "Edit"), (MobileShortcutAction.Graphics, "Gfx"),
        (MobileShortcutAction.Map, "Map"), (MobileShortcutAction.Inventory, "Inv"), (MobileShortcutAction.Skills, "Skills"),
        (MobileShortcutAction.Status, "Stats"), (MobileShortcutAction.Quest, "Quest"), (MobileShortcutAction.Party, "Party"),
        (MobileShortcutAction.System, "Menu"), (MobileShortcutAction.Item, "Item")
    ];

    internal static int Count => Entries.Length;
    internal const int SystemCount = 4;
    internal static MobileShortcutAction Action(int index) => Entries[index].Action;
    internal static string Label(int index) => Entries[index].Label;

    internal static Rectangle Entry(HudLayout layout, int index, int count)
    {
        const int columns = 3;
        const int gap = 10;
        var rows = (count + columns - 1) / columns;
        var width = Math.Min(660, layout.Width - 24);
        var buttonWidth = (width - (columns - 1) * gap) / columns;
        var height = Math.Min(76, (layout.Height - 150 - (rows - 1) * gap) / rows);
        var totalHeight = rows * height + (rows - 1) * gap;
        return new Rectangle((layout.Width - width) / 2 + index % columns * (buttonWidth + gap),
            (layout.Height - totalHeight) / 2 + index / columns * (height + gap), buttonWidth, height);
    }

    internal static int Hit(HudLayout layout, Point pointer, int count)
    {
        for (var index = 0; index < count; index++)
        {
            if (Entry(layout, index, count).Contains(pointer))
            {
                return index;
            }
        }
        return -1;
    }

    internal static Rectangle TopButton(HudLayout layout, int index) => new(layout.Width - 12 - (index + 1) * 142 + 10, 12, 132, 58);
}
