using System.Numerics;
using Content.Server._Goobstation.SpaceWhale.Threat;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Station.Components;
using Robust.Shared.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// Decides when the leviathan is in the round at all and what it is there for. The leviathan itself only
/// reacts to what it perceives; this system wakes it, brings it closer as the "call" grows, sends it to the
/// station for one visit and puts it back to sleep.
/// </summary>
/// <remarks>
/// It is rare on purpose. Nothing a crew does by accident wakes it: it takes a heavy bomb set off in deep
/// space, a sustained cannonade, or a small chance late in a long round. One awakening is one visit.
/// </remarks>
public sealed partial class LeviathanDirectorSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private ServerGameTicker _ticker = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private LeviathanBrainSystem _brain = default!;
    [Dependency] private LeviathanSensesSystem _senses = default!;
    [Dependency] private LeviathanAttacksSystem _attacks = default!;

    private static readonly EntProtoId LeviathanPrototype = "MobSpaceLeviathan";
    private static readonly ProtoId<DamageTypePrototype> StoredDamageType = "Blunt";
    private static readonly SoundSpecifier AnnouncementSound =
        new SoundPathSpecifier("/Audio/_Goobstation/Ambience/SpaceWhale/leviathan-appear.ogg");

    /// <summary>
    /// A grid smaller than this is a wreck or a shuttle, not a station, tiles across.
    /// </summary>
    private const float MinStationSize = 30f;

    /// <summary>
    /// The call right after a visit, should the leviathan stay awake for another one.
    /// </summary>
    private const float CallAfterVisit = 100f;

    /// <summary>
    /// How far from the station a creature has to be for a raid to go after it, tiles from the station's edge.
    /// </summary>
    private const float RaidMinDistance = 80f;

    /// <summary>
    /// How much attention a raid target is given: enough for a strike.
    /// </summary>
    private const float RaidInterest = 85f;

    /// <summary>
    /// Seconds until the next look for a raid target when there was nobody out in space.
    /// </summary>
    private const float RaidRetry = 30f;

    private const float ShipGunCall = 8f;
    private const float SpaceShotCall = 0.2f;
    private const float ThrustingShuttleCall = 0.2f;

    /// <summary>
    /// How far from the sides of the station the leviathan flies during a visit, tiles, and by how much that
    /// drifts in and out over <see cref="VisitMarginPeriod"/> seconds.
    /// </summary>
    private const float VisitMargin = 25f;
    private const float VisitMarginDrift = 5f;
    private const float VisitMarginPeriod = 100f;

    /// <summary>
    /// Seconds between two looks into the hull during a visit that has found nothing.
    /// </summary>
    private const float ProbeInterval = 60f;

    /// <summary>
    /// How much attention a probed place on the hull is given: enough to come and look, not enough to strike.
    /// </summary>
    private const float ProbeInterest = 50f;

    /// <summary>
    /// How far outside the hull the probed place lies, tiles. The leviathan circles a place it looks at nine
    /// tiles out, so this keeps it from going deeper than six tiles into the station.
    /// </summary>
    private const float ProbeStandOff = 3f;

    /// <summary>
    /// A probe goes for the hull on the side the leviathan is on, within this many degrees either way, so it
    /// does not cross the whole station to get there.
    /// </summary>
    private const float ProbeSpread = 35f;

    /// <summary>
    /// The visit begins once the leviathan is this close to the circle it closes in on, tiles.
    /// </summary>
    private const float ArrivalDistance = 40f;

    /// <summary>
    /// The longest the leviathan may take to arrive after the omen has run out, seconds.
    /// </summary>
    private const float ArrivalTimeout = 180f;

    private readonly List<Vector2> _raidTargets = new();
    private readonly Queue<TimeSpan> _cannonade = new();
    private TimeSpan _lastSalvo = TimeSpan.MinValue;

    private EntityUid? _leviathan;

    /// <summary>
    /// The leviathan this system is deleting itself, so its end is not mistaken for a kill.
    /// </summary>
    private EntityUid? _removing;

    private EntityUid _station;
    private MapId _mapId = MapId.Nullspace;
    private Vector2 _center;

    /// <summary>
    /// Half of the diagonal of the station: nothing of it lies further from its center.
    /// </summary>
    private float _stationRadius;

    /// <summary>
    /// Half of the longer and of the shorter side of the station, and the world direction of the longer one.
    /// </summary>
    private float _halfLong;
    private float _halfShort;
    private Vector2 _longAxis = Vector2.UnitX;

    private float _ringRadius;
    private bool _warned;
    private bool _killed;
    private int _visitsLeft;
    private float _storedDamage;
    private float _meals;
    private int _mealsNeeded;
    private float _visitDamage;
    private float _lastTotalDamage;
    private float _omenStartRadius;
    private bool _probing;
    private int _lastAlertness;
    private Vector2 _leaveDirection;
    private TimeSpan _nextRaid;
    private TimeSpan _nextRandomRoll;
    private TimeSpan _nextProbe;
    private TimeSpan _omenStarted;
    private TimeSpan _omenEnds;
    private TimeSpan _visitStarted;
    private TimeSpan _patienceEnds;
    private TimeSpan _visitDeadline;
    private float _accumulator;

    public LeviathanStage Stage { get; private set; }

    /// <summary>
    /// How strongly the leviathan is drawn to the station, 0 to <see cref="CallMax"/>. Grows while it is awake.
    /// </summary>
    public float Call { get; private set; }

    public const float CallMax = 500f;

    /// <summary>
    /// The leviathan this system has brought into the round, if it is awake.
    /// </summary>
    public EntityUid? Leviathan => _leviathan;

    private bool Active => _cfg.GetCVar(CCVars.WhaleEnabled) && !_cfg.GetCVar(CCVars.WhaleLegacy);

    /// <summary>
    /// True while a round is being played. A server that runs without the round flow at all, as test servers
    /// do, counts as playing.
    /// </summary>
    private bool InRound => _ticker.RunLevel == GameRunLevel.InRound || _ticker.DummyTicker;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<SpaceWhaleExplosionEvent>(OnExplosion);
        SubscribeLocalEvent<LeviathanDirectedComponent, LeviathanSwallowedEvent>(OnSwallowed);
        SubscribeLocalEvent<LeviathanDirectedComponent, EntityTerminatingEvent>(OnTerminating);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        Reset();
    }

    private void OnExplosion(SpaceWhaleExplosionEvent ev)
    {
        if (!Active || _killed)
            return;

        if (Stage != LeviathanStage.Asleep)
        {
            if (ev.Epicenter.MapId == _mapId)
                AddCall(ev.TotalIntensity switch { > 200f => 40f, > 50f => 18f, > 10f => 4f, _ => 0f });

            return;
        }

        // Only a heavy bomb, in open space, well away from the station: nothing that happens by accident.
        if (ev.TotalIntensity < _cfg.GetCVar(CCVars.WhaleWakeExplosionForce) ||
            _map.TryFindGridAt(ev.Epicenter, out _, out _) ||
            !TryFindStation(ev.Epicenter.MapId, out var station) ||
            (ev.Epicenter.Position - station.Center).Length() - station.Radius < _cfg.GetCVar(CCVars.WhaleWakeExplosionDistance))
        {
            return;
        }

        TryAwaken("a heavy explosion in deep space");
    }

    private void OnSwallowed(Entity<LeviathanDirectedComponent> ent, ref LeviathanSwallowedEvent args)
    {
        if (Stage is not (LeviathanStage.Omen or LeviathanStage.Visit))
            return;

        // A crew member fills it up; a corpse is half a meal, an animal a third.
        if (!HasComp<HumanoidProfileComponent>(args.Victim))
            _meals += 0.34f;
        else if (_mobState.IsDead(args.Victim))
            _meals += 0.5f;
        else
            _meals += 1f;
    }

    private void OnTerminating(Entity<LeviathanDirectedComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Owner == _removing)
        {
            _removing = null;
            return;
        }

        if (ent.Owner != _leviathan)
            return;

        // It was killed: the round is rid of it.
        _leviathan = null;
        Stage = LeviathanStage.Asleep;
        Call = 0f;
        _killed = true;
        _storedDamage = 0f;
    }

    /// <summary>
    /// Wakes the leviathan: it appears on its far circle around the station and the call starts to grow.
    /// </summary>
    /// <param name="reason">For the server log.</param>
    /// <param name="force">True wakes it in the lobby or after the round has ended as well. For admins.</param>
    /// <returns>False if it is already awake, was killed this round, or there is no station to haunt.</returns>
    public bool TryAwaken(string reason, bool force = false)
    {
        if (!Active || Stage != LeviathanStage.Asleep || _killed)
            return false;

        if (!force && !InRound)
            return false;

        if (!TryFindStation(null, out var station))
            return false;

        _station = station.Grid;
        _mapId = station.Map;
        _center = station.Center;
        _stationRadius = station.Radius;
        _halfLong = station.HalfLong;
        _halfShort = station.HalfShort;
        _longAxis = station.LongAxis;

        _ringRadius = _stationRadius + _cfg.GetCVar(CCVars.WhaleRingFar);
        _warned = false;
        _visitsLeft = Math.Max(1, _cfg.GetCVar(CCVars.WhaleVisitsPerAwakening));
        _nextRaid = _timing.CurTime + TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleRaidInterval));
        ForgetCannonade();

        var start = _center + _random.NextAngle().ToVec() * _ringRadius;
        var leviathan = Spawn(LeviathanPrototype, new MapCoordinates(start, _mapId));
        EnsureComp<LeviathanDirectedComponent>(leviathan);
        _leviathan = leviathan;
        _brain.SetAnchor(leviathan, _center, _ringRadius);

        // It carries the wounds of its last visit.
        if (_storedDamage > 0f)
        {
            _damageable.TryChangeDamage(
                leviathan,
                new DamageSpecifier(_prototype.Index(StoredDamageType), _storedDamage),
                ignoreResistances: true,
                interruptsDoAfters: false,
                ignoreGlobalModifiers: true);
        }

        Stage = LeviathanStage.Awake;
        Call = 0f;

        Announce("leviathan-awakening-announcement");
        Log.Info($"Leviathan awakened: {reason}. Spawned {ToPrettyString(leviathan)} at {start}.");
        return true;
    }

    /// <summary>
    /// A gun was fired. Ship guns add to the call and, fired for long enough, wake the leviathan.
    /// </summary>
    /// <param name="inSpace">True if the gun is not on any grid.</param>
    public void ReportGunshot(EntityUid gun, bool shipGun, bool inSpace)
    {
        if (!Active || _killed)
            return;

        var map = _transform.GetMapId(gun);

        if (Stage != LeviathanStage.Asleep)
        {
            if (map != _mapId)
                return;

            if (shipGun)
                AddCall(ShipGunCall);
            else if (inSpace)
                AddCall(SpaceShotCall);

            return;
        }

        // Only ship guns, and only where there is a station for it to come to.
        if (!shipGun || !InRound || !TryFindStation(map, out _))
            return;

        // What counts is for how long the guns keep firing, not how many rounds leave them: a rapid-fire gun,
        // or a battery wired to one button, empties thirty rounds within seconds, and that is a test, not a
        // battle. So all shots within one second are one.
        var second = TimeSpan.FromSeconds(Math.Floor(_timing.CurTime.TotalSeconds));
        if (second != _lastSalvo)
        {
            _lastSalvo = second;
            _cannonade.Enqueue(second);
        }

        var window = TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleWakeCannonadeWindow));
        while (_cannonade.TryPeek(out var oldest) && second - oldest > window)
            _cannonade.Dequeue();

        if (_cannonade.Count >= _cfg.GetCVar(CCVars.WhaleWakeCannonadeShots))
            TryAwaken("a ship gun cannonade");
    }

    /// <summary>
    /// Sets the call directly. For admins and tests.
    /// </summary>
    public void SetCall(float value)
    {
        Call = Math.Clamp(value, 0f, CallMax);
    }

    /// <summary>
    /// Sends an awake leviathan to the station now. The visit itself begins when it gets there.
    /// </summary>
    /// <param name="skipOmen">True skips the announcement and the time it would take to close in.</param>
    public bool TryStartVisit(bool skipOmen)
    {
        if (Stage != LeviathanStage.Awake || _leviathan == null)
            return false;

        BeginOmen(!skipOmen);
        if (skipOmen)
            _omenEnds = _omenStarted;

        return true;
    }

    /// <summary>
    /// Makes the leviathan end whatever it is doing and fly away.
    /// </summary>
    public bool TryOrderLeave()
    {
        if (_leviathan == null || Stage is LeviathanStage.Asleep or LeviathanStage.Leaving)
            return false;

        BeginLeaving("ordered away", false);
        return true;
    }

    /// <summary>
    /// Removes the leviathan and forgets everything: asleep, unhurt, not killed.
    /// </summary>
    public void Reset()
    {
        Remove();
        _storedDamage = 0f;
        _killed = false;
        _warned = false;
        _nextRandomRoll = TimeSpan.Zero;
        ForgetCannonade();
    }

    /// <summary>
    /// The map of the station the leviathan haunts or would haunt. For commands run without a player.
    /// </summary>
    public bool TryGetStationMap(out MapId map)
    {
        map = _mapId;
        if (Stage != LeviathanStage.Asleep && _mapId != MapId.Nullspace)
            return true;

        if (!TryFindStation(null, out var station))
            return false;

        map = station.Map;
        return true;
    }

    /// <summary>
    /// Numbers of the visit in progress, for the status command.
    /// </summary>
    public LeviathanVisitStatus GetVisitStatus()
    {
        var now = _timing.CurTime;
        return new LeviathanVisitStatus(
            MathF.Max(0f, (float) (_patienceEnds - now).TotalSeconds),
            _meals,
            _mealsNeeded,
            _visitDamage,
            _cfg.GetCVar(CCVars.WhaleVisitPain),
            _ringRadius,
            _killed);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < 1f)
            return;

        var elapsed = _accumulator;
        _accumulator = 0f;

        if (!Active)
        {
            // Switched off in the middle of things: nothing is left hanging around the station.
            Remove();
            return;
        }

        var now = _timing.CurTime;

        if (Stage == LeviathanStage.Asleep)
        {
            RollForWaking(now);
            return;
        }

        if (_leviathan is not { } leviathan || TerminatingOrDeleted(leviathan))
            return;

        switch (Stage)
        {
            case LeviathanStage.Awake:
                UpdateAwake(leviathan, now, elapsed);
                break;

            case LeviathanStage.Omen:
                UpdateOmen(leviathan, now);
                break;

            case LeviathanStage.Visit:
                UpdateVisit(leviathan, now);
                break;

            case LeviathanStage.Leaving:
                UpdateLeaving(leviathan);
                break;
        }
    }

    /// <summary>
    /// Late in a long round the leviathan may wake on its own, with a small chance every few minutes.
    /// </summary>
    private void RollForWaking(TimeSpan now)
    {
        if (_killed || now < _nextRandomRoll || !InRound)
            return;

        var roundTime = now - _ticker.RoundStartTimeSpan;
        if (roundTime.TotalSeconds < _cfg.GetCVar(CCVars.WhaleWakeRandomAfter))
            return;

        _nextRandomRoll = now + TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleWakeRandomInterval));
        if (_random.Prob(Math.Clamp(_cfg.GetCVar(CCVars.WhaleWakeRandomChance), 0f, 1f)))
            TryAwaken("on its own");
    }

    private void UpdateAwake(EntityUid leviathan, TimeSpan now, float elapsed)
    {
        AddCall(_cfg.GetCVar(CCVars.WhaleCallGrowth) * elapsed +
                _senses.CountThrustingShuttles(_mapId) * ThrustingShuttleCall * elapsed);

        // The circle it flies closes in on the station as the call grows.
        var raidAt = _cfg.GetCVar(CCVars.WhaleCallRaidAt);
        var visitAt = MathF.Max(_cfg.GetCVar(CCVars.WhaleCallVisitAt), raidAt + 1f);
        var far = _cfg.GetCVar(CCVars.WhaleRingFar);
        var near = MathF.Min(_cfg.GetCVar(CCVars.WhaleRingNear), far);
        var progress = Math.Clamp((Call - raidAt) / (visitAt - raidAt), 0f, 1f);
        SetRing(leviathan, _stationRadius + far + (near - far) * progress);

        if (!_warned && Call >= _cfg.GetCVar(CCVars.WhaleCallWarningAt))
        {
            _warned = true;
            Announce("leviathan-warning-announcement");
        }

        if (Call >= visitAt)
        {
            BeginOmen(true);
            return;
        }

        if (Call < raidAt || now < _nextRaid)
            return;

        if (!TryPickRaidTarget(out var target))
        {
            _nextRaid = now + TimeSpan.FromSeconds(RaidRetry);
            return;
        }

        _nextRaid = now + TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleRaidInterval));
        _senses.ReportNoise(new MapCoordinates(target, _mapId), float.MaxValue, RaidInterest);
    }

    private void BeginOmen(bool announce)
    {
        if (_leviathan is not { } leviathan)
            return;

        var now = _timing.CurTime;
        Stage = LeviathanStage.Omen;
        _omenStarted = now;
        _omenEnds = now + TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleVisitOmen));
        _omenStartRadius = _ringRadius;

        // What it eats and suffers on its way in already counts towards the visit.
        _meals = 0f;
        _visitDamage = 0f;
        _lastTotalDamage = GetTotalDamage(leviathan);
        _mealsNeeded = Math.Clamp(
            (int) MathF.Round(CountLivingPlayers() / (float) Math.Max(1, _cfg.GetCVar(CCVars.WhaleVisitPlayersPerMeal))),
            1,
            4);

        if (announce)
            Announce("leviathan-approaching-announcement");
    }

    /// <summary>
    /// The circle closes in on the station over the whole length of the omen, so the crew has that long to go
    /// quiet before it is upon them. The visit, and its patience, start once it has actually arrived.
    /// </summary>
    private void UpdateOmen(EntityUid leviathan, TimeSpan now)
    {
        TrackPain(leviathan);

        var length = (_omenEnds - _omenStarted).TotalSeconds;
        var progress = length <= 0.0 ? 1f : Math.Clamp((float) ((now - _omenStarted).TotalSeconds / length), 0f, 1f);
        var arrival = _stationRadius + VisitMargin;
        SetRing(leviathan, _omenStartRadius + (arrival - _omenStartRadius) * progress);

        if (now < _omenEnds)
            return;

        var offRing = MathF.Abs((_transform.GetWorldPosition(leviathan) - _center).Length() - arrival);
        if (offRing <= ArrivalDistance || now >= _omenEnds + TimeSpan.FromSeconds(ArrivalTimeout))
            BeginVisit();
    }

    private void BeginVisit()
    {
        var now = _timing.CurTime;
        Stage = LeviathanStage.Visit;
        _visitStarted = now;
        _patienceEnds = now + TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleVisitPatience));
        _visitDeadline = now + TimeSpan.FromSeconds(MathF.Max(_cfg.GetCVar(CCVars.WhaleVisitMax), _cfg.GetCVar(CCVars.WhaleVisitPatience)));
        _nextProbe = now;
        _probing = false;
        _lastAlertness = 0;
    }

    private void UpdateVisit(EntityUid leviathan, TimeSpan now)
    {
        TrackPain(leviathan);

        if (_visitDamage >= _cfg.GetCVar(CCVars.WhaleVisitPain))
        {
            // Hurt badly enough: it gives up what it has swallowed and goes.
            _attacks.Regurgitate(leviathan);
            _attacks.TryRoar(leviathan, true);
            BeginLeaving("hurt", true);
            return;
        }

        if (_meals >= _mealsNeeded)
        {
            BeginLeaving("sated", true);
            return;
        }

        if (now >= _patienceEnds || now >= _visitDeadline)
        {
            BeginLeaving("found nothing more", true);
            return;
        }

        // It follows the outline of the station rather than a circle around it, so the long sides are passed
        // as closely as the ends, and it drifts a little in and out as it goes.
        var drift = MathF.Sin((float) (now - _visitStarted).TotalSeconds / VisitMarginPeriod * MathF.Tau);
        _ringRadius = _stationRadius + VisitMargin;
        _brain.SetAnchorBox(leviathan, _center, _longAxis, _halfLong, _halfShort, VisitMargin + VisitMarginDrift * drift);

        if (!TryComp<LeviathanBrainComponent>(leviathan, out var brain))
            return;

        // Everything new that catches its attention keeps it around a little longer. A place this system has
        // pointed it at itself is not something it has found.
        var alertness = Alertness(brain.Behavior);
        if (alertness > _lastAlertness && !(_probing && alertness == 1))
        {
            _patienceEnds += TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleVisitPatienceBonus));
            if (_patienceEnds > _visitDeadline)
                _patienceEnds = _visitDeadline;
        }

        _lastAlertness = alertness;
        if (alertness != 0)
            return;

        _probing = false;

        // Half of its patience gone and nothing found: it starts nosing into the hull to look inside.
        var halfway = (_patienceEnds - now).TotalSeconds < _cfg.GetCVar(CCVars.WhaleVisitPatience) * 0.5f;
        if (!halfway || now < _nextProbe)
            return;

        _nextProbe = now + TimeSpan.FromSeconds(ProbeInterval);
        if (!TryPickHullPoint(_transform.GetWorldPosition(leviathan), out var place))
            return;

        _probing = true;
        _senses.ReportNoise(new MapCoordinates(place, _mapId), float.MaxValue, ProbeInterest);
    }

    /// <summary>
    /// How worked up a behaviour is: 0 for nothing of interest, 1 for a suspicion, 2 for prey.
    /// </summary>
    private static int Alertness(LeviathanBehavior behavior)
    {
        return behavior switch
        {
            LeviathanBehavior.Roam or LeviathanBehavior.Leave => 0,
            LeviathanBehavior.Inspect => 1,
            _ => 2,
        };
    }

    private void BeginLeaving(string reason, bool announce)
    {
        if (_leviathan is not { } leviathan)
            return;

        Stage = LeviathanStage.Leaving;

        _leaveDirection = _transform.GetWorldPosition(leviathan) - _center;
        if (_leaveDirection.LengthSquared() < 1f)
            _leaveDirection = _random.NextAngle().ToVec();

        _brain.SetEnabled(leviathan, true);
        _brain.OrderLeave(leviathan, _leaveDirection);
        if (announce)
            Announce("leviathan-leaving-announcement");

        Log.Info($"Leviathan is leaving the station: {reason}. Meals {_meals}/{_mealsNeeded}, damage taken {_visitDamage}.");
    }

    private void UpdateLeaving(EntityUid leviathan)
    {
        // An admin who steers it by hand or orders a strike must not strand it here: the order to leave stands.
        if (TryComp<LeviathanBrainComponent>(leviathan, out var brain) &&
            (!brain.Enabled || brain.Behavior != LeviathanBehavior.Leave))
        {
            _brain.SetEnabled(leviathan, true);
            _brain.OrderLeave(leviathan, _leaveDirection);
        }

        var far = _stationRadius + _cfg.GetCVar(CCVars.WhaleRingFar) * 0.7f;
        if ((_transform.GetWorldPosition(leviathan) - _center).Length() < far)
            return;

        _visitsLeft--;
        if (_visitsLeft > 0)
        {
            // Stays awake for another visit: back to its far circle.
            Stage = LeviathanStage.Awake;
            Call = CallAfterVisit;
            _warned = false;
            _brain.Resume(leviathan);
            _ringRadius = _stationRadius + _cfg.GetCVar(CCVars.WhaleRingFar);
            _brain.SetAnchor(leviathan, _center, _ringRadius);
            return;
        }

        // One awakening, one visit: it goes back to sleep and keeps its wounds. What it carries away in its
        // stomach is its meal; only pain or death make it give that up.
        _attacks.Digest(leviathan);
        _storedDamage = GetTotalDamage(leviathan);
        Remove();
    }

    /// <summary>
    /// Takes the leviathan out of the round without that counting as a kill.
    /// </summary>
    private void Remove()
    {
        if (_leviathan is { } leviathan && !TerminatingOrDeleted(leviathan))
        {
            _removing = leviathan;
            QueueDel(leviathan);
        }

        _leviathan = null;
        Stage = LeviathanStage.Asleep;
        Call = 0f;
    }

    private void ForgetCannonade()
    {
        _cannonade.Clear();
        _lastSalvo = TimeSpan.MinValue;
    }

    /// <summary>
    /// Adds the health the leviathan has lost since the last look to the pain of this visit. The damage events
    /// are no use for this: they also carry kinds of damage its body does not take at all.
    /// </summary>
    private void TrackPain(EntityUid leviathan)
    {
        var total = GetTotalDamage(leviathan);
        if (total > _lastTotalDamage)
            _visitDamage += total - _lastTotalDamage;

        _lastTotalDamage = total;
    }

#pragma warning disable CS0618 // Its wounds have to be read as a number: to measure pain and to give them back later.
    private float GetTotalDamage(EntityUid leviathan)
    {
        return _damageable.GetTotalDamage(leviathan).Float();
    }
#pragma warning restore CS0618

    /// <summary>
    /// Hands the circle to fly around the station to the brain, unless it has barely changed.
    /// </summary>
    private void SetRing(EntityUid leviathan, float radius)
    {
        if (MathF.Abs(radius - _ringRadius) < 5f)
            return;

        _ringRadius = radius;
        _brain.SetAnchor(leviathan, _center, radius);
    }

    private void AddCall(float amount)
    {
        if (Stage == LeviathanStage.Awake)
            Call = Math.Clamp(Call + amount, 0f, CallMax);
    }

    private void Announce(string message)
    {
        _chat.DispatchGlobalAnnouncement(
            Loc.GetString(message),
            playSound: true,
            announcementSound: AnnouncementSound,
            colorOverride: Color.Gold);
    }

    /// <summary>
    /// Picks someone out in space worth a raid: a player far from the station, on a wreck, a shuttle or alone.
    /// Those who hide inside something are not found this way either.
    /// </summary>
    private bool TryPickRaidTarget(out Vector2 target)
    {
        _raidTargets.Clear();

        var query = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var mobState, out var xform))
        {
            if (xform.MapID != _mapId || !_mobState.IsAlive(uid, mobState) || _container.IsEntityInContainer(uid))
                continue;

            var position = _transform.GetWorldPosition(xform);
            if ((position - _center).Length() - _stationRadius >= RaidMinDistance)
                _raidTargets.Add(position);
        }

        target = default;
        if (_raidTargets.Count == 0)
            return false;

        target = _random.Pick(_raidTargets);
        return true;
    }

    /// <summary>
    /// Picks a place just outside the hull of the station, on the side the leviathan is on.
    /// </summary>
    private bool TryPickHullPoint(Vector2 from, out Vector2 place)
    {
        place = default;
        if (TerminatingOrDeleted(_station))
            return false;

        var outward = from - _center;
        if (outward.LengthSquared() < 1f)
            outward = _random.NextAngle().ToVec();

        var direction = Angle.FromDegrees(_random.NextFloat(-ProbeSpread, ProbeSpread)).RotateVec(Vector2.Normalize(outward));

        // Walk in from outside until the first tile of the station itself.
        for (var distance = _stationRadius; distance >= 0f; distance -= 1f)
        {
            var candidate = _center + direction * distance;
            if (!_map.TryFindGridAt(_mapId, candidate, out var grid, out _) || grid != _station)
                continue;

            place = candidate + direction * ProbeStandOff;
            return true;
        }

        return false;
    }

    private int CountLivingPlayers()
    {
        var count = 0;
        var query = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var mobState, out var xform))
        {
            if (xform.MapID == _mapId && _mobState.IsAlive(uid, mobState))
                count++;
        }

        return count;
    }

    /// <summary>
    /// Finds the station the leviathan haunts: the largest station grid, on the given map or on any.
    /// </summary>
    private bool TryFindStation(MapId? map, out StationShape station)
    {
        station = default;
        var best = 0f;

        var query = EntityQueryEnumerator<BecomesStationComponent, MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var grid, out var xform))
        {
            if (map != null && xform.MapID != map || xform.MapID == MapId.Nullspace)
                continue;

            var box = grid.LocalAABB;
            var size = box.Size.Length();
            if (size < MinStationSize || size <= best || !HasComp<StationMemberComponent>(uid))
                continue;

            best = size;

            var matrix = _transform.GetWorldMatrix(xform);
            var axis = Vector2.TransformNormal(box.Width >= box.Height ? Vector2.UnitX : Vector2.UnitY, matrix);
            station = new StationShape(
                uid,
                xform.MapID,
                Vector2.Transform(box.Center, matrix),
                size * 0.5f,
                MathF.Max(box.Width, box.Height) * 0.5f,
                MathF.Min(box.Width, box.Height) * 0.5f,
                axis.LengthSquared() > 1e-6f ? Vector2.Normalize(axis) : Vector2.UnitX);
        }

        return best > 0f;
    }

    /// <summary>
    /// Where a station is and how big, as far as the leviathan's circles are concerned.
    /// </summary>
    /// <param name="Radius">Half of the diagonal: nothing of the station lies further from its center.</param>
    /// <param name="HalfLong">Half of the longer side.</param>
    /// <param name="HalfShort">Half of the shorter side.</param>
    /// <param name="LongAxis">World direction of the longer side.</param>
    private readonly record struct StationShape(
        EntityUid Grid,
        MapId Map,
        Vector2 Center,
        float Radius,
        float HalfLong,
        float HalfShort,
        Vector2 LongAxis);
}

public enum LeviathanStage : byte
{
    /// <summary>
    /// Not in the round.
    /// </summary>
    Asleep,

    /// <summary>
    /// Circling far out; the call is growing and it raids what it finds in space.
    /// </summary>
    Awake,

    /// <summary>
    /// The visit has been announced and it is closing in on the station.
    /// </summary>
    Omen,

    /// <summary>
    /// At the station.
    /// </summary>
    Visit,

    /// <summary>
    /// Flying away after a visit.
    /// </summary>
    Leaving,
}

/// <summary>
/// Numbers of the leviathan's visit, for the status command.
/// </summary>
/// <param name="Patience">Seconds until it loses interest in the station.</param>
/// <param name="Meals">How much it has eaten this visit.</param>
/// <param name="MealsNeeded">How much it needs to leave sated.</param>
/// <param name="Pain">Damage taken this visit.</param>
/// <param name="PainLimit">Damage that makes it leave.</param>
/// <param name="RingRadius">Radius of the circle it currently flies around the station, tiles.</param>
/// <param name="Killed">True if it was killed this round and will not return.</param>
public readonly record struct LeviathanVisitStatus(
    float Patience,
    float Meals,
    int MealsNeeded,
    float Pain,
    float PainLimit,
    float RingRadius,
    bool Killed);
