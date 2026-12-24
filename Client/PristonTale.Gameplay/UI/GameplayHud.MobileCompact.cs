using PristonTale.Gameplay.UI.Rendering;
using Microsoft.Xna.Framework;
using PristonTale.Gameplay.Localization;
using PristonTale.Gameplay.UI.Input;
using PristonTale.Gameplay.UI.Inventory;
using PristonTale.Gameplay.UI.Widgets;

namespace PristonTale.Gameplay.UI;

public sealed partial class GameplayHud
{
    private static readonly string[] MobileSkillLabels = ["F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8"];
    private bool _mobileSkillPanelWasOpen;
    private string _mobileProfile;

    private bool MobileCompactShown => _context.PlatformInput is not null && MobileSticksAllowed
        && !_context.Presentation.AwaitingConfirmation && !_chat.Window.Focused && !_helpWindow.IsOpen;

    private bool MobileSkillPanelAllowed => _context.PlatformInput is not null && _skillSlide.FullyOpen && _skillMaster == 0
        && !PlayerDead && !HoldsPlayer && !ModalOpen && !_settingsOpen && !_systemMenu && !KeyboardCaptured
        && !_context.Presentation.AwaitingConfirmation && !_helpWindow.IsOpen;

    private void RestoreMobileSkillProfile()
    {
        if (_context.MobileSkills is not { } store)
        {
            return;
        }
        // Retain the fork's class/name key and on-disk format so an existing profile can be read.
        _mobileProfile ??= $"{_class}:{CharacterName}";
        store.Restore(_mobileProfile, _bindings);
    }

    private void SyncMobileSkillPanel()
    {
        var open = MobileSkillPanelAllowed;
        if (open != _mobileSkillPanelWasOpen)
        {
            _bindings.ClearMobileChoice();
            _mobileSkillPanelWasOpen = open;
        }
    }

    private bool CapturesMobileCompact(HudLayout layout, Point pointer) =>
        MobileCompactShown && (MobileCompactLayout.Central(layout).Contains(pointer) || MobileCompactLayout.SlotAt(layout, pointer, false) >= 0)
        || MobileSkillPanelAllowed && MobileCompactLayout.SlotAt(layout, pointer, true) >= 0;

    private bool ClickMobileCompact(HudLayout layout, Point pointer)
    {
        if (!_context.IsWindowActive || _context.Presentation.AwaitingConfirmation)
        {
            return false;
        }
        var assignment = MobileSkillPanelAllowed ? MobileCompactLayout.SlotAt(layout, pointer, true) : -1;
        if (assignment >= 0)
        {
            if (!_bindings.TryAssignMobileShortcut(assignment))
            {
                _notice.Show(ClientText.Get("Skill.LearnFirst"));
            }
            else if (_context.MobileSkills is { } store && _mobileProfile is not null && !store.QueueSave(_mobileProfile, _bindings))
            {
                _notice.Show("Skill shortcut could not be saved.");
            }
            return true;
        }
        if (!MobileCompactShown)
        {
            return false;
        }
        var index = MobileCompactLayout.SlotAt(layout, pointer, false);
        if (index >= 0)
        {
            _bindings.ActivateMobileShortcut(index);
            return true;
        }
        if (!MobileCompactLayout.TryCentralPoint(layout, pointer, out var design))
        {
            return false;
        }
        if (HudBar.Socket(false).Contains(design) || HudBar.Socket(true).Contains(design))
        {
            _bindings.ActivateMobileSocket(HudBar.Socket(true).Contains(design));
            return true;
        }
        // The compact region uses the same belt boxes and potion command as the classic interface.
        for (var box = 0; box < BeltKeys.Length; box++)
        {
            if (HudInventoryLayout.Belt(Point.Zero, box).Contains(design))
            {
                _inventory.BeltKey(box, false);
                HelpPetKey("Potion_ShortKey", KeyIndex + box);
                break;
            }
        }
        return true;
    }

    private void DrawMobileCompact(HudLayout layout, HudBarView view)
    {
        var previous = _painter.BeginRegion(HudBar.MobileCentralSource, MobileCompactLayout.Central(layout));
        try
        {
            _bar.DrawMobileCentral(_painter, _state, view);
            _inventoryPanel.DrawBelt(_painter, Point.Zero, _state, _inventory, _icons);
            _skillHud.DrawSockets(_painter, 0, _bindings.LeftSkillId, _bindings.RightSkillId, Cooldowns, SkillClockMs);
        }
        finally
        {
            _painter.EndRegion(previous);
        }
        DrawMobileSkillSlots(layout, false);
    }

    private void DrawMobileSkillSlots(HudLayout layout, bool assigning)
    {
        for (var index = 0; index < HudSkillBindings.ShortcutCount; index++)
        {
            var bounds = MobileCompactLayout.Slot(layout, index, assigning);
            var slot = _bindings.MobileShortcut(index);
            var selected = slot.SkillId != 0 && (assigning ? slot.SkillId == _bindings.MobileChoiceId
                : slot.SkillId == (_bindings.MobileSkillRight ? _bindings.RightSkillId : _bindings.LeftSkillId));
            _painter.Fill(bounds, selected ? new Color(163, 128, 62) : new Color(68, 70, 75));
            var inner = new Rectangle(bounds.X + 1, bounds.Y + 1, Math.Max(0, bounds.Width - 2), Math.Max(0, bounds.Height - 2));
            _painter.Fill(inner, new Color(23, 25, 30));
            var labelHeight = Math.Min(HudPainter.LineHeight, Math.Max(1, inner.Height / 2));
            var icon = new Rectangle(inner.X, inner.Y, inner.Width, Math.Max(0, inner.Height - labelHeight));
            if (icon.Width > 0 && icon.Height > 0)
            {
                _skillHud.DrawMobileShortcut(_painter, icon, slot.SkillId, Cooldowns, SkillClockMs);
            }
            if (bounds.Width >= 18 && bounds.Height >= 18)
            {
                _painter.TextCentered(MobileSkillLabels[index], bounds.X, bounds.Right, bounds.Bottom - labelHeight - 1, Color.White);
            }
        }
        if (assigning)
        {
            var first = MobileCompactLayout.Slot(layout, 0, true);
            _painter.TextCentered("Tap a learned skill, then F1-F8", 0, layout.Width, Math.Max(0, first.Top - HudPainter.LineHeight), Color.White);
        }
    }
}
