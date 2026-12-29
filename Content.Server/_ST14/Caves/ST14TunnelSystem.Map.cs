using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Shared._ST14.Sectors;

namespace Content.Server._ST14.Caves;

/// <summary>
/// What the battle map asks about a level: its rock, the names of its caves and where the hive is digging
/// </summary>
public sealed partial class ST14TunnelSystem
{
    /// <summary>
    /// What is rock and what is open on a level. Null on one without caves, like those saved before there were any: all of
    /// it is solid rock
    /// </summary>
    public ST14TunnelGround? GroundOn(EntityUid level)
    {
        return TryComp<ST14TunnelsComponent>(level, out var tunnels) ? GroundOf((level, tunnels)) : null;
    }

    /// <summary>
    /// The caves of a level, by the names the hive hears when a tunnel is dug between them
    /// </summary>
    public ST14UndergroundCave[] CavesOn(EntityUid level)
    {
        return TryComp<ST14TunnelsComponent>(level, out var tunnels)
            ? tunnels.Caves.Select(cave => new ST14UndergroundCave(cave, WayTo(ST14SectorGeometry.Center, cave))).ToArray()
            : [];
    }

    /// <summary>
    /// The way the tunnel the hive is digging right now is still going to take, null when it is not digging
    /// </summary>
    public Vector2[]? UnfinishedOn(EntityUid level)
    {
        // the points lie a tile and a half apart, a line on a map gets by with fewer
        const int every = 3;
        if (!TryComp<ST14TunnelsComponent>(level, out var tunnels) || tunnels.Current is not { Done: false } tunnel)
            return null;

        var last = tunnel.Way.Count - 1;
        return tunnel.Way.Where((_, i) => i >= tunnel.Dug && ((i - tunnel.Dug) % every == 0 || i == last)).ToArray();
    }
}

/// <summary>
/// Rock has given way on a level somebody digs in
/// </summary>
/// <param name="Part">The tiles that may look different now, both corners belong to it</param>
[ByRefEvent]
public readonly record struct ST14RockGaveWayEvent(EntityUid Level, Box2i Part);
