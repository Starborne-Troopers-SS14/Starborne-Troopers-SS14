using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Everything on the level under a sector before it is built: its caves, and what of the tunnels between them has been dug
/// </summary>
public sealed class ST14UndergroundPlan
{
    public readonly IReadOnlyList<ST14CavePlan> Caves;

    /// <summary>
    /// How high the walls are drawn, in tiles
    /// </summary>
    public readonly int Wall;

    public readonly Dictionary<Vector2i, ST14PlannedFloor> Floor = new();
    public readonly List<ST14PlannedEntity> Entities = new();
    public readonly List<ST14PlannedDecal> Decals = new();

    public ST14UndergroundPlan(IReadOnlyList<ST14CavePlan> caves)
    {
        Caves = caves;
        Wall = caves.Count > 0 ? caves[0].Wall : 0;
        foreach (var cave in caves)
        {
            foreach (var (tile, floor) in cave.Floor)
            {
                Floor[tile] = floor;
            }

            Entities.AddRange(cave.Entities);
            Decals.AddRange(cave.Decals);

            // the way back up in the place of every arch
            Entities.AddRange(cave.Entrances.Select(e => new ST14PlannedEntity(ST14TunnelGround.Exit, e)));
        }
    }

    public ST14TunnelGround Read(int seed)
    {
        return ST14TunnelGround.Read(seed, Wall, Floor.Select(f => (f.Key, f.Value.Tile)), Entities);
    }

    /// <summary>
    /// Takes in what changed when a stretch of a tunnel was dug
    /// </summary>
    public void Take(ST14DugOut dug)
    {
        foreach (var (tile, floor) in dug.Floor)
        {
            Floor[tile] = floor;
        }

        Entities.RemoveAll(e => dug.WallsGone.Contains(e.Tile) && e.Id.StartsWith(ST14CaveGenerator.WallPiece, StringComparison.Ordinal) || dug.ThingsGone.Contains(e));
        Entities.AddRange(dug.Walls);
        Entities.AddRange(dug.Things);
        foreach (var decal in dug.DecalsGone)
        {
            Decals.Remove(decal);
        }

        Decals.AddRange(dug.Decals);
    }
}
