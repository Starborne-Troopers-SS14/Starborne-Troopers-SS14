using System.Numerics;

namespace Content.Shared._ST14.Caves;

/// <summary>
/// A way between the surface and a cave under it: the arch in the face of a mountain, and the way out on the same tile of
/// the level below. Whoever walks far enough into it is on the other level, at the same place, and walks on
/// </summary>
[RegisterComponent]
public sealed partial class ST14CavePassageComponent : Component
{
    /// <summary>
    /// Levels up or down: -1 into the cave, 1 out of it
    /// </summary>
    [DataField(required: true)]
    public int Levels;

    /// <summary>
    /// The part of the way, in tiles from the middle of the entity, where the other level begins. The areas of the two
    /// ends lie apart, so nobody is thrown back and forth between them
    /// </summary>
    [DataField(required: true)]
    public Box2 Area;

    /// <summary>
    /// Whether the light of day falls into the cave here right now, nothing until somebody looked. The server's alone
    /// </summary>
    [ViewVariables]
    public bool? Daylight;
}

/// <summary>
/// Raised on whoever went through a passage, on the client only for its own player
/// </summary>
[ByRefEvent]
public readonly record struct ST14CavePassedEvent(int Levels);
