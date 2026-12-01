using System.Numerics;
using Content.Server._Tinystation.Leviathan.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Tinystation.Leviathan.Components;

/// <summary>
/// The segmented body that follows the head along the exact path the head has travelled.
/// </summary>
[RegisterComponent, Access(typeof(LeviathanBodySystem))]
public sealed partial class LeviathanBodyComponent : Component
{
    [DataField]
    public int SegmentCount = 30;

    [DataField(required: true)]
    public EntProtoId SegmentPrototype;

    /// <summary>
    /// Distance along the path between neighbouring segments, tiles.
    /// </summary>
    [DataField]
    public float Spacing = 0.8f;

    /// <summary>
    /// Distance along the path between the head and the first segment, tiles.
    /// </summary>
    [DataField]
    public float HeadSpacing = 1.2f;

    /// <summary>
    /// The head position is recorded every time it moves this far, tiles.
    /// </summary>
    [DataField]
    public float TrailStep = 0.1f;

    /// <summary>
    /// A head jump longer than this within one tick is a teleport: the body is laid out anew behind the head.
    /// </summary>
    [DataField]
    public float TeleportDistance = 4f;

    /// <summary>
    /// Sideways sway of the tail tip, tiles. Grows linearly from the head to the tail.
    /// </summary>
    [DataField]
    public float WaveAmplitude = 0.35f;

    /// <summary>
    /// Sway frequency, radians per second.
    /// </summary>
    [DataField]
    public float WaveFrequency = 1.6f;

    /// <summary>
    /// Phase shift of the sway between neighbouring segments, radians.
    /// </summary>
    [DataField]
    public float WavePhaseStep = 0.45f;

    /// <summary>
    /// The sway is at full strength up to this head speed and fades above it.
    /// </summary>
    [DataField]
    public float WaveFullSpeed = 4f;

    /// <summary>
    /// At and above this head speed only <see cref="WaveMinScale"/> of the sway is left: a lunging body is straight.
    /// </summary>
    [DataField]
    public float WaveFadeSpeed = 14f;

    [DataField]
    public float WaveMinScale = 0.1f;

    [ViewVariables]
    public List<EntityUid> Segments = new();

    public LeviathanTrail Trail = new();

    [ViewVariables]
    public Vector2 LastHeadPosition;

    [ViewVariables]
    public MapId LastMap = MapId.Nullspace;

    [ViewVariables]
    public float WaveTime;

    /// <summary>
    /// Share of the body, counted from the tail tip, that takes part in a tail whip.
    /// </summary>
    [DataField]
    public float WhipBodyShare = 0.4f;

    /// <summary>
    /// Seconds left of the current tail whip, 0 when the tail is not swinging.
    /// </summary>
    [ViewVariables]
    public float WhipRemaining;

    /// <summary>
    /// Total length of the current tail whip, seconds.
    /// </summary>
    [ViewVariables]
    public float WhipDuration;

    /// <summary>
    /// How far the tail tip swings out at the peak of the whip, tiles. The sign picks the side.
    /// </summary>
    [ViewVariables]
    public float WhipAmplitude;

    /// <summary>
    /// Path length covered by the body, from the head to the last segment.
    /// </summary>
    public float Length => HeadSpacing + Spacing * Math.Max(SegmentCount - 1, 0);
}
