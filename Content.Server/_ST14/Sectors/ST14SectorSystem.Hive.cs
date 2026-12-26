using System.Linq;
using System.Numerics;
using Content.Server._ST14.Caves;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Content.Shared.Spawners.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// The hive on a new sector. It lives in the caves under the mountains: a queen in each of those furthest from where the
/// troopers land, rather in one with two ways out, and around her the places where the brain bug and the larvae of the
/// round come in. The first tunnels lead from the one to the other. The troopers know that the queens sit in caves, but
/// have to find out in which
/// </summary>
public sealed partial class ST14SectorSystem
{
    private const string BugPoint = "ST14SpawnPointBug";
    private const string BrainPoint = "ST14SpawnPointBrainBug";

    /// <summary>
    /// How much nearer to the troopers a cave may lie, in tiles, if its hive cannot be shut in from one side
    /// </summary>
    private const float SecondWayOut = 40f;

    [Dependency] private ST14CaveSystem _caves = default!;
    [Dependency] private ST14TunnelSystem _tunnels = default!;

    /// <summary>
    /// The caves behind the arches of a new sector, and where tunnels between them can go. For ground from the generator
    /// they are thought out already, a mapper only sets the arches: what lies behind them comes from the seed of the sector
    /// </summary>
    private (List<ST14CavePlan> Caves, ST14TunnelNetwork Tunnels) CavesOf(EntityUid map, ST14SectorPlan? plan, string planet, int cell)
    {
        var seed = _war.GroundSeed(planet, cell);
        if (plan is { Tunnels: { } tunnels })
            return (plan.Caves, tunnels);

        var entrances = _caves.Entrances(map);
        var caves = ST14CaveGenerator.Generate(entrances, seed);
        _caves.Close(map, ST14CaveSystem.WithoutCave(entrances, caves));
        return (caves, ST14CaveGenerator.Connect(caves, seed));
    }

    /// <summary>
    /// Digs the caves of a new sector out of the level below it and puts the hive into them. By now it is settled where the
    /// troopers land
    /// </summary>
    private void SettleHive(EntityUid map, HashSet<Entity<MapGridComponent>> grids, Dictionary<int, EntityUid> levels, ST14SectorPlan? plan, string planet, int cell)
    {
        var settings = Settings;
        var homes = new List<ST14CavePlan>();
        if (levels.TryGetValue(ST14CaveSystem.Depth, out var below))
        {
            var (caves, tunnels) = CavesOf(map, plan, planet, cell);
            var landing = LandingOf(map);
            homes = caves
                .OrderByDescending(cave => (cave.Queen - landing).Length() + (cave.Entrances.Length > 1 ? SecondWayOut : 0f))
                .Take(settings.Queens)
                .ToList();

            var first = tunnels.First(homes.Select(home => caves.IndexOf(home)).ToList(), settings.LeastTunnels, settings.MostTunnels, new System.Random(_random.Next()));
            var under = ST14CaveGenerator.LayUnderground(caves, tunnels, first);
            _caves.Build(below, under);
            if (caves.Count > 0)
                _tunnels.Settle(below, under, tunnels, first);
        }

        PlaceQueens(grids, settings.Queens - homes.Count);
        if (homes.Count == 0)
            return;

        // nobody of the hive wakes up out on the sand any more
        var points = AllEntityQuery<SpawnPointComponent, TransformComponent>();
        var outside = new List<EntityUid>();
        while (points.MoveNext(out var uid, out var point, out var xform))
        {
            if (xform.MapUid == map && point.Job is { } job && ST14CharacterSide.IsBugJob(_prototype, job))
                outside.Add(uid);
        }

        foreach (var uid in outside)
        {
            Del(uid);
        }

        foreach (var home in homes)
        {
            PlaceHive(settings.Queen, home.Queen);
            PlaceHive(BrainPoint, home.Brain + new Vector2(0.5f));
            foreach (var larva in home.Larvae)
            {
                PlaceHive(BugPoint, larva + new Vector2(0.5f));
            }
        }

        // the hive may not be on this server
        void PlaceHive(string? prototype, Vector2 at)
        {
            if (prototype != null && _prototype.HasIndex<EntityPrototype>(prototype))
                SpawnAttachedTo(prototype, new EntityCoordinates(below, at));
        }
    }

    /// <summary>
    /// The middle of the places where the troopers come in
    /// </summary>
    private Vector2 LandingOf(EntityUid map)
    {
        var sum = Vector2.Zero;
        var count = 0;
        var points = AllEntityQuery<SpawnPointComponent, TransformComponent>();
        while (points.MoveNext(out _, out var point, out var xform))
        {
            if (xform.MapUid != map || point.Job is { } job && ST14CharacterSide.IsBugJob(_prototype, job))
                continue;

            sum += _transform.GetWorldPosition(xform);
            count++;
        }

        return count > 0 ? sum / count : ST14SectorGeometry.Center;
    }
}
