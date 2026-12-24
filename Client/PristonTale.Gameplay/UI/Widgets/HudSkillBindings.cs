using PristonTale.Simulation.Skills;
using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.Localization;

namespace PristonTale.Gameplay.UI.Widgets;

public sealed record HudSkillChoice(uint Id, string Name, int Rank, SkillMouseUse MouseUse);
public readonly record struct HudSkillShortcut(uint SkillId, SkillMouseUse Side);

public sealed class HudSkillBindings
{
    public const uint BasicAttackId = 0x11111111;
    public static readonly HudSkillChoice BasicAttack = new(BasicAttackId, "Basic attack", 1, SkillMouseUse.Both);
    private readonly Dictionary<uint, HudSkillChoice> _choices = new() { [BasicAttackId] = BasicAttack };
    // The F1 to F8 keys.
    public const int ShortcutCount = 8;
    private readonly HudSkillShortcut[] _shortcuts = new HudSkillShortcut[ShortcutCount];
    private KeyboardState _previousKeys;
    private MouseState _previousMouse;
    private uint _pressedSkill;
    private SkillMouseUse _pressedSide;
    private bool _boundDuringPress;

    // The saved record restores both sockets from the selected skill, which is 0 (the normal attack) until a skill is chosen.
    private uint _mobileChoiceId;
    private SkillMouseUse _mobileChoiceSide;
    public bool MobileSkillRight { get; private set; } = true;
    internal uint MobileChoiceId => _mobileChoiceId;

    internal void ClearMobileChoice()
    {
        _mobileChoiceId = 0;
        _mobileChoiceSide = SkillMouseUse.None;
    }

    internal bool TryAssignMobileShortcut(int index) => _mobileChoiceId != 0 && Assign(index, _mobileChoiceId, _mobileChoiceSide);

    internal HudSkillShortcut MobileShortcut(int index)
    {
        var slot = Shortcut(index);
        return CanSelect(slot.SkillId, slot.Side) ? slot : default;
    }

    internal bool ActivateMobileShortcut(int index)
    {
        if ((uint)index >= ShortcutCount)
        {
            return false;
        }
        var slot = MobileShortcut(index);
        if (!Select(slot.SkillId, slot.Side))
        {
            return false;
        }
        MobileSkillRight = slot.Side == SkillMouseUse.Right;
        return true;
    }

    internal bool ActivateMobileSocket(bool right)
    {
        var side = right ? SkillMouseUse.Right : SkillMouseUse.Left;
        if (!CanSelect(right ? RightSkillId : LeftSkillId, side))
        {
            return false;
        }
        MobileSkillRight = right;
        return true;
    }
    public uint LeftSkillId { get; private set; } = BasicAttackId;
    public uint RightSkillId { get; private set; } = BasicAttackId;
    public HudSkillChoice Left => _choices.GetValueOrDefault(LeftSkillId);
    public HudSkillChoice Right => _choices.GetValueOrDefault(RightSkillId);
    public HudSkillShortcut Shortcut(int index) => _shortcuts[index];

    // Set when a click asked for a socket the skill cannot use; Refusals counts them so the HUD shows each once.
    public string Refusal { get; private set; } = "";
    public int Refusals { get; private set; }

    // Offers the learned active skills to the sockets and short keys; an unlearned or lost skill falls back to the
    // basic attack.
    public void SyncLearned(IReadOnlyList<Skill> classSkills, IReadOnlyList<PristonTale.Simulation.Characters.OwnedSkillView> learned)
    {
        foreach (var code in _choices.Keys.Where(code => code != BasicAttackId).ToArray())
        {
            _choices.Remove(code);
        }

        foreach (var owned in learned)
        {
            foreach (var skill in classSkills)
            {
                if (skill.Code == owned.Code && owned.Rank > 0 && skill.MouseUse != SkillMouseUse.None)
                {
                    _choices[skill.Code] = new HudSkillChoice(skill.Code, DataText.SkillName(skill), owned.Rank, skill.MouseUse);
                }
            }
        }

        if (!_choices.ContainsKey(LeftSkillId))
        {
            LeftSkillId = BasicAttackId;
        }

        if (!_choices.ContainsKey(RightSkillId))
        {
            RightSkillId = BasicAttackId;
        }
    }

    public bool Assign(int index, uint skillId, SkillMouseUse side)
    {
        if (index < 0 || index >= _shortcuts.Length || !CanSelect(skillId, side))
        {
            return false;
        }

        // Original keeps one shortcut per skill and one skill per function key.
        for (var other = 0; other < _shortcuts.Length; other++)
        {
            if (_shortcuts[other].SkillId == skillId)
            {
                _shortcuts[other] = default;
            }
        }

        _shortcuts[index] = new HudSkillShortcut(skillId, side);
        return true;
    }

    public bool Select(uint skillId, SkillMouseUse side)
    {
        if (!CanSelect(skillId, side))
        {
            return false;
        }

        if (side == SkillMouseUse.Left)
        {
            LeftSkillId = skillId;
        }
        else
        {
            RightSkillId = skillId;
        }

        return true;
    }

    public void Update(KeyboardState keyboard, MouseState mouse, uint hoveredSkill, bool mobileSkillTouch = false)
    {
        if (mouse.LeftButton == ButtonState.Pressed && _previousMouse.LeftButton == ButtonState.Released)
        {
            if (mobileSkillTouch && hoveredSkill != 0)
            {
                ClearMobileChoice();
            }
            BeginPress(hoveredSkill, SkillMouseUse.Left);
        }
        else if (mouse.RightButton == ButtonState.Pressed && _previousMouse.RightButton == ButtonState.Released)
        {
            BeginPress(hoveredSkill, SkillMouseUse.Right);
        }

        var control = keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl);
        for (var index = 0; index < _shortcuts.Length && !control; index++)
        {
            var key = Keys.F1 + index;
            if (!keyboard.IsKeyDown(key) || _previousKeys.IsKeyDown(key))
            {
                continue;
            }

            if (hoveredSkill != 0)
            {
                var held = _pressedSide == SkillMouseUse.Left ? mouse.LeftButton : mouse.RightButton;
                if (_pressedSkill == hoveredSkill && held == ButtonState.Pressed && Assign(index, hoveredSkill, _pressedSide))
                {
                    _boundDuringPress = true;
                }
            }
            else
            {
                var shortcut = _shortcuts[index];
                Select(shortcut.SkillId, shortcut.Side);
            }
        }

        var released = _pressedSide == SkillMouseUse.Left ? mouse.LeftButton == ButtonState.Released : mouse.RightButton == ButtonState.Released;
        if (_pressedSkill != 0 && released)
        {
            if (!_boundDuringPress && hoveredSkill == _pressedSkill && !(mobileSkillTouch && _pressedSide == SkillMouseUse.Left
                    ? SelectMobileSkill(_pressedSkill)
                    : Select(_pressedSkill, _pressedSide))
                && _choices.TryGetValue(_pressedSkill, out var refused))
            {
                Refusal = ClientText.Format(refused.MouseUse == SkillMouseUse.Left ? "SkillWindow.OnlyLeft" : "SkillWindow.OnlyRight", refused.Name);
                Refusals++;
            }

            _pressedSkill = 0;
            _pressedSide = SkillMouseUse.None;
        }

        _previousKeys = keyboard;
        _previousMouse = mouse;
    }

    internal bool SelectMobileSkill(uint skillId)
    {
        var side = CanSelect(skillId, SkillMouseUse.Right) ? SkillMouseUse.Right : SkillMouseUse.Left;
        if (!Select(skillId, side))
        {
            return false;
        }
        MobileSkillRight = side == SkillMouseUse.Right;
        _mobileChoiceId = skillId;
        _mobileChoiceSide = side;
        return true;
    }

    private void BeginPress(uint skillId, SkillMouseUse side)
    {
        _pressedSkill = skillId;
        _pressedSide = side;
        _boundDuringPress = false;
    }

    private bool CanSelect(uint skillId, SkillMouseUse side)
    {
        return side is SkillMouseUse.Left or SkillMouseUse.Right
            && _choices.TryGetValue(skillId, out var skill) && skill.Rank > 0 && (skill.MouseUse & side) == side;
    }
}
