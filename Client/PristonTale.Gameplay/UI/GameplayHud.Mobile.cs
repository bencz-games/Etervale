using Microsoft.Xna.Framework;
using PristonTale.Gameplay.UI.Input;
using PristonTale.Gameplay.UI.Rendering;

namespace PristonTale.Gameplay.UI;

public sealed partial class GameplayHud
{
    internal MobileShortcutAction MobileCombatActions { get; private set; }
    private bool IsMobile => _context.PlatformInput is not null;
    private bool _mobileMenu;
    internal bool MobileWindowOpen => IsMobile && (_mobileMenu || _systemMenu || _settingsOpen || SideWindowOpen
        || _inventorySlide.Open || _statusSlide.Open || _skillSlide.Open || _questWindow.Open || _questWindow.Visible
        || _partyWindow.Open || _partyWindow.Visible || _helpWindow.IsOpen || HoldsPlayer);
    private bool MobileBackAvailable => IsMobile && !PlayerDead && !_context.Presentation.AwaitingConfirmation
        && (MobileWindowOpen || KeyboardCaptured || _chat.Window.Open || _inventory.Dragging != Guid.Empty || _warehouse.Dragging != Guid.Empty);
    private bool MobileChatActions => IsMobile && !PlayerDead && _chat.Window.Focused && !ModalOpen && !_settingsOpen && !_context.Presentation.AwaitingConfirmation;
    private bool ChatVisible => !IsMobile || !MobileWindowOpen || _chat.Window.Focused;
    private bool ChatLifted => SideWindowOpen || IsMobile && !_chat.Window.Focused;
    private bool ChatContains(HudLayout layout, Point pointer) => ChatVisible && _chat.Window.Contains(layout, pointer, ChatLifted);

    private bool CapturesMobileMenu(HudLayout layout, Point pointer) => IsMobile && (MobileWindowOpen
        || MobileBackAvailable && MobileMenuLayout.TopButton(layout, 0).Contains(pointer)
        || MobileChatActions && MobileMenuLayout.TopButton(layout, 1).Contains(pointer));

    private bool ClickMobileMenu(HudLayout layout, Point pointer)
    {
        if (!IsMobile || PlayerDead || !_context.IsWindowActive || _context.Presentation.AwaitingConfirmation)
        {
            return false;
        }
        if (MobileChatActions && MobileMenuLayout.TopButton(layout, 1).Contains(pointer))
        {
            _chat.Submit(_clock.Elapsed.TotalMilliseconds, _chat.Window.Log.Tab, unfocusAfterSubmit: true);
            return true;
        }
        if (MobileBackAvailable && MobileMenuLayout.TopButton(layout, 0).Contains(pointer))
        {
            if (_mobileMenu)
            {
                _mobileMenu = false;
            }
            else if (_systemMenu)
            {
                _systemMenu = false;
                _mobileMenu = true;
            }
            else
            {
                ClosePanel();
            }
            return true;
        }
        if (_mobileMenu)
        {
            var index = MobileMenuLayout.Hit(layout, pointer, MobileMenuLayout.Count);
            _mobileMenu = false;
            if (index >= 0)
            {
                ApplyMobileShortcuts(MobileMenuLayout.Action(index), fromMenu: true);
            }
            return true;
        }
        if (_systemMenu)
        {
            switch (MobileMenuLayout.Hit(layout, pointer, MobileMenuLayout.SystemCount))
            {
                case 0:
                    _systemMenu = false;
                    _settingsOpen = true;
                    break;
                case 1:
                    _systemMenu = false;
                    _helpWindow.OpenHelp();
                    break;
                case 2:
                    _systemMenu = false;
                    ExitRequested?.Invoke();
                    break;
                case 3:
                    ApplyMobileShortcuts(MobileShortcutAction.Telemetry, fromMenu: true);
                    break;
            }
            return true;
        }
        return false;
    }

    private void DrawMobileMenu(HudLayout layout)
    {
        if (!IsMobile || PlayerDead || _context.Presentation.AwaitingConfirmation)
        {
            return;
        }
        if (_mobileMenu || _systemMenu)
        {
            _painter.Flush();
            _painter.Fill(new Rectangle(0, 0, layout.Width, layout.Height), Color.FromNonPremultiplied(0, 0, 0, 150));
            var count = _mobileMenu ? MobileMenuLayout.Count : MobileMenuLayout.SystemCount;
            for (var index = 0; index < count; index++)
            {
                var label = _mobileMenu ? MobileMenuLayout.Label(index) : index switch
                {
                    0 => "Settings", 1 => "Help", 2 => "Exit",
                    _ => _context.Presentation.Requested.PerformanceTelemetry ? "Metrics: on" : "Metrics: off"
                };
                DrawMobileButton(MobileMenuLayout.Entry(layout, index, count), label);
            }
        }
        if (MobileBackAvailable)
        {
            DrawMobileButton(MobileMenuLayout.TopButton(layout, 0), MobileChatActions ? "Cancel" : "Back");
        }
        if (MobileChatActions)
        {
            DrawMobileButton(MobileMenuLayout.TopButton(layout, 1), "Send");
        }
    }

    private void DrawMobileButton(Rectangle bounds, string label)
    {
        _painter.Fill(bounds, new Color(120, 110, 82));
        var inner = new Rectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 4, bounds.Height - 4);
        _painter.Fill(inner, new Color(30, 34, 41));
        _painter.TextCentered(label, bounds.Left, bounds.Right, bounds.Center.Y - 11, 0.75f);
    }

    internal bool MobileWorldTouchAllowed(Microsoft.Xna.Framework.Point point)
    {
        if (!_context.IsWindowActive || !MobileSticksAllowed || _context.Presentation.AwaitingConfirmation)
        {
            return false;
        }
        var layout = Layout();
        var pointer = layout.ToLogical(point);
        var design = new Microsoft.Xna.Framework.Point(pointer.X, pointer.Y - layout.BottomOffset);
        return !Captures(layout, pointer, design) && !ChatContains(layout, pointer);
    }
    private int _mobileTextBox;

    private void SyncMobileTextInput(bool clicked, Microsoft.Xna.Framework.Point pointer = default, HudLayout layout = default)
    {
        if (_context.PlatformInput is not { } input)
        {
            return;
        }
        var box = !_context.IsWindowActive || _context.Presentation.AwaitingConfirmation ? 0
            : _countBox.IsOpen ? 1 : _personalShop.SignOpen ? 2 : _clanWindow.Typing ? 3 : _chat.KeyboardCaptured ? 4 : 0;
        if (box == 0)
        {
            if (_mobileTextBox != 0)
            {
                input.HideTextInput();
            }
        }
        else if (box != _mobileTextBox || clicked && box == 4 && ChatContains(layout, pointer))
        {
            input.ShowTextInput();
        }
        _mobileTextBox = box;
    }

    private void ApplyMobileShortcuts(MobileShortcutAction actions, bool fromMenu = false)
    {
        if ((actions & MobileShortcutAction.Edit) != 0)
        {
            _context.PlatformInput.Sticks.SetEnabled(true);
            _context.PlatformInput.Sticks.BeginEditing();
            return;
        }
        if ((actions & MobileShortcutAction.Telemetry) != 0)
        {
            var settings = _context.Presentation.Requested;
            _context.Presentation.Requested = settings with { PerformanceTelemetry = !settings.PerformanceTelemetry };
        }
        if ((actions & MobileShortcutAction.Graphics) != 0)
        {
            _systemMenu = false;
            _settingsOpen = true;
            return;
        }
        if ((actions & MobileShortcutAction.Chat) != 0)
        {
            _chat.Window.OpenInput();
            return;
        }
        if ((actions & MobileShortcutAction.Map) != 0)
        {
            _mapVisible = !_mapVisible;
        }
        MobileCombatActions = actions & (MobileShortcutAction.Target | MobileShortcutAction.Attack | MobileShortcutAction.Skill
            | MobileShortcutAction.Talk | MobileShortcutAction.Item | MobileShortcutAction.Loot);
        // Keep one window transition per frame. A window opening also stops the sticks at the gameplay boundary.
        if ((actions & MobileShortcutAction.Inventory) != 0)
        {
            TogglePanel(_inventorySlide);
            HelpPetKey("InvenTory");
        }
        else if ((actions & MobileShortcutAction.Skills) != 0)
        {
            TogglePanel(_skillSlide);
            HelpPetKey("Skill");
        }
        else if ((actions & MobileShortcutAction.Status) != 0)
        {
            TogglePanel(_statusSlide);
            HelpPetKey("CarStatus");
        }
        else if ((actions & MobileShortcutAction.Quest) != 0)
        {
            ToggleQuestWindow();
            HelpPetKey("Quest");
        }
        else if ((actions & MobileShortcutAction.Party) != 0)
        {
            TogglePartyWindow();
            HelpPetKey("Party");
        }
        else if ((actions & MobileShortcutAction.System) != 0)
        {
            if (fromMenu)
            {
                _systemMenu = true;
                HelpPetKey("System");
            }
            else
            {
                _mobileMenu = true;
            }
        }

        if ((actions & MobileShortcutAction.Run) != 0)
        {
            RunToggleRequested?.Invoke();
            HelpPetKey("RunAndWalk");
        }

        // The belt controller retains the same inventory checks, pending requests and server authority as D1-D3.
        for (var box = 0; box < BeltKeys.Length; box++)
        {
            if ((actions & MobileShortcutBar.Action(box)) != 0)
            {
                _inventory.BeltKey(box, false);
                HelpPetKey("Potion_ShortKey", KeyIndex + box);
            }
        }
    }
}
