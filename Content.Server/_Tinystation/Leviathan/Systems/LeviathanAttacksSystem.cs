using System.Numerics;
using Content.Server._Goobstation.SpaceWhale;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Shared._Tinystation.Leviathan;
using Content.Shared.Camera;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Item;
using Content.Shared.Jittering;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// The ways a leviathan hurts creatures. None of them is chosen here: each one simply happens whenever its
/// condition is met, so the behaviour scripts only have to fly the head to the right place.
/// </summary>
public sealed partial class LeviathanAttacksSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private MovementModStatusSystem _movementMod = default!;
    [Dependency] private SharedJitteringSystem _jittering = default!;
    [Dependency] private SharedCameraRecoilSystem _cameraRecoil = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private LeviathanLocomotionSystem _locomotion = default!;
    [Dependency] private LeviathanBodySystem _body = default!;
    [Dependency] private LeviathanSensesSystem _senses = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    [Dependency] private EntityQuery<MindContainerComponent> _mindContainerQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<LeviathanComponent> _leviathanQuery = default!;
    [Dependency] private EntityQuery<LeviathanSegmentComponent> _segmentQuery = default!;
    [Dependency] private EntityQuery<LeviathanLocomotionComponent> _locomotionQuery = default!;
    [Dependency] private EntityQuery<LeviathanBodyComponent> _bodyQuery = default!;

    /// <summary>
    /// How much attention a place where blood was spilled is worth to the leviathan: enough to come back and
    /// look for about five minutes, never enough for a strike on its own.
    /// </summary>
    private const float BloodInterest = 60f;

    private const float LungeThrowSpeed = 14f;
    private const float ContactThrowSpeed = 8f;
    private const float WhipThrowSpeed = 16f;
    private const float RoarCheckInterval = 0.5f;

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();
    private readonly HashSet<EntityUid> _atTail = new();
    private readonly List<EntityUid> _expired = new();
    private readonly List<EntityUid> _digested = new();
    private readonly List<EntityUid> _carriedMinds = new();

    public override void Initialize()
    {
        base.Initialize();

        // Attacks are resolved against where the body has just been placed.
        UpdatesAfter.Add(typeof(LeviathanBodySystem));

        SubscribeLocalEvent<LeviathanAttacksComponent, DamageDealtEvent>(OnDamaged);
        SubscribeLocalEvent<LeviathanAttacksComponent, LeviathanSegmentHurtEvent>(OnSegmentHurt);
        SubscribeLocalEvent<LeviathanAttacksComponent, EntityTerminatingEvent>(OnTerminating);
    }

    private void OnDamaged(Entity<LeviathanAttacksComponent> ent, ref DamageDealtEvent args)
    {
        if (args.Damage.AnyPositive())
            ent.Comp.RecentDamage.Add((_timing.CurTime, args.Damage.GetTotal().Float()));
    }

    private void OnSegmentHurt(Entity<LeviathanAttacksComponent> ent, ref LeviathanSegmentHurtEvent args)
    {
        if (!_bodyQuery.TryComp(ent, out var body) || args.Index < _body.GetWhipStart(body))
            return;

        // Swing towards whoever struck the tail, if that is known.
        var side = 1f;
        if (args.Origin is { } origin && !TerminatingOrDeleted(origin) && !TerminatingOrDeleted(args.Segment))
        {
            var segmentXform = Transform(args.Segment);
            var toOrigin = _transform.GetWorldPosition(origin) - _transform.GetWorldPosition(segmentXform);
            side = SideOf(_transform.GetWorldRotation(segmentXform).ToWorldVec(), toOrigin);
        }

        TryAnnounceWhip((ent, ent.Comp, body), side);
    }

    private void OnTerminating(Entity<LeviathanAttacksComponent> ent, ref EntityTerminatingEvent args)
    {
        Regurgitate((ent, ent.Comp));
    }

    /// <summary>
    /// Roars: every living creature within reach of the head is stunned, slowed and shaken.
    /// </summary>
    /// <param name="force">True ignores the cooldown.</param>
    public bool TryRoar(Entity<LeviathanAttacksComponent?> ent, bool force = false)
    {
        if (!Resolve(ent, ref ent.Comp))
            return false;

        var comp = ent.Comp;
        var now = _timing.CurTime;
        if (!force && now < comp.NextRoar)
            return false;

        comp.NextRoar = now + TimeSpan.FromSeconds(comp.RoarCooldown);
        comp.RecentDamage.Clear();

        var xform = Transform(ent);
        _audio.PlayPvs(comp.RoarSound, ent, AudioParams.Default.WithMaxDistance(comp.RoarRadius * 4f).WithVolume(4f));

        _mobs.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(xform), comp.RoarRadius, _mobs, LookupFlags.Uncontained);
        foreach (var mob in _mobs)
        {
            if (!IsPrey(ent, mob) || !_mobState.IsAlive(mob, mob.Comp))
                continue;

            _stun.TryUpdateStunDuration(mob, TimeSpan.FromSeconds(comp.RoarStun));
            _movementMod.TryUpdateMovementSpeedModDuration(
                mob,
                MovementModStatusSystem.TaserSlowdown,
                TimeSpan.FromSeconds(comp.RoarSlow),
                comp.RoarSlowMultiplier);
            _jittering.DoJitter(mob, TimeSpan.FromSeconds(comp.RoarStun + 1f), true, 20f, 6f);
            _cameraRecoil.KickCamera(mob, _random.NextAngle().ToVec() * 0.5f);
        }

        return true;
    }

    /// <summary>
    /// Throws up everything in the stomach at the head's position.
    /// </summary>
    /// <returns>How many bodies came out.</returns>
    public int Regurgitate(Entity<LeviathanAttacksComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false) ||
            !_container.TryGetContainer(ent, ent.Comp.StomachContainer, out var stomach))
        {
            return 0;
        }

        ent.Comp.SwallowBlockedUntil = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.RegurgitateRest);
        return _container.EmptyContainer(stomach).Count;
    }

    /// <summary>
    /// Digests everything in the stomach at once, the way the stomach does on its own a few minutes after a
    /// meal: the bodies are gone and the leviathan heals for each.
    /// </summary>
    /// <returns>How many bodies were digested.</returns>
    public int Digest(Entity<LeviathanAttacksComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false) ||
            !_container.TryGetContainer(ent, ent.Comp.StomachContainer, out var stomach))
        {
            return 0;
        }

        _digested.Clear();
        _digested.AddRange(stomach.ContainedEntities);
        foreach (var body in _digested)
            QueueDel(body);

        if (_digested.Count > 0)
        {
            var heal = FixedPoint2.New(-_cfg.GetCVar(CCVars.WhaleConsumeHeal) * _digested.Count);
            _damageable.HealDistributed(ent.Owner, heal, origin: ent.Owner);
        }

        return _digested.Count;
    }

    /// <summary>
    /// How many bodies are in the stomach right now.
    /// </summary>
    public int GetStomachCount(Entity<LeviathanAttacksComponent?> ent)
    {
        return Resolve(ent, ref ent.Comp, false) &&
               _container.TryGetContainer(ent, ent.Comp.StomachContainer, out var stomach)
            ? stomach.ContainedEntities.Count
            : 0;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<LeviathanAttacksComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            UpdateHead((uid, comp), xform, now, frameTime);
            UpdateBody((uid, comp), now, frameTime);
        }
    }

    /// <summary>
    /// Bite, lunge, swallowing and the roar: everything that happens around the head.
    /// </summary>
    private void UpdateHead(Entity<LeviathanAttacksComponent> ent, TransformComponent xform, TimeSpan now, float frameTime)
    {
        var comp = ent.Comp;
        var headPosition = _transform.GetWorldPosition(xform);
        var forward = _locomotion.GetForward(ent.Owner);
        var lunging = _locomotionQuery.TryComp(ent, out var locomotion) && locomotion.Lunging;

        if (lunging && !comp.WasLunging)
            comp.AlreadyHit.Clear();

        comp.WasLunging = lunging;

        comp.SwallowAccumulator += frameTime;
        var swallow = comp.SwallowAccumulator >= comp.SwallowInterval;
        if (swallow)
            comp.SwallowAccumulator = 0f;

        swallow &= now >= comp.SwallowBlockedUntil;

        comp.RoarCheckAccumulator += frameTime;
        var checkRoar = comp.RoarCheckAccumulator >= RoarCheckInterval && now >= comp.NextRoar;
        if (comp.RoarCheckAccumulator >= RoarCheckInterval)
            comp.RoarCheckAccumulator = 0f;

        var reach = MathF.Max(comp.BiteRange, MathF.Max(comp.LungeHitRadius, comp.SwallowRange));
        if (checkRoar)
            reach = MathF.Max(reach, comp.RoarCrowdRadius);

        _mobs.Clear();
        _lookup.GetEntitiesInRange(new MapCoordinates(headPosition, xform.MapID), reach, _mobs, LookupFlags.Uncontained);

        var biteCos = MathF.Cos(comp.BiteArc * 0.5f * MathF.PI / 180f);
        var swallowCos = MathF.Cos(comp.SwallowArc * 0.5f * MathF.PI / 180f);
        EntityUid? biteTarget = null;
        var biteDistance = float.MaxValue;
        var crowd = 0;

        foreach (var mob in _mobs)
        {
            if (!IsPrey(ent, mob))
                continue;

            var position = _transform.GetWorldPosition(mob);
            var offset = position - headPosition;
            var distance = offset.Length();
            var facing = distance < 1f ? 1f : Vector2.Dot(forward, offset) / distance;

            if (!_mobState.IsAlive(mob, mob.Comp))
            {
                if (swallow && distance <= comp.SwallowRange && facing >= swallowCos)
                    Swallow(ent, mob);

                continue;
            }

            if (distance <= comp.RoarCrowdRadius)
                crowd++;

            if (lunging && distance <= comp.LungeHitRadius && comp.AlreadyHit.Add(mob))
                LungeHit(ent, mob, position, forward, offset);

            // A lunge rams; the jaws close on what is in front of them before and after it.
            if (!lunging && distance <= comp.BiteRange && facing >= biteCos && distance < biteDistance)
            {
                biteTarget = mob;
                biteDistance = distance;
            }
        }

        if (biteTarget is { } victim && now >= comp.NextBite)
        {
            comp.NextBite = now + TimeSpan.FromSeconds(comp.BiteCooldown);
            _audio.PlayPvs(comp.BiteSound, ent);
            _damageable.TryChangeDamage(victim, comp.BiteDamage, origin: ent.Owner);
            _senses.ReportBlood(ent.Owner, headPosition + forward * biteDistance, BloodInterest);
        }

        if (!checkRoar)
            return;

        var cutoff = now - TimeSpan.FromSeconds(comp.RoarDamageWindow);
        comp.RecentDamage.RemoveAll(record => record.Time < cutoff);
        var hurt = 0f;
        foreach (var record in comp.RecentDamage)
            hurt += record.Amount;

        if (crowd >= comp.RoarCrowdCount || hurt >= comp.RoarDamageTrigger)
            TryRoar((ent, comp));
    }

    /// <summary>
    /// The moving body and the tail whip: everything that happens along the segments.
    /// </summary>
    private void UpdateBody(Entity<LeviathanAttacksComponent> ent, TimeSpan now, float frameTime)
    {
        var comp = ent.Comp;
        if (!_bodyQuery.TryComp(ent, out var body))
            return;

        var segments = body.Segments;
        var whipStart = _body.GetWhipStart(body);

        if (comp.WhipSwingAt is { } swingAt && now >= swingAt)
        {
            comp.WhipSwingAt = null;
            comp.WhipHitsUntil = now + TimeSpan.FromSeconds(comp.WhipDuration);
            comp.WhipAlreadyHit.Clear();
            _body.StartWhip((ent, body), comp.WhipDuration, comp.WhipAmplitude * comp.WhipSide);
            SetWhipWarning(segments, whipStart, false);
        }

        var whipping = now < comp.WhipHitsUntil;
        if (whipping)
        {
            for (var i = whipStart; i < segments.Count; i++)
                WhipHits(ent, segments[i]);
        }

        comp.ContactAccumulator += frameTime;
        if (comp.ContactAccumulator < comp.ContactInterval)
            return;

        comp.ContactAccumulator = 0f;

        var moving = _locomotionQuery.TryComp(ent, out var locomotion) && locomotion.Speed >= comp.ContactMinSpeed;
        var tailSide = 0f;
        _atTail.Clear();

        // Every other segment is enough: neighbours overlap.
        for (var i = 0; i < segments.Count; i += 2)
        {
            var segment = segments[i];
            if (TerminatingOrDeleted(segment))
                continue;

            var segmentXform = Transform(segment);
            var segmentPosition = _transform.GetWorldPosition(segmentXform);
            var rear = i >= whipStart;

            _mobs.Clear();
            _lookup.GetEntitiesInRange(
                new MapCoordinates(segmentPosition, segmentXform.MapID),
                rear ? MathF.Max(comp.ContactRadius, comp.WhipTriggerRadius) : comp.ContactRadius,
                _mobs,
                LookupFlags.Uncontained);

            foreach (var mob in _mobs)
            {
                if (!IsPrey(ent, mob) || !_mobState.IsAlive(mob, mob.Comp))
                    continue;

                var offset = _transform.GetWorldPosition(mob) - segmentPosition;

                // Neighbouring segments reach the same creature; it counts once.
                if (rear && offset.LengthSquared() <= comp.WhipTriggerRadius * comp.WhipTriggerRadius && _atTail.Add(mob))
                    tailSide += SideOf(_transform.GetWorldRotation(segmentXform).ToWorldVec(), offset);

                if (!moving || whipping || offset.LengthSquared() > comp.ContactRadius * comp.ContactRadius)
                    continue;

                if (comp.ContactReady.TryGetValue(mob, out var ready) && now < ready)
                    continue;

                comp.ContactReady[mob] = now + TimeSpan.FromSeconds(comp.ContactCooldown);
                _damageable.TryChangeDamage(mob.Owner, comp.ContactDamage, origin: ent.Owner);
                Throw(ent, mob, offset, comp.ContactThrowDistance, ContactThrowSpeed);
            }
        }

        if (_atTail.Count >= comp.WhipTriggerCount)
            TryAnnounceWhip((ent, comp, body), tailSide >= 0f ? 1f : -1f);

        _expired.Clear();
        foreach (var (uid, ready) in comp.ContactReady)
        {
            if (now >= ready)
                _expired.Add(uid);
        }

        foreach (var uid in _expired)
            comp.ContactReady.Remove(uid);
    }

    /// <summary>
    /// Starts the warning before a tail whip. The swing itself follows after <see cref="LeviathanAttacksComponent.WhipWarning"/>.
    /// </summary>
    private void TryAnnounceWhip(Entity<LeviathanAttacksComponent, LeviathanBodyComponent> ent, float side)
    {
        var comp = ent.Comp1;
        var now = _timing.CurTime;
        if (now < comp.NextWhip || comp.WhipSwingAt != null || now < comp.WhipHitsUntil)
            return;

        var segments = ent.Comp2.Segments;
        var whipStart = _body.GetWhipStart(ent.Comp2);
        if (segments.Count <= whipStart)
            return;

        comp.WhipSide = side >= 0f ? 1f : -1f;
        comp.WhipSwingAt = now + TimeSpan.FromSeconds(comp.WhipWarning);
        comp.NextWhip = now + TimeSpan.FromSeconds(comp.WhipWarning + comp.WhipCooldown);

        SetWhipWarning(segments, whipStart, true);

        var middle = segments[(whipStart + segments.Count) / 2];
        if (!TerminatingOrDeleted(middle))
            _audio.PlayPvs(comp.WhipWarningSound, middle, AudioParams.Default.WithMaxDistance(25f).WithVolume(3f));
    }

    private void SetWhipWarning(List<EntityUid> segments, int whipStart, bool warning)
    {
        for (var i = whipStart; i < segments.Count; i++)
        {
            if (!TerminatingOrDeleted(segments[i]))
                _appearance.SetData(segments[i], LeviathanVisuals.Warning, warning);
        }
    }

    private void WhipHits(Entity<LeviathanAttacksComponent> ent, EntityUid segment)
    {
        if (TerminatingOrDeleted(segment))
            return;

        var comp = ent.Comp;
        var segmentXform = Transform(segment);
        var segmentPosition = _transform.GetWorldPosition(segmentXform);
        var forward = _transform.GetWorldRotation(segmentXform).ToWorldVec();
        var swing = new Vector2(-forward.Y, forward.X) * comp.WhipSide;

        _mobs.Clear();
        _lookup.GetEntitiesInRange(new MapCoordinates(segmentPosition, segmentXform.MapID), comp.WhipHitRadius, _mobs, LookupFlags.Uncontained);

        foreach (var mob in _mobs)
        {
            if (!IsPrey(ent, mob) || !_mobState.IsAlive(mob, mob.Comp) || !comp.WhipAlreadyHit.Add(mob))
                continue;

            _damageable.TryChangeDamage(mob.Owner, comp.WhipDamage, origin: ent.Owner);
            _stun.TryUpdateParalyzeDuration(mob, TimeSpan.FromSeconds(comp.WhipParalyze));
            Throw(ent, mob, swing, comp.WhipThrowDistance, WhipThrowSpeed);
        }
    }

    private void LungeHit(Entity<LeviathanAttacksComponent> ent, EntityUid victim, Vector2 position, Vector2 forward, Vector2 offset)
    {
        var comp = ent.Comp;
        _damageable.TryChangeDamage(victim, comp.LungeDamage, origin: ent.Owner);
        _stun.TryKnockdown(victim, TimeSpan.FromSeconds(comp.LungeKnockdown));
        _senses.ReportBlood(ent.Owner, position, BloodInterest);

        // Thrown ahead and off to the side the creature already was on, out of the way of the body that follows.
        var aside = new Vector2(-forward.Y, forward.X) * SideOf(forward, offset);
        Throw(ent, victim, forward * 0.6f + aside * 0.8f, comp.LungeThrowDistance, LungeThrowSpeed);
    }

    /// <summary>
    /// Takes a fallen creature into the stomach. It stays there until it is digested, thrown up or cut out.
    /// </summary>
    private void Swallow(Entity<LeviathanAttacksComponent> ent, EntityUid victim)
    {
        var stomach = _container.EnsureContainer<Container>(ent, ent.Comp.StomachContainer);

        LeaveMindsBehind(victim);

        // The stomach systems of the old whale do the digesting; they only need this tag.
        var eaten = EnsureComp<WhaleEatenCorpseComponent>(victim);
        eaten.EatenAt = _timing.CurTime;
        eaten.EatenBy = ent;
        eaten.PreserveInStomach = false;

        if (!_container.Insert(victim, stomach))
        {
            RemComp<WhaleEatenCorpseComponent>(victim);
            return;
        }

        _senses.Forget(ent.Owner, victim);

        var ev = new LeviathanSwallowedEvent(victim);
        RaiseLocalEvent(ent, ref ev);
    }

    /// <summary>
    /// Things with a player's mind in them that the fallen creature carries, such as a brain in a jar or a
    /// personal AI, are dropped where it lay instead of being digested with it.
    /// </summary>
    private void LeaveMindsBehind(EntityUid victim)
    {
        _carriedMinds.Clear();
        CollectCarriedMinds(victim, _carriedMinds);

        foreach (var carried in _carriedMinds)
            _transform.DropNextTo(carried, victim);
    }

    private void CollectCarriedMinds(EntityUid holder, List<EntityUid> found)
    {
        var children = Transform(holder).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            // Whatever a thing with a mind carries itself stays with it.
            if (_mindContainerQuery.TryComp(child, out var mind) && mind.HasMind)
                found.Add(child);
            else
                CollectCarriedMinds(child, found);
        }
    }

    private void Throw(EntityUid head, EntityUid victim, Vector2 direction, float distance, float speed)
    {
        if (direction.LengthSquared() < 1e-6f)
            direction = _random.NextAngle().ToVec();

        _throwing.TryThrow(
            victim,
            Vector2.Normalize(direction) * distance,
            speed,
            head,
            pushbackRatio: 0f,
            recoil: false,
            playSound: false);
    }

    /// <summary>
    /// A creature the leviathan can hurt: not a part of a leviathan and not a creature that is also an item.
    /// </summary>
    private bool IsPrey(EntityUid head, EntityUid uid)
    {
        return uid != head &&
               !_leviathanQuery.HasComp(uid) &&
               !_segmentQuery.HasComp(uid) &&
               !_itemQuery.HasComp(uid);
    }

    /// <summary>
    /// 1 if <paramref name="offset"/> points to the left of <paramref name="forward"/>, -1 if to the right.
    /// </summary>
    private static float SideOf(Vector2 forward, Vector2 offset)
    {
        return forward.X * offset.Y - forward.Y * offset.X >= 0f ? 1f : -1f;
    }
}

/// <summary>
/// Raised on a leviathan head when it has swallowed a creature.
/// </summary>
[ByRefEvent]
public readonly record struct LeviathanSwallowedEvent(EntityUid Victim);
