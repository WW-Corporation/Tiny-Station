using Robust.Shared.Serialization;

namespace Content.Shared._Tinystation.Leviathan;

/// <summary>
/// Appearance data of leviathan body parts.
/// </summary>
[Serializable, NetSerializable]
public enum LeviathanVisuals : byte
{
    /// <summary>
    /// True while the part warns of an attack it is about to make: tail segments glow before a tail whip.
    /// </summary>
    Warning,
}

[Serializable, NetSerializable]
public enum LeviathanVisualLayers : byte
{
    Base,
}
