using System.Numerics;
using Content.Server._Tinystation.Leviathan.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Map;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// What the leviathan can perceive and how much each thing interests it. It only reacts to what it has seen,
/// heard or felt: creatures that stay quiet, still and out of sight do not exist for it.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanSensesSystem))]
public sealed partial class LeviathanSensesComponent : Component
{
    /// <summary>
    /// How far the head sees along its heading, tiles.
    /// </summary>
    [DataField]
    public float SightRange = 40f;

    /// <summary>
    /// Full width of the cone of sight in front of the head, degrees.
    /// </summary>
    [DataField]
    public float SightCone = 140f;

    /// <summary>
    /// Inside this range the head sees in every direction, tiles.
    /// </summary>
    [DataField]
    public float CloseSightRange = 12f;

    /// <summary>
    /// Interest gained per second from a creature that is seen moving.
    /// </summary>
    [DataField]
    public float MovingNoticeRate = 40f;

    /// <summary>
    /// Interest gained per second from a creature that is seen standing still. Freezing in plain sight buys time.
    /// </summary>
    [DataField]
    public float StillNoticeRate = 15f;

    /// <summary>
    /// A creature faster than this counts as moving, tiles per second.
    /// </summary>
    [DataField]
    public float MovingSpeed = 0.5f;

    /// <summary>
    /// Range of the sense that feels running creatures through walls, tiles.
    /// </summary>
    [DataField]
    public float LifeSenseRange = 8f;

    /// <summary>
    /// A creature faster than this is felt by the life sense: walking is quiet, running is not. Tiles per second.
    /// </summary>
    [DataField]
    public float LifeSenseSpeed = 3f;

    /// <summary>
    /// Inside this range every living creature is felt, moving or not, tiles.
    /// </summary>
    [DataField]
    public float LifeSenseCloseRange = 3f;

    /// <summary>
    /// Interest gained per second from a creature felt by the life sense.
    /// </summary>
    [DataField]
    public float LifeSenseRate = 30f;

    /// <summary>
    /// Interest lost per second by anything that is not being perceived right now.
    /// </summary>
    [DataField]
    public float InterestDecay = 5f;

    /// <summary>
    /// From this interest on the leviathan is suspicious and comes closer to look.
    /// </summary>
    [DataField]
    public float SuspicionThreshold = 30f;

    /// <summary>
    /// From this interest on the thing is a target and gets struck.
    /// </summary>
    [DataField]
    public float TargetThreshold = 70f;

    [DataField]
    public float MaxInterest = 100f;

    /// <summary>
    /// A creature not perceived for this long is lost: what remains is a memory of where it was, seconds.
    /// </summary>
    [DataField]
    public float LoseTrackTime = 6f;

    /// <summary>
    /// Seconds between two scans of the surroundings.
    /// </summary>
    [DataField]
    public float ScanInterval = 0.3f;

    /// <summary>
    /// Noises and memories closer than this to an existing one are merged into it, tiles.
    /// </summary>
    [DataField]
    public float StimulusMergeRadius = 4f;

    /// <summary>
    /// For how long whoever hurt the leviathan stays known to it wherever they hide, seconds.
    /// </summary>
    [DataField]
    public float RetaliationTime = 20f;

    /// <summary>
    /// Window over which damage is summed to pick the worst offender, seconds.
    /// </summary>
    [DataField]
    public float RetaliationWindow = 5f;

    /// <summary>
    /// Played to a player the leviathan has noticed, and to nobody else.
    /// </summary>
    [DataField]
    public SoundSpecifier HeartbeatSound = new SoundPathSpecifier("/Audio/_Goobstation/Ambience/SpaceWhale/whale-heartbeat.ogg");

    /// <summary>
    /// Length of <see cref="HeartbeatSound"/> at normal pitch, seconds.
    /// </summary>
    [DataField]
    public float HeartbeatLength = 9.1f;

    /// <summary>
    /// Pitch of the heartbeat for a creature that has become a target; a suspect hears it at normal pitch.
    /// </summary>
    [DataField]
    public float HeartbeatTargetPitch = 1.5f;

    /// <summary>
    /// Players this close to a noise the leviathan has noticed hear the heartbeat too, tiles: it does not know
    /// who made the noise, only where.
    /// </summary>
    [DataField]
    public float HeartbeatPlaceRadius = 4f;

    /// <summary>
    /// Creatures the leviathan currently knows about.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, LeviathanTrackedEntity> Tracked = new();

    /// <summary>
    /// Places that interest it: noises, blood, the last known position of a creature it lost.
    /// </summary>
    [ViewVariables]
    public List<LeviathanStimulus> Stimuli = new();

    /// <summary>
    /// Recent damage per offender, for retaliation.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, List<LeviathanPainRecord>> Pain = new();

    /// <summary>
    /// Whoever hurt it the most lately. Known to it regardless of walls until <see cref="RetaliationUntil"/>.
    /// </summary>
    [ViewVariables]
    public EntityUid? Retaliation;

    [ViewVariables]
    public TimeSpan RetaliationUntil;

    /// <summary>
    /// The heartbeat as each player who hears it is hearing it.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, LeviathanHeartbeat> Heartbeats = new();

    /// <summary>
    /// The map everything above was perceived on. Nothing of it means anything on another map.
    /// </summary>
    [ViewVariables]
    public MapId Map = MapId.Nullspace;

    [ViewVariables]
    public float ScanAccumulator;
}

public sealed class LeviathanTrackedEntity
{
    public float Interest;

    /// <summary>
    /// When it was last seen, heard or felt.
    /// </summary>
    public TimeSpan LastContact;

    /// <summary>
    /// World position at the last contact.
    /// </summary>
    public Vector2 LastPosition;

    /// <summary>
    /// True if the last scan had a line of sight to it.
    /// </summary>
    public bool Visible;

    /// <summary>
    /// True if it was down (critical or dead) at the last contact: food rather than prey.
    /// </summary>
    public bool Incapacitated;
}

public sealed class LeviathanHeartbeat
{
    /// <summary>
    /// When the heartbeat that is playing ends and the next one may start.
    /// </summary>
    public TimeSpan Next;

    /// <summary>
    /// True if the one playing is the quick heartbeat of a target.
    /// </summary>
    public bool Hunted;

    public EntityUid? Stream;
}

public sealed class LeviathanStimulus
{
    public Vector2 Position;
    public float Interest;
    public LeviathanStimulusKind Kind;
    public TimeSpan LastUpdated;

    /// <summary>
    /// The thing that keeps making this noise as it moves, such as a shuttle under thrust. The noise then
    /// follows it instead of belonging to a place.
    /// </summary>
    public EntityUid? Source;

    /// <summary>
    /// The place has just been looked at and found empty: it is left alone until this time.
    /// </summary>
    public TimeSpan IgnoredUntil;
}

public enum LeviathanStimulusKind : byte
{
    Noise,
    Blood,
    LostTrack,
}

public readonly record struct LeviathanPainRecord(TimeSpan Time, float Amount);

/// <summary>
/// The thing the leviathan cares about most right now.
/// </summary>
/// <param name="Entity">The creature, or null if this is only a place.</param>
/// <param name="Position">World position of the creature or the place.</param>
/// <param name="Interest">0 to 100.</param>
/// <param name="Visible">True if the creature is in sight right now.</param>
/// <param name="Incapacitated">True if the creature is down: food rather than prey.</param>
/// <param name="Source">The thing that makes the noise, if this is a noise that moves with its source.</param>
public readonly record struct LeviathanAttention(
    EntityUid? Entity,
    Vector2 Position,
    float Interest,
    bool Visible,
    bool Incapacitated,
    EntityUid? Source = null);
