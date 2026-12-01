using Content.Shared.CCVar;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Tag;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.SpaceWhale.Threat;

public sealed partial class AwakeningTriggerSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private WhaleThreatSystem _threat = default!;
    [Dependency] private NoiseSourceSystem _noise = default!;
    [Dependency] private Content.Server._Tinystation.Leviathan.Systems.LeviathanSensesSystem _leviathanSenses = default!;
    [Dependency] private Content.Server._Tinystation.Leviathan.Systems.LeviathanDirectorSystem _leviathanDirector = default!;

    private static readonly ProtoId<TagPrototype> HeavyShipWeaponTag = "HeavyShipWeapon";

    private TimeSpan _nextDistanceCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SpaceWhaleExplosionEvent>(OnExplosion);
        SubscribeLocalEvent<GunComponent, GunShotEvent>(OnGunShot);
        _nextDistanceCheck = _timing.CurTime + TimeSpan.FromSeconds(30);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Tinystation: the old triggers only run when the old whale is switched back on.
        if (!_cfg.GetCVar(CCVars.WhaleEnabled) || !_cfg.GetCVar(CCVars.WhaleLegacy) || _timing.CurTime < _nextDistanceCheck)
            return;

        _nextDistanceCheck = _timing.CurTime + TimeSpan.FromSeconds(30);
        CheckFarHumanoids();
    }

    private void OnExplosion(SpaceWhaleExplosionEvent ev)
    {
        if (!_cfg.GetCVar(CCVars.WhaleEnabled) || !_cfg.GetCVar(CCVars.WhaleLegacy))
            return;

        if (ev.TotalIntensity <= _cfg.GetCVar(CCVars.WhaleAwakenNukeForce) || HasGridAt(ev.Epicenter))
            return;

        _threat.Awaken("major explosion in space");
    }

    private void OnGunShot(Entity<GunComponent> gun, ref GunShotEvent args)
    {
        if (!_cfg.GetCVar(CCVars.WhaleEnabled))
            return;

        var isHeavyShipWeapon = _tag.HasTag(gun.Owner, HeavyShipWeaponTag);

        // Tinystation: this system owns the only allowed subscription to the gun shot event, so until the old
        // whale is removed the shot is passed on to the new leviathan from here.
        if (!_cfg.GetCVar(CCVars.WhaleLegacy))
        {
            var inSpace = Transform(gun.Owner).GridUid == null;
            _leviathanSenses.ReportGunshot(gun.Owner, isHeavyShipWeapon, HasComp<BatteryAmmoProviderComponent>(gun.Owner));
            _leviathanDirector.ReportGunshot(gun.Owner, isHeavyShipWeapon, inSpace);
            return;
        }

        if (!isHeavyShipWeapon && Transform(gun.Owner).GridUid != null)
            return;

        if (!_threat.State.IsAwakened && isHeavyShipWeapon)
        {
            _threat.Awaken("ship weapon in space");
            return;
        }

        _noise.AddGunNoise(gun.Owner);
    }

    private void CheckFarHumanoids()
    {
        var state = _threat.State;
        if (state.IsAwakened)
            return;

        var awakenDistance = _cfg.GetCVar(CCVars.WhaleAwakenDistance);
        var awakenTime = TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleAwakenDistanceTime));
        var query = EntityQueryEnumerator<HumanoidProfileComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var mobState, out var xform))
        {
            if (_threat.IsLivingHumanoidFarFromStation(uid, xform, mobState, awakenDistance))
            {
                if (!state.FarFromStationSince.TryGetValue(uid, out var since))
                    state.FarFromStationSince[uid] = _timing.CurTime;
                else if (_timing.CurTime - since >= awakenTime)
                    _threat.Awaken("player far from station");
            }
            else
            {
                state.FarFromStationSince.Remove(uid);
            }
        }
    }

    private bool HasGridAt(MapCoordinates coords)
    {
        return _map.TryFindGridAt(coords, out _, out _);
    }
}
