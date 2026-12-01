using System.Numerics;
using Content.Server._Goobstation.SpaceWhale.Threat;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Shared.Chat;
using Content.Shared.Chat.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Ghost.Components;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// Sight, hearing, the sense of life and the memory of pain of the leviathan, and the attention built on them.
/// </summary>
/// <remarks>
/// Everything the leviathan does is driven by what this system has noticed. A creature that keeps still, stays
/// quiet and stays behind something opaque is never added here and therefore never attacked.
/// </remarks>
public sealed partial class LeviathanSensesSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private LeviathanLocomotionSystem _locomotion = default!;
    [Dependency] private IGameTiming _timing = default!;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<LeviathanComponent> _leviathanQuery = default!;
    [Dependency] private EntityQuery<LeviathanSegmentComponent> _segmentQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;

    private static readonly ProtoId<EmotePrototype> ScreamEmote = "Scream";

    // How far each kind of noise carries (tiles) and how much interest one occurrence adds.
    private const float SpeechRange = 8f;
    private const float SpeechInterest = 10f;
    private const float ScreamRange = 15f;
    private const float ScreamInterest = 30f;
    private const float BulletRange = 25f;
    private const float EnergyShotRange = 12f;
    private const float ShipGunRange = 150f;
    private const float ShotInterest = 25f;
    private const float ShipGunInterest = 40f;
    private const float ShuttleRange = 80f;
    private const float ShuttleInterestPerSecond = 10f;

    /// <summary>
    /// Interest lost per second by a noise or a memory. Slower than for a creature, so there is time to go and look.
    /// </summary>
    private const float StimulusDecay = 2f;

    /// <summary>
    /// Interest lost per second by a place where blood was spilled: it draws the leviathan back for minutes.
    /// </summary>
    private const float BloodDecay = 0.1f;

    /// <summary>
    /// Seconds a place where blood was spilled is left alone after the leviathan has looked at it and found
    /// nothing. Then it draws the leviathan back.
    /// </summary>
    private const float BloodRevisitInterval = 60f;

    /// <summary>
    /// A creature lost with less interest than this leaves no memory behind.
    /// </summary>
    private const float MinMemoryInterest = 10f;

    /// <summary>
    /// A hit that the armor absorbed completely still marks whoever dealt it.
    /// </summary>
    private const float AbsorbedHitPain = 0.01f;

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();
    private readonly HashSet<Entity<ActorComponent>> _players = new();
    private readonly Dictionary<EntityUid, bool> _listeners = new();
    private readonly List<EntityUid> _lost = new();
    private readonly List<EntityUid> _forgiven = new();
    private float _shuttleAccumulator;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LeviathanComponent, BeforeDamageChangedEvent>(OnHeadHit);
        SubscribeLocalEvent<LeviathanSegmentComponent, BeforeDamageChangedEvent>(OnSegmentHit);
        SubscribeLocalEvent<LeviathanComponent, DamageDealtEvent>(OnHeadDamaged);

        SubscribeLocalEvent<EntitySpokeEvent>(OnEntitySpoke);
        SubscribeLocalEvent<MobStateComponent, EmoteEvent>(OnEmote);
        SubscribeLocalEvent<SpaceWhaleExplosionEvent>(OnExplosion);
    }

    private void OnHeadHit(Entity<LeviathanComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Damage.AnyPositive())
            RecordPain(ent.Owner, args.Origin, AbsorbedHitPain);
    }

    private void OnSegmentHit(Entity<LeviathanSegmentComponent> ent, ref BeforeDamageChangedEvent args)
    {
        // Read through a copy: the segment component belongs to the body system.
        var head = ent.Comp.Head;
        if (args.Damage.AnyPositive())
            RecordPain(head, args.Origin, AbsorbedHitPain);
    }

    private void OnHeadDamaged(Entity<LeviathanComponent> ent, ref DamageDealtEvent args)
    {
        // Damage relayed from segments arrives here as well, so this alone covers the whole body.
        if (args.Damage.AnyPositive())
            RecordPain(ent.Owner, args.Origin, args.Damage.GetTotal().Float());
    }

    private void OnEntitySpoke(EntitySpokeEvent args)
    {
        // A whisper, which is also what talking into a radio sounds like to bystanders, is too quiet to hear.
        if (args.ObfuscatedMessage != null)
            return;

        ReportNoise(_transform.GetMapCoordinates(args.Source), SpeechRange, SpeechInterest);
    }

    private void OnEmote(Entity<MobStateComponent> ent, ref EmoteEvent args)
    {
        if (args.Emote.ID == ScreamEmote)
            ReportNoise(_transform.GetMapCoordinates(ent.Owner), ScreamRange, ScreamInterest);
    }

    private void OnExplosion(SpaceWhaleExplosionEvent args)
    {
        if (args.TotalIntensity < 10f)
            return;

        // 30 tiles for a firecracker, about 115 for a grenade bundle, 200 for a syndicate bomb.
        var magnitude = MathF.Log10(args.TotalIntensity / 10f);
        ReportNoise(
            args.Epicenter,
            Math.Clamp(30f + 65f * magnitude, 30f, 200f),
            Math.Clamp(60f + 15f * magnitude, 60f, 100f));
    }

    /// <summary>
    /// Tells every leviathan within <paramref name="range"/> of a place that something loud has happened there.
    /// </summary>
    /// <param name="interest">How much attention one such noise is worth, on the 0 to 100 scale.</param>
    /// <param name="source">
    /// The thing that makes the noise, if it keeps making it as it moves. Its noises add up wherever it goes,
    /// and the place the leviathan cares about moves with it.
    /// </param>
    public void ReportNoise(MapCoordinates origin, float range, float interest, EntityUid? source = null)
    {
        if (origin.MapId == MapId.Nullspace)
            return;

        var query = EntityQueryEnumerator<LeviathanSensesComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID != origin.MapId)
                continue;

            if ((_transform.GetWorldPosition(xform) - origin.Position).LengthSquared() > range * range)
                continue;

            AddStimulus(comp, origin.Position, interest, LeviathanStimulusKind.Noise, source);
        }
    }

    /// <summary>
    /// A shot was fired. Bullets are loud, energy weapons are not, ship guns are heard across the sector.
    /// </summary>
    public void ReportGunshot(EntityUid gun, bool shipGun, bool energy)
    {
        var origin = _transform.GetMapCoordinates(gun);
        if (shipGun)
            ReportNoise(origin, ShipGunRange, ShipGunInterest);
        else
            ReportNoise(origin, energy ? EnergyShotRange : BulletRange, ShotInterest);
    }

    /// <summary>
    /// Makes a leviathan remember a place where blood was spilled.
    /// </summary>
    public void ReportBlood(Entity<LeviathanSensesComponent?> ent, Vector2 position, float interest)
    {
        if (Resolve(ent, ref ent.Comp, false))
            AddStimulus(ent.Comp, position, interest, LeviathanStimulusKind.Blood);
    }

    /// <summary>
    /// The creature or place the leviathan cares about most. Returns false if nothing interests it at all.
    /// </summary>
    public bool TryGetAttention(Entity<LeviathanSensesComponent?> ent, out LeviathanAttention attention)
    {
        attention = default;
        if (!Resolve(ent, ref ent.Comp, false))
            return false;

        var best = 0f;
        foreach (var (uid, tracked) in ent.Comp.Tracked)
        {
            if (tracked.Interest <= best)
                continue;

            best = tracked.Interest;
            attention = new LeviathanAttention(uid, tracked.LastPosition, tracked.Interest, tracked.Visible, tracked.Incapacitated);
        }

        var now = _timing.CurTime;
        foreach (var stimulus in ent.Comp.Stimuli)
        {
            if (stimulus.Interest <= best || now < stimulus.IgnoredUntil)
                continue;

            best = stimulus.Interest;
            attention = new LeviathanAttention(null, stimulus.Position, stimulus.Interest, false, false, stimulus.Source);
        }

        return best > 0f;
    }

    /// <summary>
    /// Whoever hurt the leviathan most lately, with their current position: pain is not fooled by walls.
    /// </summary>
    public bool TryGetRetaliation(Entity<LeviathanSensesComponent?> ent, out EntityUid offender, out Vector2 position)
    {
        offender = default;
        position = default;

        if (!Resolve(ent, ref ent.Comp, false) ||
            ent.Comp.Retaliation is not { } target ||
            _timing.CurTime >= ent.Comp.RetaliationUntil ||
            TerminatingOrDeleted(target))
        {
            return false;
        }

        var xform = Transform(target);
        if (xform.MapID != Transform(ent).MapID)
            return false;

        offender = target;
        position = _transform.GetWorldPosition(xform);
        return true;
    }

    /// <summary>
    /// Where the leviathan believes a creature to be: where it last saw, heard or felt it.
    /// </summary>
    public bool TryGetKnownPosition(Entity<LeviathanSensesComponent?> ent, EntityUid target, out Vector2 position)
    {
        position = default;
        if (!Resolve(ent, ref ent.Comp, false) || !ent.Comp.Tracked.TryGetValue(target, out var tracked))
            return false;

        position = tracked.LastPosition;
        return true;
    }

    /// <summary>
    /// Where the leviathan last heard a thing that makes noise as it moves, such as a shuttle under thrust.
    /// </summary>
    public bool TryGetNoisePosition(Entity<LeviathanSensesComponent?> ent, EntityUid source, out Vector2 position)
    {
        position = default;
        if (!Resolve(ent, ref ent.Comp, false))
            return false;

        foreach (var stimulus in ent.Comp.Stimuli)
        {
            if (stimulus.Source != source)
                continue;

            position = stimulus.Position;
            return true;
        }

        return false;
    }

    /// <summary>
    /// How many shuttles on a map have their engines firing right now.
    /// </summary>
    public int CountThrustingShuttles(MapId map)
    {
        var count = 0;
        var query = EntityQueryEnumerator<ShuttleComponent, TransformComponent>();
        while (query.MoveNext(out _, out var shuttle, out var xform))
        {
            if (xform.MapID == map && shuttle.ThrustDirections != DirectionFlag.None)
                count++;
        }

        return count;
    }

    /// <summary>
    /// Current interest in a creature, 0 if it is unknown.
    /// </summary>
    public float GetInterest(Entity<LeviathanSensesComponent?> ent, EntityUid target)
    {
        return Resolve(ent, ref ent.Comp, false) && ent.Comp.Tracked.TryGetValue(target, out var tracked)
            ? tracked.Interest
            : 0f;
    }

    /// <summary>
    /// Drops everything remembered about a creature, for example after it has been swallowed.
    /// </summary>
    public void Forget(Entity<LeviathanSensesComponent?> ent, EntityUid target)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        ent.Comp.Tracked.Remove(target);
        ent.Comp.Pain.Remove(target);
        if (ent.Comp.Retaliation == target)
            ent.Comp.Retaliation = null;
    }

    /// <summary>
    /// Settles the noises and memories around a place: it has been looked at and nothing was there. Noises are
    /// forgotten; blood is only left alone for a while and then draws the leviathan back.
    /// </summary>
    public void DismissStimuli(Entity<LeviathanSensesComponent?> ent, Vector2 position, float radius)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        var ignoredUntil = _timing.CurTime + TimeSpan.FromSeconds(BloodRevisitInterval);
        var stimuli = ent.Comp.Stimuli;
        for (var i = stimuli.Count - 1; i >= 0; i--)
        {
            if ((stimuli[i].Position - position).LengthSquared() > radius * radius)
                continue;

            if (stimuli[i].Kind == LeviathanStimulusKind.Blood)
                stimuli[i].IgnoredUntil = ignoredUntil;
            else
                stimuli.RemoveAt(i);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _shuttleAccumulator += frameTime;
        if (_shuttleAccumulator >= 1f)
        {
            _shuttleAccumulator -= 1f;
            ListenForShuttles();
        }

        var query = EntityQueryEnumerator<LeviathanSensesComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            comp.ScanAccumulator += frameTime;
            if (comp.ScanAccumulator < comp.ScanInterval)
                continue;

            var elapsed = comp.ScanAccumulator;
            comp.ScanAccumulator = 0f;
            Scan((uid, comp), xform, elapsed);
        }
    }

    private void Scan(Entity<LeviathanSensesComponent> ent, TransformComponent xform, float elapsed)
    {
        var comp = ent.Comp;
        var now = _timing.CurTime;
        var map = xform.MapID;
        var headPosition = _transform.GetWorldPosition(xform);
        var forward = _locomotion.GetForward(ent.Owner);
        var coneCos = MathF.Cos(comp.SightCone * 0.5f * MathF.PI / 180f);

        // Moved to another map: the places it remembers are not there.
        if (comp.Map != map)
        {
            if (comp.Map != MapId.Nullspace)
            {
                comp.Tracked.Clear();
                comp.Stimuli.Clear();
            }

            comp.Map = map;
        }

        UpdateRetaliation(comp, now);

        _mobs.Clear();
        _lookup.GetEntitiesInRange(new MapCoordinates(headPosition, map), comp.SightRange, _mobs, LookupFlags.Uncontained);

        foreach (var mob in _mobs)
        {
            var target = mob.Owner;
            if (target == ent.Owner ||
                _leviathanQuery.HasComp(target) ||
                _segmentQuery.HasComp(target) ||
                _itemQuery.HasComp(target))
            {
                continue;
            }

            var position = _transform.GetWorldPosition(target);
            var offset = position - headPosition;
            var distance = offset.Length();
            var alive = _mobState.IsAlive(target, mob.Comp);
            var speed = _physicsQuery.TryComp(target, out var body) ? body.LinearVelocity.Length() : 0f;

            var gain = 0f;

            // The sense of life works through walls, but only on the living: very close, or running.
            if (alive &&
                (distance <= comp.LifeSenseCloseRange ||
                 distance <= comp.LifeSenseRange && speed >= comp.LifeSenseSpeed))
            {
                gain += comp.LifeSenseRate;
            }

            var inView = distance <= comp.CloseSightRange ||
                         distance > 0.01f && Vector2.Dot(forward, offset) / distance >= coneCos;
            var visible = inView && HasLineOfSight(map, headPosition, position, comp.SightRange);
            if (visible)
                gain += alive && speed >= comp.MovingSpeed ? comp.MovingNoticeRate : comp.StillNoticeRate;

            if (gain <= 0f)
                continue;

            if (!comp.Tracked.TryGetValue(target, out var tracked))
            {
                tracked = new LeviathanTrackedEntity();
                comp.Tracked[target] = tracked;
            }

            tracked.Interest = MathF.Min(comp.MaxInterest, tracked.Interest + gain * elapsed);
            tracked.LastContact = now;
            tracked.LastPosition = position;
            tracked.Visible = visible;
            tracked.Incapacitated = !alive;
        }

        // Pain keeps the offender known wherever they are.
        if (comp.Retaliation is { } offender && _xformQuery.TryComp(offender, out var offenderXform) && offenderXform.MapID == map)
        {
            if (!comp.Tracked.TryGetValue(offender, out var tracked))
            {
                tracked = new LeviathanTrackedEntity();
                comp.Tracked[offender] = tracked;
            }

            tracked.Interest = comp.MaxInterest;
            tracked.LastContact = now;
            tracked.LastPosition = _transform.GetWorldPosition(offenderXform);
        }

        Decay(ent, now, elapsed);
        PlayHeartbeats(comp, map, now);
    }

    /// <summary>
    /// Lowers the interest in everything that was not perceived by the last scan and turns creatures that have
    /// been out of contact for too long into a memory of where they were last.
    /// </summary>
    private void Decay(Entity<LeviathanSensesComponent> ent, TimeSpan now, float elapsed)
    {
        var comp = ent.Comp;
        var map = Transform(ent).MapID;
        _lost.Clear();

        foreach (var (uid, tracked) in comp.Tracked)
        {
            if (tracked.LastContact == now)
                continue;

            tracked.Visible = false;
            tracked.Interest -= comp.InterestDecay * elapsed;

            if (tracked.Interest <= 0f ||
                (now - tracked.LastContact).TotalSeconds >= comp.LoseTrackTime ||
                !_xformQuery.TryComp(uid, out var xform) ||
                xform.MapID != map)
            {
                _lost.Add(uid);
            }
        }

        foreach (var uid in _lost)
        {
            var tracked = comp.Tracked[uid];
            comp.Tracked.Remove(uid);

            if (tracked.Interest >= MinMemoryInterest)
                AddStimulus(comp, tracked.LastPosition, tracked.Interest, LeviathanStimulusKind.LostTrack);
        }

        for (var i = comp.Stimuli.Count - 1; i >= 0; i--)
        {
            var stimulus = comp.Stimuli[i];
            stimulus.Interest -= (stimulus.Kind == LeviathanStimulusKind.Blood ? BloodDecay : StimulusDecay) * elapsed;
            if (stimulus.Interest <= 0f)
                comp.Stimuli.RemoveAt(i);
        }
    }

    /// <summary>
    /// A player the leviathan has noticed hears a heartbeat, faster once they have become a target. So does a
    /// player who stands where it has noticed a noise, or rides a shuttle it has heard. Nobody else hears it:
    /// it is the one warning the prey gets before a strike is announced.
    /// </summary>
    private void PlayHeartbeats(LeviathanSensesComponent comp, MapId map, TimeSpan now)
    {
        _listeners.Clear();

        foreach (var (uid, tracked) in comp.Tracked)
        {
            if (tracked.Interest >= comp.SuspicionThreshold && !tracked.Incapacitated && _actorQuery.HasComp(uid))
                AddListener(uid, tracked.Interest >= comp.TargetThreshold);
        }

        foreach (var stimulus in comp.Stimuli)
        {
            // Blood is a place it comes back to for minutes: no warning to give there.
            if (stimulus.Kind == LeviathanStimulusKind.Blood || stimulus.Interest < comp.SuspicionThreshold)
                continue;

            var hunted = stimulus.Interest >= comp.TargetThreshold;
            var aboard = stimulus.Source is { } source && _gridQuery.TryComp(source, out var grid)
                ? grid.LocalAABB.Size.Length() * 0.5f
                : 0f;

            _players.Clear();
            _lookup.GetEntitiesInRange(
                new MapCoordinates(stimulus.Position, map),
                MathF.Max(aboard, comp.HeartbeatPlaceRadius),
                _players);

            foreach (var player in _players)
            {
                // Everyone aboard a shuttle it has heard; around a place, everyone alive who stands there.
                if (aboard > 0f && Transform(player).GridUid != stimulus.Source)
                    continue;

                if (_mobStateQuery.TryComp(player, out var mobState) && _mobState.IsAlive(player, mobState))
                    AddListener(player, hunted);
            }
        }

        foreach (var (uid, hunted) in _listeners)
        {
            if (!comp.Heartbeats.TryGetValue(uid, out var beat))
            {
                beat = new LeviathanHeartbeat();
                comp.Heartbeats[uid] = beat;
            }

            // The quick heartbeat of a target does not wait for the slow one of a suspect to play out.
            var escalated = hunted && !beat.Hunted;
            if (now < beat.Next && !escalated)
                continue;

            if (escalated)
                beat.Stream = _audio.Stop(beat.Stream);

            var pitch = hunted ? comp.HeartbeatTargetPitch : 1f;
            var parameters = AudioParams.Default.WithPitchScale(pitch).WithVolume(hunted ? 0f : -6f);

            beat.Stream = _audio.PlayGlobal(comp.HeartbeatSound, uid, parameters)?.Entity;
            beat.Hunted = hunted;
            beat.Next = now + TimeSpan.FromSeconds(comp.HeartbeatLength / pitch);
        }

        // Whoever is no longer noticed hears the heartbeat out and is then forgotten.
        _lost.Clear();
        foreach (var (uid, beat) in comp.Heartbeats)
        {
            if (!_listeners.ContainsKey(uid) && now >= beat.Next)
                _lost.Add(uid);
        }

        foreach (var uid in _lost)
            comp.Heartbeats.Remove(uid);
    }

    private void AddListener(EntityUid player, bool hunted)
    {
        _listeners[player] = hunted || _listeners.GetValueOrDefault(player);
    }

    private void ListenForShuttles()
    {
        // Nobody to hear them in nearly every round.
        if (Count<LeviathanSensesComponent>() == 0)
            return;

        var query = EntityQueryEnumerator<ShuttleComponent, MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var shuttle, out var grid, out var xform))
        {
            // It hears engines, not movement: a wreck adrift is silent, and so is a shuttle that coasts.
            if (shuttle.ThrustDirections == DirectionFlag.None || xform.MapID == MapId.Nullspace)
                continue;

            var center = Vector2.Transform(grid.LocalAABB.Center, _transform.GetWorldMatrix(xform));
            ReportNoise(new MapCoordinates(center, xform.MapID), ShuttleRange, ShuttleInterestPerSecond, uid);
        }
    }

    private void AddStimulus(
        LeviathanSensesComponent comp,
        Vector2 position,
        float interest,
        LeviathanStimulusKind kind,
        EntityUid? source = null)
    {
        var now = _timing.CurTime;
        var mergeSquared = comp.StimulusMergeRadius * comp.StimulusMergeRadius;

        foreach (var existing in comp.Stimuli)
        {
            // Blood and noise fade at different rates, so they are kept apart even at the same place.
            if (existing.Kind != kind || existing.Source != source)
                continue;

            // A noise with a known source follows it; any other belongs to its place.
            if (source == null && (existing.Position - position).LengthSquared() > mergeSquared)
                continue;

            // Blood does not pile up: more of it in one place is still only a place to come back to.
            existing.Interest = kind == LeviathanStimulusKind.Blood
                ? MathF.Max(existing.Interest, interest)
                : MathF.Min(comp.MaxInterest, existing.Interest + interest);
            existing.Position = position;
            existing.LastUpdated = now;
            existing.IgnoredUntil = TimeSpan.Zero;
            return;
        }

        comp.Stimuli.Add(new LeviathanStimulus
        {
            Position = position,
            Interest = MathF.Min(comp.MaxInterest, interest),
            Kind = kind,
            LastUpdated = now,
            Source = source,
        });
    }

    /// <summary>
    /// Notes that someone has hurt the leviathan. The offender is whoever held the weapon, not the weapon.
    /// </summary>
    private void RecordPain(EntityUid head, EntityUid? origin, float amount)
    {
        if (origin == null ||
            !TryComp<LeviathanSensesComponent>(head, out var comp) ||
            !TryResolveOffender(head, origin.Value, out var offender))
        {
            return;
        }

        if (!comp.Pain.TryGetValue(offender, out var records))
        {
            records = new List<LeviathanPainRecord>();
            comp.Pain[offender] = records;
        }

        records.Add(new LeviathanPainRecord(_timing.CurTime, amount));
        UpdateRetaliation(comp, _timing.CurTime);
    }

    /// <summary>
    /// Picks whoever dealt the most damage within the retaliation window as the one to strike back at.
    /// </summary>
    private void UpdateRetaliation(LeviathanSensesComponent comp, TimeSpan now)
    {
        if (comp.Pain.Count == 0)
        {
            if (comp.Retaliation != null && now >= comp.RetaliationUntil)
                comp.Retaliation = null;

            return;
        }

        var cutoff = now - TimeSpan.FromSeconds(comp.RetaliationWindow);
        EntityUid? worst = null;
        var worstAmount = 0f;
        var worstLatest = TimeSpan.Zero;
        _forgiven.Clear();

        foreach (var (offender, records) in comp.Pain)
        {
            records.RemoveAll(record => record.Time < cutoff);
            if (records.Count == 0 || TerminatingOrDeleted(offender))
            {
                _forgiven.Add(offender);
                continue;
            }

            var amount = 0f;
            var latest = TimeSpan.Zero;
            foreach (var record in records)
            {
                amount += record.Amount;
                if (record.Time > latest)
                    latest = record.Time;
            }

            if (amount <= worstAmount)
                continue;

            worst = offender;
            worstAmount = amount;
            worstLatest = latest;
        }

        foreach (var offender in _forgiven)
            comp.Pain.Remove(offender);

        if (worst != null)
        {
            // Counted from the last hit, not from the last time it was looked at.
            comp.Retaliation = worst;
            comp.RetaliationUntil = worstLatest + TimeSpan.FromSeconds(comp.RetaliationTime);
        }
        else if (now >= comp.RetaliationUntil)
        {
            comp.Retaliation = null;
        }
    }

    /// <summary>
    /// Damage from a gun reports the gun or the projectile; walk up to whatever is holding it.
    /// </summary>
    private bool TryResolveOffender(EntityUid head, EntityUid origin, out EntityUid offender)
    {
        offender = origin;

        for (var i = 0; i < 8 && _itemQuery.HasComp(offender); i++)
        {
            if (!_xformQuery.TryComp(offender, out var xform) || !xform.ParentUid.IsValid())
                return false;

            offender = xform.ParentUid;
        }

        return !TerminatingOrDeleted(offender) &&
               offender != head &&
               !_itemQuery.HasComp(offender) &&
               !_leviathanQuery.HasComp(offender) &&
               !_segmentQuery.HasComp(offender) &&
               !_ghostQuery.HasComp(offender) &&
               !_gridQuery.HasComp(offender) &&
               !HasComp<MapComponent>(offender);
    }

    /// <summary>
    /// Sight is blocked by what blocks it for the crew: walls, closed doors, tinted glass. Clear windows,
    /// grilles, holes in the hull, furniture and other creatures do not hide anyone.
    /// </summary>
    private bool HasLineOfSight(MapId map, Vector2 head, Vector2 target, float range)
    {
        return _examine.InRangeUnOccluded(new MapCoordinates(head, map), new MapCoordinates(target, map), range, null);
    }
}
