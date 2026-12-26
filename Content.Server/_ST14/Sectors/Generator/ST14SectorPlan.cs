using System.Numerics;
using Content.Server._ST14.Sectors.Generator.Caves;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// An entity on a tile of the sector
/// </summary>
public readonly record struct ST14PlannedEntity(string Id, Vector2i Tile)
{
    /// <summary>
    /// How far off the middle of the tile it is, for what does not have to stand on the grid
    /// </summary>
    public Vector2 Shift { get; init; }
}

/// <summary>
/// A decal, its position is its bottom left corner. The game turns it round the middle of its frame
/// </summary>
/// <param name="Turn">Quarter turns counter-clockwise</param>
public readonly record struct ST14PlannedDecal(string Id, Vector2 Position, int Layer, int Turn = 0);

/// <summary>
/// Everything the generator puts on the blank hexagon of a sector, and how good the ground came out to fight on
/// </summary>
public sealed class ST14SectorPlan
{
    public required int Seed;
    public required string Style;

    public readonly List<ST14PlannedEntity> Entities = new();
    public readonly List<ST14PlannedDecal> Decals = new();

    /// <summary>
    /// The resource points, the first is the one near the middle
    /// </summary>
    public readonly List<Vector2i> Points = new();

    /// <summary>
    /// The middles of the craters
    /// </summary>
    public readonly List<Vector2i> Craters = new();

    /// <summary>
    /// The middles of the stretches with a face of their own and what each of them is, see ST14SectorGenerator.Mood
    /// </summary>
    public readonly List<(Vector2i Middle, string Kind)> Stretches = new();

    /// <summary>
    /// The caves under the mountains, on the level below the sector
    /// </summary>
    public readonly List<ST14CavePlan> Caves = new();

    /// <summary>
    /// Where tunnels between the caves can go. Which of them are there when the battle begins, the server decides
    /// </summary>
    public ST14TunnelNetwork? Tunnels;

    /// <summary>
    /// The beds of dried up rivers, a point for every tile of the way
    /// </summary>
    public readonly List<List<Vector2>> Rivers = new();

    public int Bluffs;
    public int Hills;
    public int Ridges;
    public int Rocks;
    public int Pits;

    /// <summary>
    /// The way on foot from the landing strip of every edge to the nearest resource point and to the one in the middle,
    /// in tiles
    /// </summary>
    public readonly float[] ToNearest = new float[6];
    public readonly float[] ToMiddle = new float[6];

    /// <summary>
    /// The largest difference between two opposite edges, as a share of the way: 0 is perfectly even
    /// </summary>
    public float Unevenness;

    /// <summary>
    /// Tiles somebody could stand on but not walk to, the tops of the steep hills not counted
    /// </summary>
    public int CutOff;

    /// <summary>
    /// The furthest somebody can stand from any cover, in tiles
    /// </summary>
    public float Exposed;
}
