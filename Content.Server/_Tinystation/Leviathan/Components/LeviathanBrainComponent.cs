using System.Numerics;
using Content.Server._Tinystation.Leviathan.Systems;
using Robust.Shared.Audio;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// The scripted behaviour of a leviathan: which script it is running and the numbers those scripts fly by.
/// It never decides to harm anyone directly; it only flies the head, and the attacks follow from where it is.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanBrainSystem))]
public sealed partial class LeviathanBrainComponent : Component
{
    /// <summary>
    /// Seconds between two decisions. Movement itself is updated every tick by the locomotion.
    /// </summary>
    [DataField]
    public float ThinkInterval = 0.3f;

    [DataField]
    public float RoamSpeed = 5f;

    /// <summary>
    /// Radius of the circle it flies when nothing interests it, tiles.
    /// </summary>
    [DataField]
    public float RoamRadius = 25f;

    /// <summary>
    /// Further than this from its roaming circle it flies there at chase speed instead of drifting, tiles.
    /// </summary>
    [DataField]
    public float TransitDistance = 30f;

    [DataField]
    public float InspectSpeed = 4.5f;

    /// <summary>
    /// Speed on the way to a place it wants to inspect, tiles per second.
    /// </summary>
    [DataField]
    public float InspectApproachSpeed = 8f;

    /// <summary>
    /// Radius of the circle it flies around a place it is suspicious of, tiles. Kept inside its all-round sight.
    /// </summary>
    [DataField]
    public float InspectRadius = 9f;

    /// <summary>
    /// How long it keeps circling a place before giving up on it, seconds.
    /// </summary>
    [DataField]
    public float InspectTime = 18f;

    /// <summary>
    /// How long it has to circle a place up close and find nothing before it dismisses what drew it there, seconds.
    /// </summary>
    [DataField]
    public float InspectLookTime = 6f;

    [DataField]
    public float ChaseSpeed = 11f;

    /// <summary>
    /// A visible target closer than this is chased down and bitten; a farther or hidden one is struck. Tiles.
    /// </summary>
    [DataField]
    public float ChaseRange = 14f;

    [DataField]
    public float FeedSpeed = 4f;

    /// <summary>
    /// Distance from the target a strike starts its dash from, tiles. Closer than this it first flies away.
    /// </summary>
    [DataField]
    public float StrikeRunUp = 28f;

    [DataField]
    public float RunUpSpeed = 8f;

    /// <summary>
    /// A dash is not started from further away than this, tiles: from a longer way off it first comes closer.
    /// </summary>
    [DataField]
    public float StrikeMaxRange = 40f;

    /// <summary>
    /// Speed while lining up on the target and during the warning, tiles per second.
    /// </summary>
    [DataField]
    public float StrikeApproachSpeed = 5f;

    /// <summary>
    /// The warning starts once the head points at the target within this many degrees.
    /// </summary>
    [DataField]
    public float StrikeAlignTolerance = 12f;

    /// <summary>
    /// Seconds between the warning and the dash: the time prey has to get out of the way.
    /// </summary>
    [DataField]
    public float StrikeWarning = 2f;

    [DataField]
    public float LungeSpeed = 26f;

    /// <summary>
    /// How far past the target the dash keeps going, tiles.
    /// </summary>
    [DataField]
    public float LungeOvershoot = 15f;

    /// <summary>
    /// Seconds between two strikes.
    /// </summary>
    [DataField]
    public float StrikeCooldown = 25f;

    /// <summary>
    /// Seconds between two strikes at something it cannot see: a noise, a memory, prey behind a wall.
    /// These are the strikes that go through the station.
    /// </summary>
    [DataField]
    public float BlindStrikeCooldown = 45f;

    /// <summary>
    /// Seconds it coasts after a dash before it decides anew.
    /// </summary>
    [DataField]
    public float RecoverTime = 3f;

    /// <summary>
    /// Heard far around the head when a strike is announced.
    /// </summary>
    [DataField]
    public SoundSpecifier StrikeWarningSound = new SoundPathSpecifier("/Audio/_Goobstation/Ambience/SpaceWhale/whale-roar-2.ogg");

    /// <summary>
    /// How far the strike warning carries, tiles.
    /// </summary>
    [DataField]
    public float StrikeWarningRange = 60f;

    /// <summary>
    /// Players this close to the line of the coming dash feel the ground shake, tiles.
    /// </summary>
    [DataField]
    public float StrikeShakeRange = 12f;

    /// <summary>
    /// Lights this close to the line of the coming dash go out, tiles.
    /// </summary>
    [DataField]
    public float StrikeDarkenRange = 4f;

    /// <summary>
    /// False while something else flies the head: an admin steering it by hand, or a test.
    /// </summary>
    [DataField]
    public bool Enabled = true;

    [ViewVariables]
    public LeviathanBehavior Behavior = LeviathanBehavior.Roam;

    [ViewVariables]
    public LeviathanStrikePhase Phase = LeviathanStrikePhase.None;

    /// <summary>
    /// The creature the current script is about, if it is about a creature and not a place.
    /// </summary>
    [ViewVariables]
    public EntityUid? Target;

    /// <summary>
    /// World position the current script is about.
    /// </summary>
    [ViewVariables]
    public Vector2 TargetPosition;

    /// <summary>
    /// True if the strike in progress is aimed at something the leviathan could not see when it began.
    /// </summary>
    [ViewVariables]
    public bool StrikeBlind;

    /// <summary>
    /// The thing whose noise the strike follows, if it is aimed at a noise that moves: a shuttle under thrust.
    /// </summary>
    [ViewVariables]
    public EntityUid? TargetSource;

    [ViewVariables]
    public TimeSpan PhaseEnds;

    /// <summary>
    /// When a strike that is still closing in on a distant target is given up.
    /// </summary>
    [ViewVariables]
    public TimeSpan ApproachEnds;

    [ViewVariables]
    public TimeSpan NextStrike;

    [ViewVariables]
    public TimeSpan NextBlindStrike;

    [ViewVariables]
    public TimeSpan InspectEnds;

    /// <summary>
    /// Seconds spent circling the inspected place up close.
    /// </summary>
    [ViewVariables]
    public float InspectLooked;

    /// <summary>
    /// Center of the circle it flies when nothing interests it.
    /// </summary>
    [ViewVariables]
    public Vector2 Anchor;

    [ViewVariables]
    public float AnchorRadius;

    [ViewVariables]
    public bool AnchorSet;

    /// <summary>
    /// True once the roaming orbit has been handed to the locomotion for the current anchor.
    /// </summary>
    [ViewVariables]
    public bool RoamIssued;

    /// <summary>
    /// Radius of the roaming orbit as it was last handed to the locomotion, tiles.
    /// </summary>
    [ViewVariables]
    public float RoamIssuedRadius;

    /// <summary>
    /// Half of the long and of the short side of the box the leviathan flies around when nothing interests it,
    /// tiles. Zero when it flies a plain circle of <see cref="AnchorRadius"/>.
    /// </summary>
    [ViewVariables]
    public Vector2 AnchorBox;

    /// <summary>
    /// World direction of the long side of <see cref="AnchorBox"/>.
    /// </summary>
    [ViewVariables]
    public Vector2 AnchorAxis = Vector2.UnitX;

    /// <summary>
    /// How far outside <see cref="AnchorBox"/> it flies, tiles.
    /// </summary>
    [ViewVariables]
    public float AnchorMargin;

    [ViewVariables]
    public float ThinkAccumulator;
}

public enum LeviathanBehavior : byte
{
    /// <summary>
    /// Circling its anchor: nothing interests it.
    /// </summary>
    Roam,

    /// <summary>
    /// Circling a place it is suspicious of.
    /// </summary>
    Inspect,

    /// <summary>
    /// Running down a target it can see up close.
    /// </summary>
    Chase,

    /// <summary>
    /// Passing over a fallen creature to swallow it.
    /// </summary>
    Feed,

    /// <summary>
    /// Running up, lining up, warning and dashing through a target.
    /// </summary>
    Strike,

    /// <summary>
    /// Flying away on a fixed course until told otherwise.
    /// </summary>
    Leave,
}

public enum LeviathanStrikePhase : byte
{
    None,

    /// <summary>
    /// Too close to the target: flying away to get room for the dash.
    /// </summary>
    RunUp,

    /// <summary>
    /// Turning towards the target.
    /// </summary>
    Align,

    /// <summary>
    /// Lined up and announcing the dash.
    /// </summary>
    Warning,

    Dash,

    /// <summary>
    /// Coasting after the dash.
    /// </summary>
    Recover,
}
