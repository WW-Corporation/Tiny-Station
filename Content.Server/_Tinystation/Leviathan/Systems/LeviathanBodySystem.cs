using System.Numerics;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server.Singularity.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.Map;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// Keeps the leviathan body on the trail of its head and passes the damage taken by segments on to the head.
/// </summary>
/// <remarks>
/// Segments are placed, not simulated: every tick each one is put on the recorded path of the head at its own
/// distance. There is no chain to stretch and nothing to get stuck, and the body repeats every turn of the head.
/// </remarks>
public sealed partial class LeviathanBodySystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private LeviathanLocomotionSystem _locomotion = default!;

    [Dependency] private EntityQuery<LeviathanLocomotionComponent> _locomotionQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;

    /// <summary>
    /// Extra path kept behind the last segment so the tail never runs out of trail, tiles.
    /// </summary>
    private const float TrailMargin = 3f;

    private float[] _distances = [];
    private Vector2[] _positions = [];
    private Vector2[] _forward = [];

    private readonly Dictionary<EntityUid, PendingDamage> _pendingDamage = new();
    private readonly List<(EntityUid Head, PendingDamage Damage)> _flushing = new();

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(LeviathanLocomotionSystem));

        SubscribeLocalEvent<LeviathanBodyComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<LeviathanSegmentComponent, DamageDealtEvent>(OnSegmentDamaged);
        SubscribeLocalEvent<LeviathanComponent, EventHorizonAttemptConsumeEntityEvent>(OnHeadConsumeAttempt);
        SubscribeLocalEvent<LeviathanSegmentComponent, EventHorizonAttemptConsumeEntityEvent>(OnSegmentConsumeAttempt);
    }

    // A singularity neither ends the leviathan at a touch nor feeds on a body whose segments grow back.
    private void OnHeadConsumeAttempt(Entity<LeviathanComponent> ent, ref EventHorizonAttemptConsumeEntityEvent args)
    {
        args.Cancelled = true;
    }

    private void OnSegmentConsumeAttempt(Entity<LeviathanSegmentComponent> ent, ref EventHorizonAttemptConsumeEntityEvent args)
    {
        args.Cancelled = true;
    }

    private void OnShutdown(Entity<LeviathanBodyComponent> ent, ref ComponentShutdown args)
    {
        foreach (var segment in ent.Comp.Segments)
        {
            if (!TerminatingOrDeleted(segment))
                QueueDel(segment);
        }

        ent.Comp.Segments.Clear();
        _pendingDamage.Remove(ent);
    }

    /// <summary>
    /// Segment damage is not applied to the head right away: it is collected until the end of the tick,
    /// see <see cref="FlushSegmentDamage"/>.
    /// </summary>
    private void OnSegmentDamaged(Entity<LeviathanSegmentComponent> ent, ref DamageDealtEvent args)
    {
        var head = ent.Comp.Head;
        if (!args.Damage.AnyPositive() || TerminatingOrDeleted(head))
            return;

        var damage = DamageSpecifier.GetPositive(args.Damage);

        if (!_pendingDamage.TryGetValue(head, out var pending))
        {
            pending = new PendingDamage();
            _pendingDamage[head] = pending;
        }

        pending.PerSegment[ent.Owner] = pending.PerSegment.TryGetValue(ent.Owner, out var sum)
            ? sum + damage
            : damage;

        var total = damage.GetTotal();
        if (pending.Origin == null || total > pending.OriginDamage)
        {
            pending.Origin = args.Origin;
            pending.OriginDamage = total;
        }

        var ev = new LeviathanSegmentHurtEvent(ent.Owner, ent.Comp.Index, args.Origin);
        RaiseLocalEvent(head, ref ev);
    }

    /// <summary>
    /// Swings the rear part of the body out to one side and back. Purely a change of where the segments are
    /// placed; whoever starts the whip decides what it hits.
    /// </summary>
    /// <param name="amplitude">How far the tail tip swings out, tiles. Positive is to the left of the direction of travel.</param>
    public void StartWhip(Entity<LeviathanBodyComponent?> ent, float duration, float amplitude)
    {
        if (!Resolve(ent, ref ent.Comp) || duration <= 0f)
            return;

        ent.Comp.WhipDuration = duration;
        ent.Comp.WhipRemaining = duration;
        ent.Comp.WhipAmplitude = amplitude;
    }

    /// <summary>
    /// Index of the first segment that takes part in a tail whip.
    /// </summary>
    public int GetWhipStart(LeviathanBodyComponent comp)
    {
        return Math.Clamp((int) (comp.SegmentCount * (1f - comp.WhipBodyShare)), 0, Math.Max(comp.SegmentCount - 1, 0));
    }

    /// <summary>
    /// Lays the body out anew in a straight line behind the head. Call after moving the head by anything other
    /// than <see cref="LeviathanLocomotionSystem"/>.
    /// </summary>
    public void ResetTrail(Entity<LeviathanBodyComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        var xform = Transform(ent);
        if (xform.MapID == MapId.Nullspace)
            return;

        ResetTrail((ent, ent.Comp), xform, _transform.GetWorldPosition(xform));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pendingDamage.Count > 0)
            FlushSegmentDamage();

        var query = EntityQueryEnumerator<LeviathanBodyComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            UpdateBody((uid, comp), xform, frameTime);
        }
    }

    private void UpdateBody(Entity<LeviathanBodyComponent> ent, TransformComponent xform, float frameTime)
    {
        var comp = ent.Comp;
        var headPosition = _transform.GetWorldPosition(xform);
        var moved = (headPosition - comp.LastHeadPosition).Length();

        if (comp.LastMap != xform.MapID || moved > comp.TeleportDistance)
            ResetTrail(ent, xform, headPosition);

        comp.Trail.Push(headPosition, comp.TrailStep);
        comp.Trail.Trim(comp.Length + TrailMargin);
        comp.LastHeadPosition = headPosition;

        var count = comp.SegmentCount;
        EnsureBuffers(count);
        for (var i = 0; i < count; i++)
            _distances[i] = comp.HeadSpacing + comp.Spacing * i;

        comp.Trail.Sample(headPosition, _distances.AsSpan(0, count), _positions.AsSpan(0, count), _forward.AsSpan(0, count));

        // The sway fades with speed: a cruising body undulates, a lunging one is a straight arrow.
        var speed = _locomotionQuery.TryComp(ent, out var locomotion)
            ? locomotion.Speed
            : moved / MathF.Max(frameTime, 0.001f);
        var fade = comp.WaveFadeSpeed > comp.WaveFullSpeed
            ? Math.Clamp((speed - comp.WaveFullSpeed) / (comp.WaveFadeSpeed - comp.WaveFullSpeed), 0f, 1f)
            : 0f;
        var waveScale = 1f + (comp.WaveMinScale - 1f) * fade;
        comp.WaveTime = (comp.WaveTime + frameTime * comp.WaveFrequency) % MathF.Tau;

        // A tail whip: the rear of the body swings out and back once, the further towards the tip the wider.
        var whipStart = GetWhipStart(comp);
        var whipSwing = 0f;
        if (comp.WhipRemaining > 0f)
        {
            comp.WhipRemaining = MathF.Max(0f, comp.WhipRemaining - frameTime);
            var progress = 1f - comp.WhipRemaining / comp.WhipDuration;
            whipSwing = comp.WhipAmplitude * MathF.Sin(MathF.PI * progress);
        }

        for (var i = 0; i < count; i++)
        {
            var forward = _forward[i];
            var side = new Vector2(-forward.Y, forward.X);
            var amplitude = comp.WaveAmplitude * (i + 1) / count * waveScale;
            var position = _positions[i] + side * (amplitude * MathF.Sin(comp.WaveTime - i * comp.WavePhaseStep));

            if (whipSwing != 0f && i >= whipStart)
            {
                var along = (i - whipStart + 1f) / (count - whipStart);
                position += side * (whipSwing * along * along);
            }

            PlaceSegment(ent, xform.MapID, i, position, forward.ToWorldAngle());
        }

        for (var i = comp.Segments.Count - 1; i >= count; i--)
        {
            if (!TerminatingOrDeleted(comp.Segments[i]))
                QueueDel(comp.Segments[i]);

            comp.Segments.RemoveAt(i);
        }
    }

    private void PlaceSegment(Entity<LeviathanBodyComponent> ent, MapId map, int index, Vector2 position, Angle rotation)
    {
        var segments = ent.Comp.Segments;

        if (index < segments.Count &&
            _xformQuery.TryComp(segments[index], out var segmentXform) &&
            segmentXform.MapID == map &&
            !TerminatingOrDeleted(segments[index]))
        {
            _transform.SetWorldPositionRotation(segments[index], position, rotation, segmentXform);
            _locomotion.StopBody(segments[index]);
            return;
        }

        if (index < segments.Count && !TerminatingOrDeleted(segments[index]))
            QueueDel(segments[index]);

        var segment = Spawn(ent.Comp.SegmentPrototype, new MapCoordinates(position, map), rotation: rotation);
        var segmentComp = EnsureComp<LeviathanSegmentComponent>(segment);
        segmentComp.Head = ent;
        segmentComp.Index = index;

        if (index < segments.Count)
            segments[index] = segment;
        else
            segments.Add(segment);
    }

    private void ResetTrail(Entity<LeviathanBodyComponent> ent, TransformComponent xform, Vector2 headPosition)
    {
        var comp = ent.Comp;
        var forward = _locomotionQuery.TryComp(ent, out var locomotion) && locomotion.Seeded
            ? LeviathanSteering.Direction(locomotion.Heading)
            : _transform.GetWorldRotation(xform).ToWorldVec();

        comp.Trail.Reset(headPosition, -forward, comp.Length + TrailMargin, comp.TrailStep);
        comp.LastHeadPosition = headPosition;
        comp.LastMap = xform.MapID;
    }

    /// <summary>
    /// Passes the damage collected from segments during the last tick on to the head. Hits on one segment add
    /// up; across segments only the highest value of each damage type counts. This way an explosion that covers
    /// half of the body is taken once instead of once per segment.
    /// </summary>
    private void FlushSegmentDamage()
    {
        _flushing.Clear();
        foreach (var (head, pending) in _pendingDamage)
            _flushing.Add((head, pending));

        _pendingDamage.Clear();

        foreach (var (head, pending) in _flushing)
        {
            var merged = new DamageSpecifier();
            foreach (var (segment, damage) in pending.PerSegment)
            {
                foreach (var (type, value) in damage.DamageDict)
                {
                    if (!merged.DamageDict.TryGetValue(type, out var current) || value > current)
                        merged.DamageDict[type] = value;
                }

                // Segments only relay damage, they keep none of it.
                if (!TerminatingOrDeleted(segment))
                    _damageable.ClearAllDamage(segment);
            }

            if (TerminatingOrDeleted(head))
                continue;

            // The segment armor has already been applied to these numbers.
            _damageable.TryChangeDamage(
                head,
                merged,
                ignoreResistances: true,
                interruptsDoAfters: false,
                origin: pending.Origin,
                ignoreGlobalModifiers: true);
        }

        _flushing.Clear();
    }

    private void EnsureBuffers(int count)
    {
        if (_distances.Length >= count)
            return;

        _distances = new float[count];
        _positions = new Vector2[count];
        _forward = new Vector2[count];
    }

    private sealed class PendingDamage
    {
        public readonly Dictionary<EntityUid, DamageSpecifier> PerSegment = new();
        public EntityUid? Origin;
        public FixedPoint2 OriginDamage;
    }
}

/// <summary>
/// Raised on a leviathan head when one of its body segments has taken damage.
/// </summary>
/// <param name="Segment">The segment that was hit.</param>
/// <param name="Index">Its place in the body, 0 is right behind the head.</param>
/// <param name="Origin">Whoever dealt the damage, if known.</param>
[ByRefEvent]
public readonly record struct LeviathanSegmentHurtEvent(EntityUid Segment, int Index, EntityUid? Origin);
