using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PristonTale.Contracts.World;
using PristonTale.Gameplay.UI.Input;
using PristonTale.Gameplay.UI.Widgets;
using PristonTale.Simulation.Skills;

namespace PristonTale.Gameplay.World;

public sealed partial class GameScene
{
    internal float MobileZoom { get; set; }
    internal Point? MobileTap { get; set; }
    internal bool MobileSkillRight { get; set; } = true;
    internal MobileShortcutAction MobileActions { get; set; }
    internal MobileShortcutAction MobileHeld { get; set; }
    private MobileShortcutAction _mobileCombat;
    private bool _mobileRight;
    private Guid _mobileDropId;

    private bool ActionHeld(MouseState mouse, bool right) => MobileControls
        ? _mobileRight == right && _mobileCombat != default && (MobileHeld & _mobileCombat) != 0
        : (right ? mouse.RightButton : mouse.LeftButton) == ButtonState.Pressed;

    private bool MobileWorldEnabled => MobileControls && CameraInputEnabled && !MovementLocked && !KeyboardCaptured;

    private void SelectMobileWorld(Point point)
    {
        if (TryCursorRay(point, out var lootRay) && _groundLoot is not null
            && _groundLoot.Pick(point, lootRay, out var dropId, out _, ShowAllDropLabels))
        {
            _mobileDropId = dropId;
            return;
        }
        if (_remote is not null && TryCursorRay(point, out var ray) && _remote.TryPick(ray, _remote.SelfEntityId, out var id, out var kind))
        {
            if (kind == EntityKind.Monster || kind == EntityKind.Player && Fights(id))
            {
                if (_attackInput.TargetId != id)
                {
                    ClearAttackTarget();
                }
                _targetSelection.Trace(id);
            }
            else
            {
                InteractWithTarget(id, kind, false, false);
            }
        }
        // Mobile world taps select or interact; locomotion belongs to the movement stick.
    }

    private void TryMobileLoot()
    {
        if (_groundLoot is null || _lootInteraction is null || _lootInteraction.Busy)
        {
            return;
        }
        if (_mobileDropId == Guid.Empty)
        {
            if (_groundLoot.TryFindNextMobile(PlayerFeet, 240f, Guid.Empty, out var next, out _))
            {
                _mobileDropId = next;
            }
            return;
        }
        if (!_groundLoot.TryGet(_mobileDropId, out var position))
        {
            _mobileDropId = Guid.Empty;
            return;
        }
        EndSkillTrace();
        CancelPendingCast();
        _mobileMoving = false;
        BeginLootApproach(_mobileDropId, position);
    }

    private void UpdateMobileCombat(MouseState mouse)
    {
        if (!MobileControls)
        {
            return;
        }
        if (!MobileWorldEnabled || _remote is null || _player is null)
        {
            _mobileCombat = default;
            return;
        }
        if ((MobileHeld & _mobileCombat) == 0)
        {
            _mobileCombat = default;
        }
        if (MobileTap is Point point && !SelfStunned && !SelfCasting)
        {
            EndSkillTrace();
            CancelPendingCast();
            SelectMobileWorld(point);
        }
        if (MobileActions == default || mouse.LeftButton == ButtonState.Pressed || mouse.RightButton == ButtonState.Pressed || SelfStunned)
        {
            return;
        }
        if ((MobileActions & MobileShortcutAction.Item) != 0)
        {
            _mobileDropId = _groundLoot is not null && _groundLoot.TryFindNextMobile(PlayerFeet, 240f, _mobileDropId, out var drop, out _)
                ? drop : Guid.Empty;
            return;
        }
        if ((MobileActions & MobileShortcutAction.Loot) != 0)
        {
            if (!SelfCasting)
            {
                TryMobileLoot();
            }
            return;
        }
        var id = _targetSelection.FrameId;
        if ((MobileActions & MobileShortcutAction.Target) != 0)
        {
            EndSkillTrace();
            CancelPendingCast();
            ClearAttackTarget();
            var target = _remote.NextMobileMonster(id, _playerBody.Position);
            if (target != 0)
            {
                _targetSelection.Trace(target);
            }
            _mobileCombat = default;
            return;
        }
        if (SelfCasting)
        {
            return;
        }
        if ((MobileActions & MobileShortcutAction.Talk) != 0)
        {
            var npc = _remote.NearestMobileNpc(_playerBody.Position, 640f);
            if (npc != 0)
            {
                EndSkillTrace();
                CancelPendingCast();
                InteractWithTarget(npc, EntityKind.Npc, false, false);
            }
            return;
        }
        var kind = EntityKind.None;
        if (!_remote.TryGetMobileTarget(id, out kind))
        {
            id = 0;
        }
        if ((MobileActions & MobileShortcutAction.Attack) != 0)
        {
            if (id == 0 || kind != EntityKind.Monster && !(kind == EntityKind.Player && Fights(id)))
            {
                id = _remote.NextMobileMonster(0, _playerBody.Position);
                kind = EntityKind.Monster;
            }
            if (id != 0)
            {
                EndSkillTrace();
                CancelPendingCast();
                _mobileCombat = MobileShortcutAction.Attack;
                _mobileRight = false;
                _hasMoveTarget = false;
                InteractWithTarget(id, kind, false, false);
            }
            return;
        }
        if ((MobileActions & MobileShortcutAction.Skill) == 0 || _skillFx is null)
        {
            return;
        }
        var right = MobileSkillRight;
        var code = right ? RightSkill : LeftSkill;
        if (code is 0 or HudSkillBindings.BasicAttackId || !SkillRuleCatalog.TryGet(code, out var rule))
        {
            return;
        }
        EndSkillTrace();
        _mobileCombat = MobileShortcutAction.Skill;
        _mobileRight = right;
        if (!CastAtTarget(code, rule, id, kind, right))
        {
            _mobileCombat = default;
        }
    }
}
