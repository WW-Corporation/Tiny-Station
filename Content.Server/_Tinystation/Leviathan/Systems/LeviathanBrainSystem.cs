using System.Numerics;
using Content.Server._Goobstation.SpaceWhale;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Shared.Camera;
using Content.Shared.CCVar;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// Runs the behaviour scripts of leviathans. A few times a second it looks at what the senses have noticed and
/// picks one script; the script then only tells the locomotion where to fly.
/// </summary>
/// <remarks>
/// The order of priority: strike back at whoever hurt it; feed on a fallen creature; chase down prey it sees up
/// close; strike a target it sees from afar or only knows the place of; circle a place it is suspicious of;
/// circle its anchor. A strike that has been announced is never called off.
/// </remarks>
public sealed partial class LeviathanBrainSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedCameraRecoilSystem _cameraRecoil = default!;
    [Dependency] private SharedPoweredLightSystem _poweredLight = default!;
    [Dependency] private LeviathanLocomotionSystem _locomotion = default!;
    [Dependency] private LeviathanSensesSystem _senses = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    [Dependency] private EntityQuery<LeviathanSensesComponent> _sensesQuery = default!;

    /// <summary>
    /// How long a phase of a strike may last before the strike is given up, seconds. A safety net, not a rule
    /// of behaviour: normally every phase ends by its own condition.
    /// </summary>
    private const float PhaseTimeout = 15f;

    /// <summary>
    /// Seconds a strike may spend closing in on a distant target, on top of the time the distance itself takes
    /// at the speed of a chase with half as much again to spare. A target that runs faster than that is let go.
    /// </summary>
    private const float ApproachTimeout = 20f;

    /// <summary>
    /// How far ahead along its way around a box the leviathan looks for the distance to keep, tiles.
    /// </summary>
    private const float BoxLookAhead = 8f;

    /// <summary>
    /// A place is re-targeted by the inspecting orbit only once it has moved this far, tiles.
    /// </summary>
    private const float RetargetDistance = 3f;

    /// <summary>
    /// Radius around a struck or inspected place within which the noises that led there are forgotten, tiles.
    /// </summary>
    private const float DismissRadius = 8f;

    private readonly HashSet<Entity<ActorComponent>> _players = new();
    private readonly HashSet<Entity<PoweredLightComponent>> _lights = new();
    private readonly HashSet<EntityUid> _shaken = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LeviathanBrainComponent, LeviathanLungeEndedEvent>(OnLungeEnded);
        SubscribeLocalEvent<LeviathanBrainComponent, LeviathanArrivedEvent>(OnArrived);
    }

    private void OnLungeEnded(Entity<LeviathanBrainComponent> ent, ref LeviathanLungeEndedEvent args)
    {
        if (ent.Comp.Behavior == LeviathanBehavior.Strike && ent.Comp.Phase == LeviathanStrikePhase.Dash)
            EndDash(ent);
    }

    private void OnArrived(Entity<LeviathanBrainComponent> ent, ref LeviathanArrivedEvent args)
    {
        if (ent.Comp.Behavior != LeviathanBehavior.Strike)
            return;

        switch (ent.Comp.Phase)
        {
            // Reached the far end of the run-up: turn around.
            case LeviathanStrikePhase.RunUp:
                ent.Comp.Phase = LeviathanStrikePhase.Align;
                ent.Comp.PhaseEnds = _timing.CurTime + TimeSpan.FromSeconds(PhaseTimeout);
                break;

            // Got to the target before it could line up: the dash never happened.
            case LeviathanStrikePhase.Dash:
                EndDash(ent);
                break;
        }
    }

    /// <summary>
    /// Turns the scripts off or back on. While off, the leviathan keeps whatever course it was last given and
    /// still bites, rams and roars as before: only the decisions stop.
    /// </summary>
    public void SetEnabled(Entity<LeviathanBrainComponent?> ent, bool enabled)
    {
        if (!Resolve(ent, ref ent.Comp) || ent.Comp.Enabled == enabled)
            return;

        ent.Comp.Enabled = enabled;
        ent.Comp.Behavior = LeviathanBehavior.Roam;
        ent.Comp.Phase = LeviathanStrikePhase.None;
        ent.Comp.Target = null;
        ent.Comp.RoamIssued = false;
    }

    /// <summary>
    /// Sets the circle the leviathan flies when nothing interests it.
    /// </summary>
    public void SetAnchor(Entity<LeviathanBrainComponent?> ent, Vector2 center, float radius)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        ent.Comp.Anchor = center;
        ent.Comp.AnchorRadius = radius;
        ent.Comp.AnchorBox = Vector2.Zero;
        ent.Comp.AnchorSet = true;
        ent.Comp.RoamIssued = false;
    }

    /// <summary>
    /// Makes the leviathan fly around a box instead of a circle when nothing interests it: along the outline
    /// of a station, the same distance from its long sides as from its short ones.
    /// </summary>
    /// <param name="axis">World direction of the long side.</param>
    /// <param name="margin">How far outside the box it flies, tiles.</param>
    public void SetAnchorBox(
        Entity<LeviathanBrainComponent?> ent,
        Vector2 center,
        Vector2 axis,
        float halfLong,
        float halfShort,
        float margin)
    {
        if (!Resolve(ent, ref ent.Comp) || axis.LengthSquared() < 1e-6f)
            return;

        ent.Comp.Anchor = center;
        ent.Comp.AnchorBox = new Vector2(halfLong, halfShort);
        ent.Comp.AnchorAxis = Vector2.Normalize(axis);
        ent.Comp.AnchorMargin = margin;
        ent.Comp.AnchorRadius = (ent.Comp.AnchorBox + new Vector2(margin, margin)).Length();
        ent.Comp.AnchorSet = true;
    }

    /// <summary>
    /// Orders a strike at a place, whatever the leviathan has or has not noticed there.
    /// </summary>
    public void OrderStrike(Entity<LeviathanBrainComponent?> ent, Vector2 position)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        BeginStrike((ent, ent.Comp), null, position, true);
    }

    /// <summary>
    /// Makes the leviathan fly away along a direction and ignore everything until <see cref="Resume"/>.
    /// </summary>
    public void OrderLeave(Entity<LeviathanBrainComponent?> ent, Vector2 direction)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        ent.Comp.Behavior = LeviathanBehavior.Leave;
        ent.Comp.Phase = LeviathanStrikePhase.None;
        ent.Comp.Target = null;
        _locomotion.SetCourse(ent.Owner, direction, ent.Comp.ChaseSpeed);
    }

    /// <summary>
    /// Ends <see cref="OrderLeave"/>: the leviathan goes back to deciding for itself.
    /// </summary>
    public void Resume(Entity<LeviathanBrainComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp) || ent.Comp.Behavior != LeviathanBehavior.Leave)
            return;

        ent.Comp.Behavior = LeviathanBehavior.Roam;
        ent.Comp.RoamIssued = false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<LeviathanBrainComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID == MapId.Nullspace || !comp.Enabled)
                continue;

            comp.ThinkAccumulator += frameTime;
            if (comp.ThinkAccumulator < comp.ThinkInterval)
                continue;

            var elapsed = comp.ThinkAccumulator;
            comp.ThinkAccumulator = 0f;
            Think((uid, comp), xform, elapsed);
        }
    }

    private void Think(Entity<LeviathanBrainComponent> ent, TransformComponent xform, float elapsed)
    {
        var comp = ent.Comp;
        var now = _timing.CurTime;
        var position = _transform.GetWorldPosition(xform);

        if (!comp.AnchorSet)
        {
            comp.Anchor = position;
            comp.AnchorRadius = comp.RoamRadius;
            comp.AnchorSet = true;
        }

        if (comp.Behavior == LeviathanBehavior.Leave)
            return;

        var hurtBy = _senses.TryGetRetaliation(ent.Owner, out var offender, out var offenderPosition);

        if (comp.Behavior == LeviathanBehavior.Strike)
        {
            // Pain redirects a strike that has not been announced yet.
            var redirect = hurtBy &&
                           comp.Target != offender &&
                           comp.Phase is LeviathanStrikePhase.RunUp or LeviathanStrikePhase.Align;

            if (!redirect && ContinueStrike(ent, position, now))
                return;
        }

        if (hurtBy)
        {
            if (now >= comp.NextStrike)
                BeginStrike(ent, offender, offenderPosition, false);
            else
                Chase(ent, offender, offenderPosition);

            return;
        }

        if (!_sensesQuery.TryComp(ent, out var senses) ||
            !_senses.TryGetAttention((ent.Owner, senses), out var attention) ||
            attention.Interest < senses.SuspicionThreshold)
        {
            // Once it has set out to look at a place it sees that through, even if the noise has long faded.
            if (comp.Behavior == LeviathanBehavior.Inspect && ContinueInspect(ent, position, now, elapsed, false))
                return;

            Roam(ent, position);
            return;
        }

        if (attention.Interest < senses.TargetThreshold)
        {
            Inspect(ent, attention, position, now, elapsed);
            return;
        }

        if (attention.Entity is { } creature && attention.Incapacitated)
        {
            Feed(ent, creature, attention.Position);
            return;
        }

        var seen = attention.Entity != null && attention.Visible;
        if (seen && Vector2.Distance(position, attention.Position) <= comp.ChaseRange)
        {
            Chase(ent, attention.Entity!.Value, attention.Position);
            return;
        }

        if (now >= comp.NextStrike && (seen || now >= comp.NextBlindStrike))
        {
            BeginStrike(ent, attention.Entity, attention.Position, !seen, attention.Source);
            return;
        }

        // Wants to strike but cannot yet: keeps watch over the place in the meantime.
        Inspect(ent, attention, position, now, elapsed);
    }

    private void Roam(Entity<LeviathanBrainComponent> ent, Vector2 position)
    {
        var comp = ent.Comp;
        var radius = RoamRadiusAt(comp, position);

        if (comp.Behavior != LeviathanBehavior.Roam ||
            !comp.RoamIssued ||
            MathF.Abs(radius - comp.RoamIssuedRadius) > 1f)
        {
            comp.Behavior = LeviathanBehavior.Roam;
            comp.Phase = LeviathanStrikePhase.None;
            comp.Target = null;
            comp.RoamIssued = true;
            comp.RoamIssuedRadius = radius;
            _locomotion.SetOrbit(ent.Owner, comp.Anchor, radius, false, comp.RoamSpeed);
        }

        // A long way from its circle it travels; on the circle it drifts.
        var offRing = MathF.Abs(Vector2.Distance(position, comp.Anchor) - radius);
        _locomotion.SetDesiredSpeed(ent.Owner, offRing > comp.TransitDistance ? comp.ChaseSpeed : comp.RoamSpeed);
    }

    /// <summary>
    /// Radius of the roaming orbit for where the head is now. Around a box it changes with the bearing, which
    /// makes the orbit follow the outline of the box, the margin away from each of its sides.
    /// </summary>
    private static float RoamRadiusAt(LeviathanBrainComponent comp, Vector2 position)
    {
        if (comp.AnchorBox == Vector2.Zero)
            return comp.AnchorRadius;

        var offset = position - comp.Anchor;
        var distance = offset.Length();
        if (distance < 1f)
            return comp.AnchorRadius;

        // It goes round counter-clockwise and looks a little ahead, so the corners are turned in time.
        var bearing = MathF.Atan2(offset.Y, offset.X) + BoxLookAhead / distance;
        var direction = new Vector2(MathF.Cos(bearing), MathF.Sin(bearing));
        var axis = comp.AnchorAxis;
        var along = MathF.Abs(Vector2.Dot(direction, axis));
        var across = MathF.Abs(direction.X * axis.Y - direction.Y * axis.X);

        // The distance to the box grown by the margin on every side. Adding the margin along the bearing
        // instead would bring the path close to a long side wherever that side is seen at a shallow angle.
        return MathF.Min(
            along > 1e-3f ? (comp.AnchorBox.X + comp.AnchorMargin) / along : float.MaxValue,
            across > 1e-3f ? (comp.AnchorBox.Y + comp.AnchorMargin) / across : float.MaxValue);
    }

    /// <summary>
    /// Circles a place close enough to see all of it. If it finds nothing there for a while, it forgets the
    /// noises that brought it.
    /// </summary>
    private void Inspect(Entity<LeviathanBrainComponent> ent, LeviathanAttention attention, Vector2 position, TimeSpan now, float elapsed)
    {
        var comp = ent.Comp;
        var place = attention.Position;

        if (comp.Behavior != LeviathanBehavior.Inspect || Vector2.Distance(comp.TargetPosition, place) > RetargetDistance)
        {
            comp.Behavior = LeviathanBehavior.Inspect;
            comp.Phase = LeviathanStrikePhase.None;
            comp.RoamIssued = false;
            comp.TargetPosition = place;
            comp.InspectEnds = now + TimeSpan.FromSeconds(comp.InspectTime);
            comp.InspectLooked = 0f;
            _locomotion.SetOrbit(ent.Owner, place, comp.InspectRadius, true, comp.InspectSpeed, 0.3f);
        }

        comp.Target = attention.Entity;
        ContinueInspect(ent, position, now, elapsed, attention.Visible);
    }

    /// <summary>
    /// Flies the inspection that is under way and counts the time spent looking.
    /// </summary>
    /// <returns>False once the place has been looked at, or given up on, and can be let go.</returns>
    private bool ContinueInspect(Entity<LeviathanBrainComponent> ent, Vector2 position, TimeSpan now, float elapsed, bool sees)
    {
        var comp = ent.Comp;
        var near = Vector2.Distance(position, comp.TargetPosition) <= comp.InspectRadius + 4f;

        // Hurries to the place, then circles it slowly. The time to look only runs once it is there.
        _locomotion.SetDesiredSpeed(ent.Owner, near ? comp.InspectSpeed : comp.InspectApproachSpeed);
        if (near)
            comp.InspectLooked += elapsed;
        else
            comp.InspectEnds = now + TimeSpan.FromSeconds(comp.InspectTime);

        var nothingThere = comp.InspectLooked >= comp.InspectLookTime && !sees;
        if (!nothingThere && now < comp.InspectEnds)
            return true;

        _senses.DismissStimuli(ent.Owner, comp.TargetPosition, DismissRadius);
        comp.InspectEnds = now + TimeSpan.FromSeconds(comp.InspectTime);
        comp.InspectLooked = 0f;
        return false;
    }

    private void Chase(Entity<LeviathanBrainComponent> ent, EntityUid target, Vector2 targetPosition)
    {
        var comp = ent.Comp;
        comp.Behavior = LeviathanBehavior.Chase;
        comp.Phase = LeviathanStrikePhase.None;
        comp.RoamIssued = false;
        comp.Target = target;
        comp.TargetPosition = targetPosition;
        _locomotion.SetSeek(ent.Owner, targetPosition, comp.ChaseSpeed, 0f);
    }

    private void Feed(Entity<LeviathanBrainComponent> ent, EntityUid body, Vector2 bodyPosition)
    {
        var comp = ent.Comp;
        comp.Behavior = LeviathanBehavior.Feed;
        comp.Phase = LeviathanStrikePhase.None;
        comp.RoamIssued = false;
        comp.Target = body;
        comp.TargetPosition = bodyPosition;
        _locomotion.SetSeek(ent.Owner, bodyPosition, comp.FeedSpeed, 0.2f);
    }

    /// <summary>
    /// Starts a strike: a run-up if the target is too close for a dash, otherwise straight to lining up.
    /// </summary>
    /// <param name="blind">True if the leviathan does not see what it strikes at.</param>
    /// <param name="source">The thing whose noise is struck at, if the target is a noise that moves.</param>
    private void BeginStrike(
        Entity<LeviathanBrainComponent> ent,
        EntityUid? target,
        Vector2 targetPosition,
        bool blind,
        EntityUid? source = null)
    {
        var comp = ent.Comp;
        var now = _timing.CurTime;
        var position = _transform.GetWorldPosition(ent);
        var offset = position - targetPosition;

        comp.Behavior = LeviathanBehavior.Strike;
        comp.RoamIssued = false;
        comp.Target = target;
        comp.TargetSource = source;
        comp.TargetPosition = targetPosition;
        comp.StrikeBlind = blind;
        comp.PhaseEnds = now + TimeSpan.FromSeconds(PhaseTimeout);
        comp.ApproachEnds = now + TimeSpan.FromSeconds(ApproachTimeout + offset.Length() / MathF.Max(comp.ChaseSpeed, 1f) * 1.5f);

        if (offset.Length() >= comp.StrikeRunUp)
        {
            comp.Phase = LeviathanStrikePhase.Align;
            _locomotion.SetSeek(ent.Owner, targetPosition, comp.StrikeApproachSpeed, 0f);
            return;
        }

        // Too close for a dash: fly straight away from the target first.
        var away = offset.LengthSquared() > 1f ? Vector2.Normalize(offset) : -_locomotion.GetForward(ent.Owner);
        comp.Phase = LeviathanStrikePhase.RunUp;
        _locomotion.SetSeek(ent.Owner, targetPosition + away * (comp.StrikeRunUp + 6f), comp.RunUpSpeed, 0f);
    }

    /// <summary>
    /// Advances the strike in progress.
    /// </summary>
    /// <returns>False once the strike is over and a new decision is due.</returns>
    private bool ContinueStrike(Entity<LeviathanBrainComponent> ent, Vector2 position, TimeSpan now)
    {
        var comp = ent.Comp;

        // Until the dash starts the aim follows the target wherever the leviathan believes it to be.
        if (comp.Phase is LeviathanStrikePhase.RunUp or LeviathanStrikePhase.Align or LeviathanStrikePhase.Warning)
        {
            if (comp.Target is { } target && _senses.TryGetKnownPosition(ent.Owner, target, out var known) ||
                comp.TargetSource is { } source && _senses.TryGetNoisePosition(ent.Owner, source, out known))
            {
                comp.TargetPosition = known;
            }
        }

        var toTarget = comp.TargetPosition - position;

        switch (comp.Phase)
        {
            case LeviathanStrikePhase.RunUp:
                if (toTarget.Length() >= comp.StrikeRunUp || now >= comp.PhaseEnds)
                {
                    comp.Phase = LeviathanStrikePhase.Align;
                    comp.PhaseEnds = now + TimeSpan.FromSeconds(PhaseTimeout);
                }

                return true;

            case LeviathanStrikePhase.Align:
            {
                // From far away it closes in first: a dash is only announced from within its range.
                if (toTarget.Length() > comp.StrikeMaxRange)
                {
                    _locomotion.SetSeek(ent.Owner, comp.TargetPosition, comp.ChaseSpeed, 0f);

                    // Getting there is not lining up: the time allowed for that only runs within range.
                    comp.PhaseEnds = now + TimeSpan.FromSeconds(PhaseTimeout);
                    if (now >= comp.ApproachEnds)
                        EndDash(ent);

                    return true;
                }

                _locomotion.SetSeek(ent.Owner, comp.TargetPosition, comp.StrikeApproachSpeed, 0f);

                var error = LeviathanSteering.ShortestAngle(
                    LeviathanSteering.Heading(_locomotion.GetForward(ent.Owner)),
                    LeviathanSteering.Heading(toTarget));

                if (MathF.Abs(error) <= comp.StrikeAlignTolerance * MathF.PI / 180f)
                {
                    comp.Phase = LeviathanStrikePhase.Warning;
                    comp.PhaseEnds = now + TimeSpan.FromSeconds(comp.StrikeWarning);
                    AnnounceStrike(ent, position, toTarget);
                }
                else if (now >= comp.PhaseEnds)
                {
                    EndDash(ent);
                }

                return true;
            }

            case LeviathanStrikePhase.Warning:
                if (now < comp.PhaseEnds)
                {
                    _locomotion.SetSeek(ent.Owner, comp.TargetPosition, comp.StrikeApproachSpeed, 0f);
                    return true;
                }

                comp.Phase = LeviathanStrikePhase.Dash;
                comp.PhaseEnds = now + TimeSpan.FromSeconds(PhaseTimeout);
                _locomotion.SetAimedLunge(
                    ent.Owner,
                    comp.TargetPosition,
                    comp.StrikeApproachSpeed,
                    comp.LungeSpeed,
                    comp.LungeOvershoot);
                return true;

            case LeviathanStrikePhase.Dash:
                if (now >= comp.PhaseEnds)
                    EndDash(ent);

                return true;

            case LeviathanStrikePhase.Recover:
                if (now < comp.PhaseEnds)
                    return true;

                // The place has been struck: whatever drew it there is settled.
                _senses.DismissStimuli(ent.Owner, comp.TargetPosition, DismissRadius);
                comp.Phase = LeviathanStrikePhase.None;
                comp.Behavior = LeviathanBehavior.Roam;
                comp.RoamIssued = false;
                return false;

            default:
                comp.Behavior = LeviathanBehavior.Roam;
                comp.RoamIssued = false;
                return false;
        }
    }

    private void EndDash(Entity<LeviathanBrainComponent> ent)
    {
        var comp = ent.Comp;
        var now = _timing.CurTime;

        comp.Phase = LeviathanStrikePhase.Recover;
        comp.PhaseEnds = now + TimeSpan.FromSeconds(comp.RecoverTime);
        comp.NextStrike = now + TimeSpan.FromSeconds(comp.StrikeCooldown);
        if (comp.StrikeBlind)
            comp.NextBlindStrike = now + TimeSpan.FromSeconds(comp.BlindStrikeCooldown);
    }

    /// <summary>
    /// The warning before a dash: a roar heard far around, shaking ground and dying lights along the line the
    /// dash will take. This is the only notice prey gets, and it is given with the head already lined up.
    /// </summary>
    private void AnnounceStrike(Entity<LeviathanBrainComponent> ent, Vector2 from, Vector2 toTarget)
    {
        var comp = ent.Comp;
        var map = Transform(ent).MapID;
        var distance = toTarget.Length();
        if (distance < 0.01f)
            return;

        var direction = toTarget / distance;
        var length = distance + comp.LungeOvershoot;

        _audio.PlayEntity(
            comp.StrikeWarningSound,
            Filter.Empty().AddInRange(new MapCoordinates(from, map), comp.StrikeWarningRange, entMan: EntityManager),
            ent,
            true,
            AudioParams.Default.WithMaxDistance(comp.StrikeWarningRange).WithVolume(6f));

        var restoreAt = _timing.CurTime + TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.WhaleLightRestoreSeconds));
        _shaken.Clear();

        // The line is covered with overlapping circles.
        var step = MathF.Max(comp.StrikeDarkenRange, 2f);
        for (var travelled = 0f; travelled <= length; travelled += step)
        {
            var point = new MapCoordinates(from + direction * travelled, map);

            _lights.Clear();
            _lookup.GetEntitiesInRange(point, comp.StrikeDarkenRange, _lights);
            foreach (var light in _lights)
            {
                if (!light.Comp.On)
                    continue;

                // The lights come back on through the restore system of the old whale.
                EnsureComp<WhaleAffectedLightComponent>(light).RestoreAt = restoreAt;
                _poweredLight.SetState(light, false, light.Comp);
            }

            _players.Clear();
            _lookup.GetEntitiesInRange(point, comp.StrikeShakeRange, _players);
            foreach (var player in _players)
            {
                if (_shaken.Add(player))
                    _cameraRecoil.KickCamera(player, direction * 0.8f);
            }
        }
    }
}
