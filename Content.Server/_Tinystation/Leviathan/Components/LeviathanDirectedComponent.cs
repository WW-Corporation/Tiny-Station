using Content.Server._Tinystation.Leviathan.Systems;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// Marks the one leviathan that <see cref="LeviathanDirectorSystem"/> brought into the round and keeps count of.
/// A leviathan spawned by hand lacks it and is left to itself.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanDirectorSystem))]
public sealed partial class LeviathanDirectedComponent : Component;
