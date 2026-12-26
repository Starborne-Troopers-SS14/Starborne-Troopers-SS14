using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// The floor of a tile: a tile definition and which of its variants
/// </summary>
public readonly record struct ST14PlannedFloor(string Tile, byte Variant);

/// <summary>
/// A cave under the mountains. Everything in it lies on the level under the ground, in the tiles of the sector map: the
/// level below lines up with the one above, so a way in is on the very tile its arch stands on up there
/// </summary>
public sealed class ST14CavePlan
{
    /// <summary>
    /// The tiles its arches stand on, up in the faces of the mountains: one or two
    /// </summary>
    public required Vector2i[] Entrances;

    /// <summary>
    /// How high its walls are drawn, in tiles
    /// </summary>
    public required int Wall;

    /// <summary>
    /// Every tile that is not solid rock
    /// </summary>
    public readonly Dictionary<Vector2i, ST14PlannedFloor> Floor = new();

    public readonly List<ST14PlannedEntity> Entities = new();
    public readonly List<ST14PlannedDecal> Decals = new();

    /// <summary>
    /// Where the queen sits: the middle of her, deep in the cave
    /// </summary>
    public Vector2 Queen;

    /// <summary>
    /// Free tiles near her: for the brain bug and for the larvae the round starts with
    /// </summary>
    public Vector2i Brain;
    public readonly List<Vector2i> Larvae = new();

    /// <summary>
    /// Tiles somebody can walk on, and how far it is from the nearest way in to the queen on foot
    /// </summary>
    public int Room;
    public float WayToQueen;
}
