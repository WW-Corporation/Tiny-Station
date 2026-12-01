using System.Numerics;
using Content.Server._Tinystation.Leviathan.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// Flies leviathan heads. Callers only state where the head should go; the system turns that into a smooth
/// path by limiting how fast the speed, the heading and the turn rate may change. The head has no collision
/// with structures and its position is written straight to the transform.
/// </summary>
public sealed partial class LeviathanLocomotionSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private const float DegreesToRadians = MathF.PI / 180f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LeviathanLocomotionComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<LeviathanLocomotionComponent> ent, ref MapInitEvent args)
    {
        // A head created in nullspace is seeded on its first tick on a real map instead.
        var xform = Transform(ent);
        if (xform.MapID != MapId.Nullspace)
            Seed(ent, xform);
    }

    /// <summary>
    /// Fly to a world position and start circling it on arrival.
    /// </summary>
    public void SetSeek(Entity<LeviathanLocomotionComponent?> ent, Vector2 target, float speed, float weave = 1f)
    {
        if (!Resolve(ent, ref ent.Comp) || !IsFinite(target) || !float.IsFinite(speed))
            return;

        EndLunge((ent, ent.Comp), false);
        ent.Comp.Mode = LeviathanMoveMode.Seek;
        ent.Comp.Target = target;
        ent.Comp.DesiredSpeed = speed;
        ent.Comp.WeaveScale = weave;
    }

    /// <summary>
    /// Circle a world position at the given radius.
    /// </summary>
    public void SetOrbit(
        Entity<LeviathanLocomotionComponent?> ent,
        Vector2 center,
        float radius,
        bool clockwise,
        float speed,
        float weave = 1f)
    {
        if (!Resolve(ent, ref ent.Comp) || !IsFinite(center) || !float.IsFinite(radius) || !float.IsFinite(speed))
            return;

        EndLunge((ent, ent.Comp), false);
        ent.Comp.Mode = LeviathanMoveMode.Orbit;
        ent.Comp.Target = center;
        ent.Comp.OrbitRadius = MathF.Max(radius, 1f);
        ent.Comp.OrbitClockwise = clockwise;
        ent.Comp.DesiredSpeed = speed;
        ent.Comp.WeaveScale = weave;
    }

    /// <summary>
    /// Hold a direction.
    /// </summary>
    public void SetCourse(Entity<LeviathanLocomotionComponent?> ent, Vector2 direction, float speed, float weave = 0f)
    {
        if (!Resolve(ent, ref ent.Comp) || !IsFinite(direction) || direction.LengthSquared() < 1e-6f || !float.IsFinite(speed))
            return;

        EndLunge((ent, ent.Comp), false);
        ent.Comp.Mode = LeviathanMoveMode.Course;
        ent.Comp.CourseHeading = LeviathanSteering.Heading(direction);
        ent.Comp.DesiredSpeed = speed;
        ent.Comp.WeaveScale = weave;
    }

    /// <summary>
    /// Dash along a direction for a set distance. The heading is locked to that direction for the whole dash;
    /// <see cref="LeviathanLungeEndedEvent"/> is raised when the distance is covered.
    /// </summary>
    public void StartLunge(Entity<LeviathanLocomotionComponent?> ent, Vector2 direction, float speed, float distance)
    {
        if (!Resolve(ent, ref ent.Comp) ||
            !IsFinite(direction) ||
            direction.LengthSquared() < 1e-6f ||
            !float.IsFinite(speed) ||
            !float.IsFinite(distance))
        {
            return;
        }

        ent.Comp.Mode = LeviathanMoveMode.Course;
        ent.Comp.CourseHeading = LeviathanSteering.Heading(direction);
        ent.Comp.DesiredSpeed = speed;
        ent.Comp.WeaveScale = 0f;
        ent.Comp.Lunging = true;
        ent.Comp.LungeRemaining = distance;
    }

    /// <summary>
    /// Turn towards a world position and lunge through it once lined up. A lunge barely steers, so this is how
    /// a strike at a point is flown. If the head gets to the point before it is lined up, the lunge is dropped
    /// and <see cref="LeviathanArrivedEvent"/> is raised instead.
    /// </summary>
    /// <param name="approachSpeed">Speed while turning towards the target, tiles per second.</param>
    /// <param name="lungeSpeed">Speed of the lunge itself, tiles per second.</param>
    /// <param name="overshoot">How far past the target the lunge keeps going, tiles.</param>
    public void SetAimedLunge(
        Entity<LeviathanLocomotionComponent?> ent,
        Vector2 target,
        float approachSpeed,
        float lungeSpeed,
        float overshoot)
    {
        if (!Resolve(ent, ref ent.Comp) ||
            !IsFinite(target) ||
            !float.IsFinite(approachSpeed) ||
            !float.IsFinite(lungeSpeed) ||
            !float.IsFinite(overshoot))
        {
            return;
        }

        EndLunge((ent, ent.Comp), false);
        ent.Comp.Mode = LeviathanMoveMode.Aim;
        ent.Comp.Target = target;
        ent.Comp.DesiredSpeed = approachSpeed;
        ent.Comp.WeaveScale = 0f;
        ent.Comp.AimLungeSpeed = lungeSpeed;
        ent.Comp.AimOvershoot = overshoot;
    }

    /// <summary>
    /// Ends a lunge where the head is, as if it had covered its distance. For a lunge that has run into
    /// something it cannot go through.
    /// </summary>
    public void StopLunge(Entity<LeviathanLocomotionComponent?> ent)
    {
        if (Resolve(ent, ref ent.Comp, false))
            EndLunge((ent, ent.Comp), true);
    }

    /// <summary>
    /// Takes away whatever velocity the physics has given a part of the leviathan. Flying on and off a moving
    /// grid hands a body that grid's velocity, and a kinematic body keeps what it is given, for good. The parts
    /// are moved by being placed, never by a velocity.
    /// </summary>
    public void StopBody(EntityUid part)
    {
        if (!_physicsQuery.TryComp(part, out var body) ||
            body.LinearVelocity == Vector2.Zero && body.AngularVelocity == 0f)
        {
            return;
        }

        _physics.SetLinearVelocity(part, Vector2.Zero, body: body);
        _physics.SetAngularVelocity(part, 0f, body: body);
    }

    /// <summary>
    /// Limits the speed for the current tick. The maw calls this while the head is chewing through something.
    /// </summary>
    public void SetSpeedCap(Entity<LeviathanLocomotionComponent?> ent, float cap)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        ent.Comp.SpeedCap = cap;
    }

    /// <summary>
    /// Makes the head turn at full rate to one side for a while, whatever its intent says.
    /// </summary>
    /// <param name="sign">Positive turns counter-clockwise, negative clockwise.</param>
    public void ForceTurn(Entity<LeviathanLocomotionComponent?> ent, float sign, float seconds)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        ent.Comp.ForcedTurnSign = MathF.Sign(sign);
        ent.Comp.ForcedTurnTime = seconds;
    }

    /// <summary>
    /// Changes the speed the current intent asks for, tiles per second.
    /// </summary>
    public void SetDesiredSpeed(Entity<LeviathanLocomotionComponent?> ent, float speed)
    {
        if (!Resolve(ent, ref ent.Comp) || !float.IsFinite(speed))
            return;

        ent.Comp.DesiredSpeed = MathF.Max(speed, ent.Comp.MinSpeed);
    }

    /// <summary>
    /// Debug: stops or resumes all movement of the head.
    /// </summary>
    public void SetFrozen(Entity<LeviathanLocomotionComponent?> ent, bool frozen)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        ent.Comp.Frozen = frozen;
    }

    /// <summary>
    /// Unit vector the head is flying along.
    /// </summary>
    public Vector2 GetForward(Entity<LeviathanLocomotionComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return _transform.GetWorldRotation(ent).ToWorldVec();

        return LeviathanSteering.Direction(ent.Comp.Heading);
    }

    /// <summary>
    /// Turning radius the head would have at the given speed, tiles.
    /// </summary>
    public float GetTurnRadius(LeviathanLocomotionComponent comp, float speed)
    {
        return LeviathanSteering.TurnRadius(
            speed,
            comp.SlowTurnSpeed,
            comp.SlowTurnRate * DegreesToRadians,
            comp.FastTurnSpeed,
            comp.FastTurnRate * DegreesToRadians);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<LeviathanLocomotionComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            if (!comp.Seeded)
                Seed((uid, comp), xform);

            Step((uid, comp), xform, frameTime);
        }
    }

    private void Step(Entity<LeviathanLocomotionComponent> ent, TransformComponent xform, float frameTime)
    {
        var comp = ent.Comp;
        var speedCap = comp.SpeedCap;
        comp.SpeedCap = float.MaxValue;

        if (comp.Frozen)
        {
            // Held in place: it has no speed, so nothing mistakes it for a moving body.
            comp.Speed = 0f;
            comp.AngularVelocity = 0f;
            StopBody(ent);
            return;
        }

        var position = _transform.GetWorldPosition(xform);
        var slowRate = comp.SlowTurnRate * DegreesToRadians;
        var fastRate = comp.FastTurnRate * DegreesToRadians;

        var desiredSpeed = comp.DesiredSpeed;
        float desiredHeading;

        switch (comp.Mode)
        {
            case LeviathanMoveMode.Seek:
            case LeviathanMoveMode.Aim:
            {
                var toTarget = comp.Target - position;
                var distance = toTarget.Length();
                if (distance <= comp.ArriveRadius)
                {
                    Arrive(ent);
                    goto case LeviathanMoveMode.Orbit;
                }

                desiredHeading = LeviathanSteering.Heading(toTarget);
                var bearingError = LeviathanSteering.ShortestAngle(comp.Heading, desiredHeading);

                if (comp.Mode == LeviathanMoveMode.Aim && MathF.Abs(bearingError) <= comp.AimTolerance * DegreesToRadians)
                {
                    StartLunge((ent, comp), toTarget, comp.AimLungeSpeed, distance + comp.AimOvershoot);
                    desiredSpeed = comp.DesiredSpeed;
                    break;
                }

                // A head that turns too wide for the remaining distance would circle the target forever.
                var radius = LeviathanSteering.RadiusToReach(distance, bearingError);
                desiredSpeed = MathF.Min(
                    desiredSpeed,
                    LeviathanSteering.MaxSpeedForRadius(
                        radius,
                        comp.MinSpeed,
                        desiredSpeed,
                        comp.SlowTurnSpeed,
                        slowRate,
                        comp.FastTurnSpeed,
                        fastRate));
                break;
            }

            case LeviathanMoveMode.Orbit:
            {
                desiredHeading = LeviathanSteering.OrbitHeading(
                    position,
                    comp.Target,
                    comp.OrbitRadius,
                    comp.OrbitClockwise,
                    comp.OrbitLookAhead,
                    comp.OrbitMaxApproach * DegreesToRadians,
                    comp.Heading);

                // The ring cannot be held at a speed whose turning circle is wider than the ring itself. Far from
                // the ring that does not matter yet, so the limit is blended in over the approach.
                var ringSpeed = LeviathanSteering.MaxSpeedForRadius(
                    comp.OrbitRadius * 0.85f,
                    comp.MinSpeed,
                    desiredSpeed,
                    comp.SlowTurnSpeed,
                    slowRate,
                    comp.FastTurnSpeed,
                    fastRate);
                var offRing = MathF.Abs((position - comp.Target).Length() - comp.OrbitRadius);
                var free = Math.Clamp(offRing / MathF.Max(comp.OrbitLookAhead, 0.1f) - 1f, 0f, 1f);
                desiredSpeed = ringSpeed + (desiredSpeed - ringSpeed) * free;
                break;
            }

            default:
                desiredHeading = comp.CourseHeading;
                break;
        }

        // The cruise S-curve: the wanted heading sways, the turn limits below make the path follow it softly.
        comp.WeavePhase = (comp.WeavePhase + frameTime * MathF.Tau / MathF.Max(comp.WeavePeriod, 0.1f)) % MathF.Tau;
        if (!comp.Lunging && comp.WeaveScale > 0f)
            desiredHeading += comp.WeaveAmplitude * DegreesToRadians * comp.WeaveScale * MathF.Sin(comp.WeavePhase);

        var maxRate = comp.Lunging
            ? comp.LungeTurnRate * DegreesToRadians
            : LeviathanSteering.TurnRate(comp.Speed, comp.SlowTurnSpeed, slowRate, comp.FastTurnSpeed, fastRate);

        var error = LeviathanSteering.ShortestAngle(comp.Heading, desiredHeading);
        var wantedRate = Math.Clamp(error * comp.TurnGain, -maxRate, maxRate);

        if (comp.ForcedTurnTime > 0f)
        {
            comp.ForcedTurnTime -= frameTime;
            wantedRate = comp.ForcedTurnSign * maxRate;
        }

        var rateStep = comp.TurnAcceleration * DegreesToRadians * frameTime;
        comp.AngularVelocity += Math.Clamp(wantedRate - comp.AngularVelocity, -rateStep, rateStep);
        comp.AngularVelocity = Math.Clamp(comp.AngularVelocity, -maxRate, maxRate);
        comp.Heading = LeviathanSteering.WrapHeading(comp.Heading + comp.AngularVelocity * frameTime);

        var acceleration = comp.Lunging ? comp.LungeAcceleration : comp.Acceleration;
        var speedStep = Math.Clamp(desiredSpeed - comp.Speed, -comp.Braking * frameTime, acceleration * frameTime);
        comp.Speed = MathF.Max(comp.Speed + speedStep, comp.MinSpeed);

        // Running into something solid is an impact: the speed drops at once, not through the braking limit.
        if (comp.Speed > speedCap)
            comp.Speed = MathF.Max(speedCap, MathF.Min(comp.MinSpeed, comp.Speed));

        var direction = LeviathanSteering.Direction(comp.Heading);
        var travelled = comp.Speed * frameTime;
        _transform.SetWorldPositionRotation(ent, position + direction * travelled, direction.ToWorldAngle(), xform);
        StopBody(ent);

        if (!comp.Lunging)
            return;

        comp.LungeRemaining -= travelled;
        if (comp.LungeRemaining <= 0f)
            EndLunge(ent, true);
    }

    /// <summary>
    /// Takes the heading from the transform and starts circling the spot the head stands on.
    /// </summary>
    private void Seed(Entity<LeviathanLocomotionComponent> ent, TransformComponent xform)
    {
        var comp = ent.Comp;
        var (position, rotation) = _transform.GetWorldPositionRotation(xform);

        comp.Seeded = true;
        comp.Heading = LeviathanSteering.Heading(rotation.ToWorldVec());
        comp.Speed = comp.MinSpeed;
        comp.Mode = LeviathanMoveMode.Orbit;
        comp.Target = position;
        comp.OrbitRadius = comp.LoiterRadius;
        comp.OrbitClockwise = false;
        comp.DesiredSpeed = comp.CruiseSpeed;
        comp.WeaveScale = 1f;
    }

    private static bool IsFinite(Vector2 vector)
    {
        return float.IsFinite(vector.X) && float.IsFinite(vector.Y);
    }

    private void Arrive(Entity<LeviathanLocomotionComponent> ent)
    {
        var comp = ent.Comp;
        var target = comp.Target;

        comp.Mode = LeviathanMoveMode.Orbit;
        comp.OrbitRadius = comp.LoiterRadius;
        comp.DesiredSpeed = MathF.Min(comp.DesiredSpeed, comp.CruiseSpeed);

        var ev = new LeviathanArrivedEvent(target);
        RaiseLocalEvent(ent, ref ev);
    }

    private void EndLunge(Entity<LeviathanLocomotionComponent> ent, bool completed)
    {
        var comp = ent.Comp;
        if (!comp.Lunging)
            return;

        comp.Lunging = false;
        comp.LungeRemaining = 0f;

        if (!completed)
            return;

        // Without a new intent the head coasts out of the dash and circles where the dash has ended.
        comp.Mode = LeviathanMoveMode.Orbit;
        comp.Target = _transform.GetWorldPosition(ent);
        comp.OrbitRadius = comp.LoiterRadius;
        comp.DesiredSpeed = comp.CruiseSpeed;
        comp.WeaveScale = 1f;

        var ev = new LeviathanLungeEndedEvent();
        RaiseLocalEvent(ent, ref ev);
    }
}

/// <summary>
/// Raised on a leviathan head when it has reached a seek target and started circling it.
/// </summary>
[ByRefEvent]
public readonly record struct LeviathanArrivedEvent(Vector2 Target);

/// <summary>
/// Raised on a leviathan head when a lunge has covered its distance.
/// </summary>
[ByRefEvent]
public readonly record struct LeviathanLungeEndedEvent;
