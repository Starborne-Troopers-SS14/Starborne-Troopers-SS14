using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// What every sector map has in the same places: the storm along its edges, the landing strip of the troopers along one
/// edge and the side of the hive along the opposite one. Which pair of edges it is, the server draws when a sector is
/// first loaded (ST14SectorSystem.TurnSides), so whoever lays out the ground has to leave room for them at all six
/// </summary>
public static class ST14SectorLayout
{
    /// <summary>
    /// Tiles of storm along every edge
    /// </summary>
    public const int StormDepth = 4;

    /// <summary>
    /// The edges of the two sides on a map file, counted counter-clockwise from the east: the troopers on the
    /// south-west, the hive on the north-east
    /// </summary>
    public const int TrooperEdge = 4;
    public const int HiveEdge = 1;

    /// <summary>
    /// One marker of a side
    /// </summary>
    /// <param name="Inset">Tiles in from the storm</param>
    /// <param name="Along">Tiles from the middle of the edge along it</param>
    /// <param name="Room">Tiles of open ground it wants around it</param>
    public readonly record struct Marker(string Id, bool Hive, float Inset, float Along, float Room);

    public static readonly Marker[] Markers = BuildMarkers();

    private static Marker[] BuildMarkers()
    {
        const int spacing = 12;
        var markers = new List<Marker>();

        // troopers land in a strip a little way off the storm
        for (var i = -5; i <= 5; i++)
        {
            markers.Add(new Marker("ST14SpawnPointEngineer", false, 14, i * spacing, 1.8f));
            markers.Add(new Marker("SpawnPointLatejoin", false, 11, i * spacing, 1.8f));
        }

        // the hive comes from across the map; the brain bug sits further in, the queens in the depth of the hive's side
        for (var i = -5; i <= 5; i++)
        {
            markers.Add(new Marker("ST14SpawnPointBug", true, 14, i * spacing, 1.8f));
        }

        markers.Add(new Marker("ST14SpawnPointBrainBug", true, 18, 0, 3f));
        markers.Add(new Marker("ST14SectorQueenSlot", true, 24, 30, 6f));
        markers.Add(new Marker("ST14SectorQueenSlot", true, 24, -30, 6f));
        markers.Add(new Marker("ST14SectorQueenSlot", true, 38, 0, 6f));
        return markers.ToArray();
    }

    /// <summary>
    /// The point <paramref name="inset"/> tiles in from the storm of an edge, <paramref name="along"/> tiles from the
    /// middle of that edge along it
    /// </summary>
    public static Vector2 AlongEdge(int edge, float inset, float along)
    {
        var normal = ST14SectorGeometry.EdgeNormal(edge);
        var tangent = new Vector2(-normal.Y, normal.X);
        return ST14SectorGeometry.Center + normal * (ST14SectorGeometry.Apothem - StormDepth - inset) + tangent * along;
    }

    public static Vector2i Tile(Vector2 at)
    {
        return new Vector2i((int) MathF.Floor(at.X), (int) MathF.Floor(at.Y));
    }

    /// <summary>
    /// How deep the middle of a tile lies inside the hexagon, negative outside it
    /// </summary>
    public static float EdgeDepth(int x, int y)
    {
        var offset = new Vector2(x + 0.5f, y + 0.5f) - ST14SectorGeometry.Center;
        var depth = float.MaxValue;
        for (var i = 0; i < 6; i++)
        {
            depth = MathF.Min(depth, ST14SectorGeometry.Apothem - Vector2.Dot(offset, ST14SectorGeometry.EdgeNormal(i)));
        }

        return depth;
    }
}
