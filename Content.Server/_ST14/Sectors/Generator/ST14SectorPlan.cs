using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// An entity on a tile of the sector
/// </summary>
public readonly record struct ST14PlannedEntity(string Id, Vector2i Tile);

/// <summary>
/// A decal, its position is its bottom left corner
/// </summary>
public readonly record struct ST14PlannedDecal(string Id, Vector2 Position, int Layer);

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
