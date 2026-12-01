using Content.Shared._Tinystation.Knight.Components;
using Content.Shared._Tinystation.Knight.Events;
using Content.Server.Popups;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Timing;

namespace Content.Server._Tinystation.Knight.Systems;

public sealed partial class KnightRighteousFurySystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KnightRighteousFuryComponent, KnightRighteousFuryEvent>(OnFury);
        // DamageableSystem applies the damage in its own DamageDealtEvent handler; run after it so the
        // thresholds see the total including this hit.
        SubscribeLocalEvent<KnightRighteousFuryComponent, DamageDealtEvent>(OnDamageDealt, after: [typeof(DamageableSystem)]);
        SubscribeLocalEvent<KnightRighteousFuryComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<MeleeWeaponComponent, MeleeHitEvent>(OnMeleeHit);
    }

    private void OnDamageDealt(Entity<KnightRighteousFuryComponent> ent, ref DamageDealtEvent args)
    {
        if (ent.Comp.FuryActive || ent.Comp.BerserkActive)
            return;

        // Healing raises the same event; a knight in crit or dead can't rage.
        if (!args.Damage.AnyPositive() || !_mobState.IsAlive(ent))
            return;

        if (_timing.CurTime < ent.Comp.NextAutoTrigger)
            return;

        if (!TryComp<DamageableComponent>(ent, out _))
            return;

        var totalDamage = _damageable.GetTotalDamage((ent, null));
        var maxDamage = 200f;

        if (totalDamage / maxDamage >= ent.Comp.BerserkThreshold)
        {
            ActivateBerserk(ent);
            return;
        }

        if (totalDamage / maxDamage >= ent.Comp.AutoTriggerThreshold)
        {
            ActivateFury(ent);
        }
    }

    private void OnRefreshSpeed(EntityUid uid, KnightRighteousFuryComponent comp, RefreshMovementSpeedModifiersEvent args)
    {
        if (comp.BerserkActive)
            args.ModifySpeed(comp.BerserkSpeedMultiplier);
        else if (comp.FuryActive)
            args.ModifySpeed(comp.FurySpeedMultiplier);
    }

    private void OnMeleeHit(EntityUid uid, MeleeWeaponComponent component, MeleeHitEvent args)
    {
        if (!args.IsHit || args.HitEntities.Count == 0)
            return;

        if (!TryComp<KnightRighteousFuryComponent>(args.User, out var fury))
            return;

        if (!fury.FuryActive && !fury.BerserkActive)
            return;

        float multiplier = fury.BerserkActive ? fury.BerserkDamageMultiplier : fury.FuryDamageMultiplier;
        args.BonusDamage += args.BaseDamage * (multiplier - 1f);
    }

    private void OnFury(Entity<KnightRighteousFuryComponent> ent, ref KnightRighteousFuryEvent args)
    {
        if (ent.Comp.FuryActive || ent.Comp.BerserkActive)
            return;

        if (!TryComp<DamageableComponent>(ent, out _))
            return;

        var totalDamage = _damageable.GetTotalDamage((ent, null));
        var maxDamage = 200f;

        if (totalDamage / maxDamage >= ent.Comp.BerserkThreshold)
        {
            ActivateBerserk(ent);
        }
        else
        {
            ActivateFury(ent);
        }

        args.Handled = true;
    }

    private void ActivateFury(Entity<KnightRighteousFuryComponent> ent)
    {
        var (uid, comp) = ent;
        comp.FuryActive = true;
        comp.BerserkActive = false;
        comp.FuryEndTime = _timing.CurTime + TimeSpan.FromSeconds(comp.FuryDuration);
        comp.NextAutoTrigger = comp.FuryEndTime + TimeSpan.FromSeconds(comp.AutoTriggerCooldown);
        Dirty(uid, comp);

        _speed.RefreshMovementSpeedModifiers(uid);
        _popup.PopupEntity(Loc.GetString("knight-righteous-fury-activate"), uid, uid, PopupType.Large);
    }

    private void ActivateBerserk(Entity<KnightRighteousFuryComponent> ent)
    {
        var (uid, comp) = ent;
        comp.FuryActive = false;
        comp.BerserkActive = true;
        comp.FuryEndTime = _timing.CurTime + TimeSpan.FromSeconds(comp.FuryDuration);
        comp.NextAutoTrigger = comp.FuryEndTime + TimeSpan.FromSeconds(comp.AutoTriggerCooldown);
        Dirty(uid, comp);

        _speed.RefreshMovementSpeedModifiers(uid);

        _stun.TryUnstun(uid);
        _stun.ForceStandUp(uid);

        _popup.PopupEntity(Loc.GetString("knight-berserk-activate"), uid, uid, PopupType.LargeCaution);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KnightRighteousFuryComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!comp.FuryActive && !comp.BerserkActive)
                continue;

            if (_timing.CurTime < comp.FuryEndTime)
                continue;

            var wasBerserk = comp.BerserkActive;
            comp.FuryActive = false;
            comp.BerserkActive = false;
            Dirty(uid, comp);
            _speed.RefreshMovementSpeedModifiers(uid);

            if (wasBerserk)
            {
                _popup.PopupEntity(Loc.GetString("knight-berserk-end"), uid, uid, PopupType.Small);
            }
            else
            {
                _popup.PopupEntity(Loc.GetString("knight-righteous-fury-end"), uid, uid, PopupType.Small);
            }
        }
    }
}
