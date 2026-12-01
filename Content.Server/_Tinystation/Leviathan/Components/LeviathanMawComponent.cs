using Content.Server._Tinystation.Leviathan.Systems;
using Content.Shared.Damage;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// The leviathan does not collide with structures: it chews through them. Everything breakable in front of the
/// head is damaged, and the head is slowed down for as long as something solid is still in the way.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanMawSystem))]
public sealed partial class LeviathanMawComponent : Component
{
    /// <summary>
    /// Radius of the area that is being chewed, tiles.
    /// </summary>
    [DataField]
    public float Radius = 2f;

    /// <summary>
    /// How far in front of the head the center of that area lies, tiles.
    /// </summary>
    [DataField]
    public float ForwardOffset = 0.8f;

    /// <summary>
    /// Anything breakable this close to the head center is destroyed outright, so the body never sits inside
    /// a structure that merely takes long to break.
    /// </summary>
    [DataField]
    public float CrushRadius = 0.9f;

    /// <summary>
    /// Seconds between two bites.
    /// </summary>
    [DataField]
    public float Interval = 0.1f;

    /// <summary>
    /// Damage dealt to every structure in the area per bite.
    /// </summary>
    [DataField(required: true)]
    public DamageSpecifier Damage = new();

    /// <summary>
    /// Multiplier of <see cref="Damage"/> while lunging.
    /// </summary>
    [DataField]
    public float LungeDamageMultiplier = 6f;

    /// <summary>
    /// Speed limit while something solid is in the way, tiles per second.
    /// </summary>
    [DataField]
    public float BurrowSpeed = 3f;

    /// <summary>
    /// The same limit during a lunge.
    /// </summary>
    [DataField]
    public float LungeBurrowSpeed = 12f;

    /// <summary>
    /// How long the head turns away after running into something it cannot break, seconds.
    /// </summary>
    [DataField]
    public float AvoidTime = 1.5f;

    /// <summary>
    /// Speed the head is held to while something it cannot break is in the way, tiles per second: slow enough
    /// to turn aside within the distance at which it notices such things.
    /// </summary>
    [DataField]
    public float AvoidSpeed = 1.5f;

    [ViewVariables]
    public float Accumulator;

    /// <summary>
    /// True while the last bite still found something solid in the way.
    /// </summary>
    [ViewVariables]
    public bool Resisted;

    /// <summary>
    /// True while something that cannot be broken at all is in the way.
    /// </summary>
    [ViewVariables]
    public bool Blocked;

    /// <summary>
    /// The way the head turns to get around what is in the way: positive is counter-clockwise.
    /// </summary>
    [ViewVariables]
    public float AvoidSign = 1f;
}
