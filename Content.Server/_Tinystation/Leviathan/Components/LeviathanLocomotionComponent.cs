using System.Numerics;
using Content.Server._Tinystation.Leviathan.Systems;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// Moves the leviathan head like a ship: it only flies forward, turns in arcs and never stops.
/// Other systems state an intent through <see cref="LeviathanLocomotionSystem"/>; the speed and the heading
/// are then eased towards it every tick.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanLocomotionSystem))]
public sealed partial class LeviathanLocomotionComponent : Component
{
    /// <summary>
    /// The head never flies slower than this, tiles per second.
    /// </summary>
    [DataField]
    public float MinSpeed = 1.5f;

    /// <summary>
    /// Speed used when nothing else has been requested, tiles per second.
    /// </summary>
    [DataField]
    public float CruiseSpeed = 5f;

    /// <summary>
    /// Speed gain, tiles per second squared.
    /// </summary>
    [DataField]
    public float Acceleration = 5f;

    /// <summary>
    /// Speed loss, tiles per second squared.
    /// </summary>
    [DataField]
    public float Braking = 8f;

    /// <summary>
    /// Speed gain during a lunge, tiles per second squared.
    /// </summary>
    [DataField]
    public float LungeAcceleration = 40f;

    /// <summary>
    /// At or below this speed the head turns with <see cref="SlowTurnRate"/>.
    /// </summary>
    [DataField]
    public float SlowTurnSpeed = 5f;

    /// <summary>
    /// Turn rate at low speed, degrees per second.
    /// </summary>
    [DataField]
    public float SlowTurnRate = 60f;

    /// <summary>
    /// At or above this speed the head turns with <see cref="FastTurnRate"/>.
    /// </summary>
    [DataField]
    public float FastTurnSpeed = 11f;

    /// <summary>
    /// Turn rate at high speed, degrees per second.
    /// </summary>
    [DataField]
    public float FastTurnRate = 40f;

    /// <summary>
    /// Turn rate during a lunge, degrees per second. Low on purpose: a lunge can be sidestepped.
    /// </summary>
    [DataField]
    public float LungeTurnRate = 12f;

    /// <summary>
    /// How fast the turn rate itself may change, degrees per second squared. Smooths the start and end of a turn.
    /// </summary>
    [DataField]
    public float TurnAcceleration = 240f;

    /// <summary>
    /// Requested turn rate per radian of heading error, 1/s.
    /// </summary>
    [DataField]
    public float TurnGain = 2.5f;

    /// <summary>
    /// Amplitude of the slow S-curve the head draws while cruising, degrees.
    /// </summary>
    [DataField]
    public float WeaveAmplitude = 10f;

    /// <summary>
    /// Period of the S-curve, seconds.
    /// </summary>
    [DataField]
    public float WeavePeriod = 8f;

    /// <summary>
    /// A seek target counts as reached inside this distance. Must exceed the tightest turning circle.
    /// </summary>
    [DataField]
    public float ArriveRadius = 3.5f;

    /// <summary>
    /// Radius of the circle flown around a reached target or the spawn point, tiles.
    /// </summary>
    [DataField]
    public float LoiterRadius = 9f;

    /// <summary>
    /// Radial error at which an orbiting head steers about halfway towards the ring, tiles.
    /// </summary>
    [DataField]
    public float OrbitLookAhead = 6f;

    /// <summary>
    /// Largest angle between the orbit tangent and the heading while closing in on the ring, degrees.
    /// </summary>
    [DataField]
    public float OrbitMaxApproach = 75f;

    /// <summary>
    /// An aimed lunge starts once the head points at its target within this many degrees.
    /// </summary>
    [DataField]
    public float AimTolerance = 3f;

    [ViewVariables]
    public LeviathanMoveMode Mode = LeviathanMoveMode.Orbit;

    /// <summary>
    /// World position of the seek target or the orbit center.
    /// </summary>
    [ViewVariables]
    public Vector2 Target;

    [ViewVariables]
    public float OrbitRadius;

    [ViewVariables]
    public bool OrbitClockwise;

    /// <summary>
    /// Heading to hold in <see cref="LeviathanMoveMode.Course"/>, radians.
    /// </summary>
    [ViewVariables]
    public float CourseHeading;

    /// <summary>
    /// Speed the current intent asks for, tiles per second.
    /// </summary>
    [ViewVariables]
    public float DesiredSpeed;

    /// <summary>
    /// Multiplier of the S-curve for the current intent: 1 while cruising, 0 for a straight line.
    /// </summary>
    [ViewVariables]
    public float WeaveScale = 1f;

    /// <summary>
    /// Current heading in radians, 0 along +X, counter-clockwise positive.
    /// </summary>
    [ViewVariables]
    public float Heading;

    /// <summary>
    /// Current turn rate, radians per second.
    /// </summary>
    [ViewVariables]
    public float AngularVelocity;

    /// <summary>
    /// Current speed, tiles per second.
    /// </summary>
    [ViewVariables]
    public float Speed;

    [ViewVariables]
    public float WeavePhase;

    [ViewVariables]
    public bool Lunging;

    /// <summary>
    /// Distance left in the current lunge, tiles.
    /// </summary>
    [ViewVariables]
    public float LungeRemaining;

    /// <summary>
    /// Speed of the lunge that <see cref="LeviathanMoveMode.Aim"/> is lining up, tiles per second.
    /// </summary>
    [ViewVariables]
    public float AimLungeSpeed;

    /// <summary>
    /// How far past the target that lunge keeps going, tiles.
    /// </summary>
    [ViewVariables]
    public float AimOvershoot;

    /// <summary>
    /// Hard speed limit set by whatever the head is chewing through; reset every tick by the maw.
    /// </summary>
    [ViewVariables]
    public float SpeedCap = float.MaxValue;

    /// <summary>
    /// While positive the head turns at full rate in the direction of <see cref="ForcedTurnSign"/>, seconds.
    /// Used to steer away from something it cannot break.
    /// </summary>
    [ViewVariables]
    public float ForcedTurnTime;

    [ViewVariables]
    public float ForcedTurnSign;

    /// <summary>
    /// Debug switch: the head keeps its place and heading.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public bool Frozen;

    /// <summary>
    /// False until the system has taken the heading and the default intent from the spawn transform.
    /// </summary>
    [ViewVariables]
    public bool Seeded;
}

public enum LeviathanMoveMode : byte
{
    /// <summary>
    /// Fly to a point; on arrival start circling it.
    /// </summary>
    Seek,

    /// <summary>
    /// Circle a point at a fixed radius.
    /// </summary>
    Orbit,

    /// <summary>
    /// Hold a heading.
    /// </summary>
    Course,

    /// <summary>
    /// Turn towards a point and lunge through it as soon as the head is lined up.
    /// </summary>
    Aim,
}
