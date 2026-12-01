using Content.Server._Tinystation.Leviathan.Systems;
using Content.Shared.Damage;
using Robust.Shared.Audio;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// Everything the leviathan hurts creatures with: the bite, the lunge, the body, the tail and the roar, and
/// the stomach it swallows the fallen into.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanAttacksSystem))]
public sealed partial class LeviathanAttacksComponent : Component
{
    #region Bite

    /// <summary>
    /// Damage of one bite. Meant to put an unarmored humanoid straight into a critical state.
    /// </summary>
    [DataField(required: true)]
    public DamageSpecifier BiteDamage = new();

    /// <summary>
    /// Reach of the bite from the head center, tiles.
    /// </summary>
    [DataField]
    public float BiteRange = 3.5f;

    /// <summary>
    /// Full width of the arc in front of the head that the bite covers, degrees.
    /// </summary>
    [DataField]
    public float BiteArc = 90f;

    /// <summary>
    /// Seconds between two bites.
    /// </summary>
    [DataField]
    public float BiteCooldown = 1f;

    [DataField]
    public SoundSpecifier BiteSound = new SoundPathSpecifier("/Audio/Effects/bite.ogg");

    #endregion

    #region Lunge

    /// <summary>
    /// Damage to a creature caught by the head during a lunge.
    /// </summary>
    [DataField(required: true)]
    public DamageSpecifier LungeDamage = new();

    /// <summary>
    /// Distance from the head center at which a lunging head catches a creature, tiles.
    /// </summary>
    [DataField]
    public float LungeHitRadius = 2.2f;

    /// <summary>
    /// How far a creature hit by a lunge is thrown, tiles.
    /// </summary>
    [DataField]
    public float LungeThrowDistance = 7f;

    /// <summary>
    /// For how long a creature hit by a lunge stays on the ground, seconds.
    /// </summary>
    [DataField]
    public float LungeKnockdown = 2f;

    #endregion

    #region Swallow

    /// <summary>
    /// Creatures that are down (critical or dead) this close in front of the head are swallowed, tiles.
    /// </summary>
    [DataField]
    public float SwallowRange = 3f;

    /// <summary>
    /// Full width of the arc in front of the head that the maw covers, degrees.
    /// </summary>
    [DataField]
    public float SwallowArc = 140f;

    [DataField]
    public float SwallowInterval = 0.25f;

    [DataField]
    public string StomachContainer = "leviathan_stomach";

    /// <summary>
    /// Seconds after throwing up during which nothing is swallowed, or the bodies lying at the maw would go
    /// straight back in.
    /// </summary>
    [DataField]
    public float RegurgitateRest = 15f;

    #endregion

    #region Body contact

    /// <summary>
    /// Damage to a creature touched by the moving body.
    /// </summary>
    [DataField(required: true)]
    public DamageSpecifier ContactDamage = new();

    /// <summary>
    /// Distance from a segment center at which the body touches a creature, tiles.
    /// </summary>
    [DataField]
    public float ContactRadius = 1.3f;

    /// <summary>
    /// The body only hurts while the head moves at least this fast, tiles per second.
    /// </summary>
    [DataField]
    public float ContactMinSpeed = 3f;

    /// <summary>
    /// Seconds before the body may hurt the same creature again.
    /// </summary>
    [DataField]
    public float ContactCooldown = 1f;

    [DataField]
    public float ContactThrowDistance = 3f;

    [DataField]
    public float ContactInterval = 0.2f;

    #endregion

    #region Tail whip

    [DataField(required: true)]
    public DamageSpecifier WhipDamage = new();

    /// <summary>
    /// Seconds between the warning and the swing.
    /// </summary>
    [DataField]
    public float WhipWarning = 1.5f;

    /// <summary>
    /// How long the swing itself takes, seconds.
    /// </summary>
    [DataField]
    public float WhipDuration = 0.5f;

    /// <summary>
    /// How far the tail tip swings out, tiles.
    /// </summary>
    [DataField]
    public float WhipAmplitude = 3.5f;

    [DataField]
    public float WhipCooldown = 20f;

    /// <summary>
    /// Creatures this close to the rear segments provoke a whip, tiles.
    /// </summary>
    [DataField]
    public float WhipTriggerRadius = 2.5f;

    /// <summary>
    /// How many creatures at the tail provoke a whip. A hit on the tail provokes it regardless.
    /// </summary>
    [DataField]
    public int WhipTriggerCount = 2;

    /// <summary>
    /// Distance from a swinging segment at which the whip hits, tiles.
    /// </summary>
    [DataField]
    public float WhipHitRadius = 1.8f;

    [DataField]
    public float WhipThrowDistance = 8f;

    /// <summary>
    /// For how long a creature hit by the tail cannot act, seconds.
    /// </summary>
    [DataField]
    public float WhipParalyze = 2f;

    [DataField]
    public SoundSpecifier WhipWarningSound = new SoundPathSpecifier("/Audio/_Goobstation/Ambience/SpaceWhale/whale-tail-warn.ogg");

    #endregion

    #region Roar

    /// <summary>
    /// Reach of the roar from the head, tiles.
    /// </summary>
    [DataField]
    public float RoarRadius = 10f;

    [DataField]
    public float RoarCooldown = 25f;

    [DataField]
    public float RoarStun = 2f;

    [DataField]
    public float RoarSlow = 5f;

    /// <summary>
    /// Movement speed multiplier of creatures slowed by the roar.
    /// </summary>
    [DataField]
    public float RoarSlowMultiplier = 0.55f;

    /// <summary>
    /// This many living creatures within <see cref="RoarCrowdRadius"/> of the head provoke a roar.
    /// </summary>
    [DataField]
    public int RoarCrowdCount = 3;

    [DataField]
    public float RoarCrowdRadius = 8f;

    /// <summary>
    /// This much damage taken within <see cref="RoarDamageWindow"/> seconds provokes a roar.
    /// </summary>
    [DataField]
    public float RoarDamageTrigger = 150f;

    [DataField]
    public float RoarDamageWindow = 3f;

    [DataField]
    public SoundSpecifier RoarSound = new SoundCollectionSpecifier("LeviathanRoar");

    #endregion

    [ViewVariables]
    public TimeSpan NextBite;

    [ViewVariables]
    public TimeSpan NextRoar;

    [ViewVariables]
    public TimeSpan NextWhip;

    /// <summary>
    /// When the tail whip that has been announced will swing; null when none is pending.
    /// </summary>
    [ViewVariables]
    public TimeSpan? WhipSwingAt;

    /// <summary>
    /// Until when the swinging tail hits whatever it reaches.
    /// </summary>
    [ViewVariables]
    public TimeSpan WhipHitsUntil;

    /// <summary>
    /// Side of the current whip: 1 swings to the left of the direction of travel, -1 to the right.
    /// </summary>
    [ViewVariables]
    public float WhipSide = 1f;

    [ViewVariables]
    public float SwallowAccumulator;

    /// <summary>
    /// Nothing is swallowed before this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan SwallowBlockedUntil;

    [ViewVariables]
    public float ContactAccumulator;

    [ViewVariables]
    public float RoarCheckAccumulator;

    /// <summary>
    /// Creatures already hit by the lunge in progress, so each is hit once.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> AlreadyHit = new();

    /// <summary>
    /// Creatures already hit by the tail whip in progress, so each is hit once.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> WhipAlreadyHit = new();

    /// <summary>
    /// When the body may hurt each creature again.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> ContactReady = new();

    /// <summary>
    /// Damage taken lately, for the roar trigger.
    /// </summary>
    [ViewVariables]
    public List<(TimeSpan Time, float Amount)> RecentDamage = new();

    [ViewVariables]
    public bool WasLunging;
}
