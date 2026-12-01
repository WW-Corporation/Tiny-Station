using Content.Server._Tinystation.Leviathan.Systems;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// A body segment of a leviathan. It has no life of its own: its place is set by the head's trail and the
/// damage it takes is passed on to the head.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanBodySystem))]
public sealed partial class LeviathanSegmentComponent : Component
{
    /// <summary>
    /// The head this segment belongs to.
    /// </summary>
    [ViewVariables]
    public EntityUid Head;

    /// <summary>
    /// Position in the body, 0 is right behind the head.
    /// </summary>
    [ViewVariables]
    public int Index;
}
