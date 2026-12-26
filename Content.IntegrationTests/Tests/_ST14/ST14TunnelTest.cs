#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Caves;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server._ST14.ZLevels.Layers;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The tunnels between the caves: bugs of players dig them wherever they go, the hive digs its own, and what is dug looks
/// like a level laid out that way from the beginning
/// </summary>
[TestFixture]
[TestOf(typeof(ST14TunnelSystem))]
public sealed class ST14TunnelTest : GameTest
{
    private static readonly Vector2i[] TwoCaves = [new(120, 120), new(200, 140)];

    /// <summary>
    /// A level under an empty sector with caves behind some arches. Nothing between them is dug yet
    /// </summary>
    private async Task<(EntityUid Map, EntityUid Below, ST14UndergroundPlan Plan)> MakeLevel(params Vector2i[] arches)
    {
        var server = Pair.Server;
        var (plan, network) = await Task.Run(() =>
        {
            var caves = ST14CaveGenerator.Generate(arches, 5);
            return (new ST14UndergroundPlan(caves), ST14CaveGenerator.Connect(caves, 5));
        });

        EntityUid map = default, below = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(plan.Caves, Has.Count.EqualTo(arches.Length));
            Assert.That(network.Routes, Has.Count.EqualTo(arches.Length - 1));
            map = server.System<SharedMapSystem>().CreateMap(out var id, runMapInit: false);
            server.System<ST14SectorGeneratorSystem>().BuildBlank(map);
            server.System<SharedMapSystem>().InitializeMap(id);
            below = server.System<ST14ZLayerSystem>().EnsureLayers(map, "ST14PlanetSector")[ST14CaveSystem.Depth];
            server.System<ST14CaveSystem>().Build(below, plan);
            server.System<ST14TunnelSystem>().Settle(below, plan, network, []);
        });

        return (map, below, plan);
    }

    /// <summary>
    /// What stands on the level now
    /// </summary>
    private (Dictionary<Vector2i, string> Floor, List<ST14PlannedEntity> Things) Look(EntityUid level)
    {
        var server = Pair.Server;
        var tiles = server.ResolveDependency<ITileDefinitionManager>();
        var floor = new Dictionary<Vector2i, string>();
        var all = server.System<SharedMapSystem>().GetAllTilesEnumerator(level, server.EntMan.GetComponent<MapGridComponent>(level));
        while (all.MoveNext(out var tile))
        {
            var id = tiles[tile.Value.Tile.TypeId].ID;
            if (id != ST14CaveSystem.SolidRock.Id)
                floor[tile.Value.GridIndices] = id;
        }

        var things = new List<ST14PlannedEntity>();
        var children = server.EntMan.GetComponent<TransformComponent>(level).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (server.EntMan.GetComponent<MetaDataComponent>(child).EntityPrototype?.ID is not { } id || !id.StartsWith(ST14CaveSystem.Pieces))
                continue;

            var at = server.EntMan.GetComponent<TransformComponent>(child).LocalPosition;
            var on = ST14SectorLayout.Tile(at);
            things.Add(new ST14PlannedEntity(id, on) { Shift = at - (Vector2) on - new Vector2(0.5f) });
        }

        return (floor, things);
    }

    /// <summary>
    /// Every tile of rock beside open ground has exactly one piece of wall, and there is none in the open
    /// </summary>
    private void CheckWalls(EntityUid level, int wall)
    {
        var (floor, things) = Look(level);
        var ground = ST14TunnelGround.Read(5, wall, floor.Select(f => (f.Key, f.Value)), things);
        var walls = things.Where(t => t.Id.StartsWith("ST14CaveWall")).ToLookup(t => t.Tile);
        var wrong = new List<string>();
        foreach (var tile in floor.Keys)
        {
            if (!ground.IsRock(tile) && walls[tile].Any())
                wrong.Add($"{tile}: {walls[tile].First().Id} stands in the open");

            foreach (var step in new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right })
            {
                if (!ground.IsRock(tile) && ground.IsRock(tile + step) && walls[tile + step].Count() != 1)
                    wrong.Add($"{tile + step}: {walls[tile + step].Count()} pieces of wall");
            }
        }

        Assert.That(wrong, Is.Empty);
    }

    /// <summary>
    /// A bug that is set to dig goes wherever its player steers it, through the rock. What it leaves behind is a tunnel with
    /// walls and a floor, a trooper can follow it, and it turns out useful to the hive. Without digging the rock stops it
    /// </summary>
    [Test]
    public async Task BugDigsWhereItGoesTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var transform = server.System<SharedTransformSystem>();
        var (map, below, plan) = await MakeLevel(TwoCaves);
        EntityUid bug = default;
        var start = Vector2.Zero;
        await server.WaitAssertion(() =>
        {
            // a place under the eastern wall of a cave with nothing but rock behind it, as far as the bug will get
            var ground = plan.Read(5);
            start = plan.Floor.Keys
                .Where(t => Enumerable.Range(-1, 3).All(y => ground.IsFloor(t + new Vector2i(0, y)) && ground.IsFloor(t + new Vector2i(-1, y))) &&
                            Enumerable.Range(2, 22).All(x => Enumerable.Range(-9, 24).All(y => ground.IsRock(t + new Vector2i(x, y)))))
                .OrderBy(t => t.Y).ThenBy(t => t.X)
                .Select(t => (Vector2) t + new Vector2(0.5f))
                .First();
            bug = entMan.SpawnAttachedTo("ST14MobBugWarrior", new EntityCoordinates(below, start));
        });

        // the rock is in its way
        await Go(MoveButtons.Right, 4);
        await server.WaitAssertion(() =>
        {
            Assert.That(At(bug).X - start.X, Is.LessThan(2.5f), "The rock does not stop a bug that is not digging.");
            Assert.That(entMan.GetComponent<ST14TunnelDiggerComponent>(bug).ActionEntity, Is.Not.Null, "The bug has no action to dig with.");
        });

        await Press();
        await Go(MoveButtons.Right, 16);
        var turn = At(bug);
        await server.WaitAssertion(() =>
        {
            Assert.That(turn.X - start.X, Is.InRange(6f, 20f), "The bug does not get on through the rock.");
            CheckWalls(below, plan.Wall);
        });

        await Go(MoveButtons.Up, 12);
        await server.WaitAssertion(() =>
        {
            Assert.That(At(bug).Y - turn.Y, Is.GreaterThan(4f), "The bug does not turn in the rock.");
            CheckWalls(below, plan.Wall);
            Assert.That(entMan.GetComponent<ST14HiveMemberComponent>(bug).EvolutionPoints, Is.GreaterThan(3f), "Nobody thanks the bug for its tunnel.");

            // on foot from the arch of the cave to where the bug is now
            var (floor, things) = Look(below);
            var seen = new ST14CaveWalker(things, floor.ContainsKey).WalkFrom(plan.Caves[0].Entrances[0] + new Vector2(2f, 1f), ST14CaveWalker.Trooper, out var outside);
            var other = new ST14CaveWalker(things, floor.ContainsKey).WalkFrom(plan.Caves[1].Entrances[0] + new Vector2(2f, 1f), ST14CaveWalker.Trooper, out _);
            Assert.That(outside, Is.Null, "The walls of the tunnel have a gap.");
            Assert.That(ST14CaveWalker.Reaches(seen, At(bug), 1f) || ST14CaveWalker.Reaches(other, At(bug), 1f), "A trooper cannot follow the bug.");
        });

        // a rock lying in a cave is cleared away, even when it is only in the way of a shoulder
        EntityUid? rock = null;
        await server.WaitAssertion(() =>
        {
            var ground = plan.Read(5);
            foreach (var thing in plan.Entities.Where(e => e.Id.StartsWith("ST14CaveBoulder")))
            {
                var solid = ST14SectorShapes.Get(thing.Id).Solid;
                var corner = thing.Tile + thing.Shift + new Vector2(solid.X, solid.Y) / ST14SectorShapes.CellsPerTile;
                var from = corner + new Vector2(-0.9f, 0.45f - 0.6f);
                if (!Enumerable.Range(-2, 4).All(x => Enumerable.Range(-1, 3).All(y => ground.IsFloor(ST14SectorLayout.Tile(from + new Vector2(x, y))))) ||
                    plan.Entities.Any(e => e != thing && !e.Id.StartsWith("ST14CaveWall") && ST14SectorShapes.All.Any(s => s.Id == e.Id && s.Solid.Cells.Length > 0) && ((Vector2) e.Tile - from).Length() < 4f))
                {
                    continue;
                }

                rock = entMan.EntityQuery<MetaDataComponent>().First(m => m.EntityPrototype?.ID == thing.Id && (At(m.Owner) - (Vector2) thing.Tile - new Vector2(0.5f) - thing.Shift).Length() < 0.1f && entMan.GetComponent<TransformComponent>(m.Owner).MapUid == below).Owner;
                transform.SetCoordinates(bug, new EntityCoordinates(below, from));
                break;
            }

            Assert.That(rock, Is.Not.Null, "There is no rock lying free in these caves.");
        });
        await Go(MoveButtons.Right, 5);
        await server.WaitAssertion(() => Assert.That(entMan.EntityExists(rock), Is.False, "The rock at its shoulder holds the bug up."));

        // up on the surface there is nothing to dig
        await Press();
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<ST14TunnelDiggerComponent>(bug).Digging, Is.False);
            transform.SetCoordinates(bug, new EntityCoordinates(map, start));
        });
        await Press();
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<ST14TunnelDiggerComponent>(bug).Digging, Is.False, "The bug digs on the surface.");
            entMan.DeleteEntity(map);
        });
        return;

        Vector2 At(EntityUid uid)
        {
            return transform.GetWorldPosition(uid);
        }

        async Task Press()
        {
            await server.WaitPost(() => entMan.EventBus.RaiseLocalEvent(bug, new ST14BugDigActionEvent { Performer = bug }));
        }

        async Task Go(MoveButtons way, int seconds)
        {
            await server.WaitPost(() => entMan.GetComponent<InputMoverComponent>(bug).HeldMoveButtons = way);
            await server.WaitRunTicks(seconds * 30);
            await server.WaitPost(() => entMan.GetComponent<InputMoverComponent>(bug).HeldMoveButtons = MoveButtons.None);
        }
    }

    /// <summary>
    /// While a queen lives, workers come up out of the ground and dig from her cave to the next one until the two are
    /// joined. They bite whoever comes too near, and after a while there comes another for a dead one
    /// </summary>
    [Test]
    public async Task HiveDigsByItselfTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var mobs = server.System<MobStateSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var transform = server.System<SharedTransformSystem>();
        var (map, below, plan) = await MakeLevel(TwoCaves);
        var tunnels = entMan.GetComponent<ST14TunnelsComponent>(below);
        var tunnel = tunnels.Tunnels.Single();
        EntityUid queen = default, trooper = default;
        await server.WaitPost(() => tunnels.Next = timing.CurTime);
        await server.WaitRunTicks(90);
        await server.WaitAssertion(() =>
        {
            Assert.That(Workers(), Is.Empty, "Workers dig for a hive without a queen.");

            // the tunnel is thought out from the other cave
            queen = entMan.SpawnAttachedTo("ST14MobBugQueen", new EntityCoordinates(below, plan.Caves[tunnel.To].Queen));
            tunnels.Next = timing.CurTime;
        });

        await server.WaitRunTicks(8 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(Workers(), Has.Count.EqualTo(2), "The workers did not come up.");
            Assert.That((plan.Caves[tunnel.From].Queen - entMan.GetComponent<TransformComponent>(queen).LocalPosition).Length(), Is.LessThan(1f), "They begin at the wrong end.");
        });

        await server.WaitRunTicks(24 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(tunnel.Dug, Is.InRange(2, 12), "The workers do not get on.");
            foreach (var worker in Workers())
            {
                Assert.That((At(worker) - tunnel.Way[tunnel.Dug]).Length(), Is.LessThan(3.5f), "A worker stays behind.");
            }

            CheckWalls(below, plan.Wall);

            // somebody comes up the tunnel behind them
            var along = Vector2.Normalize(tunnel.Way[tunnel.Dug] - tunnel.Way[tunnel.Dug - 1]);
            trooper = entMan.SpawnAttachedTo("MobHuman", new EntityCoordinates(below, tunnel.Way[tunnel.Dug] - along * 0.5f));
        });

        await server.WaitRunTicks(4 * 30);
        await server.WaitAssertion(() =>
        {
            // a bug gets a little something for every wound it deals
            Assert.That(Workers().Sum(w => entMan.GetComponent<ST14HiveMemberComponent>(w).EvolutionPoints), Is.GreaterThan(1f), "The workers do not bite.");
            entMan.DeleteEntity(trooper);
            mobs.ChangeMobState(Workers()[0], MobState.Dead);
            Assert.That(Workers(), Has.Count.EqualTo(1));
        });

        await server.WaitRunTicks(2 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(Workers(), Has.Count.EqualTo(1), "Another worker comes at once, killing them is of no use.");
            tunnels.Next = timing.CurTime;
        });

        await server.WaitRunTicks(3 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(Workers(), Has.Count.EqualTo(2), "Nobody comes for a dead worker.");

            // nearly there
            var system = server.System<ST14TunnelSystem>();
            for (var left = tunnel.Way.Count; left > 0 && (tunnel.Way[tunnel.Dug] - plan.Caves[tunnel.To].Queen).Length() > 24f && !tunnel.Done; left--)
            {
                var before = tunnel.Dug;
                system.DigOn((below, tunnels), tunnel);
                Assert.That(tunnel.Dug, Is.GreaterThan(before), "The hive digs at the same place again and again.");
            }

            Assert.That(tunnel.Done, Is.False);
            foreach (var worker in Workers())
            {
                transform.SetCoordinates(worker, new EntityCoordinates(below, tunnel.Way[tunnel.Dug]));
            }
        });

        for (var i = 0; i < 16 && !tunnel.Done; i++)
        {
            await server.WaitRunTicks(5 * 30);
        }

        await server.WaitRunTicks(4 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(tunnel.Done, "The tunnel is not finished.");
            Assert.That(Workers(), Is.Empty, "The workers did not go back into the ground.");
            CheckWalls(below, plan.Wall);

            var (floor, things) = Look(below);
            var seen = new ST14CaveWalker(things, floor.ContainsKey).WalkFrom(plan.Caves[0].Queen, ST14CaveWalker.BrainBug, out var outside);
            Assert.That(outside, Is.Null, "The walls of the tunnel have a gap.");
            Assert.That(ST14CaveWalker.Reaches(seen, plan.Caves[1].Queen, 4f), "The brain bug does not get from one hive to the other.");
            entMan.DeleteEntity(map);
        });
        return;

        List<EntityUid> Workers()
        {
            return WorkersOn(below);
        }

        Vector2 At(EntityUid uid)
        {
            return transform.GetWorldPosition(uid);
        }
    }

    /// <summary>
    /// Troopers who kill the queen stop the digging for good: the workers go back into the ground, and no other comes
    /// </summary>
    [Test]
    public async Task NobodyDigsWithoutQueenTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        var (map, below, plan) = await MakeLevel(TwoCaves);
        var tunnels = entMan.GetComponent<ST14TunnelsComponent>(below);
        EntityUid queen = default;
        await server.WaitPost(() =>
        {
            queen = entMan.SpawnAttachedTo("ST14MobBugQueen", new EntityCoordinates(below, plan.Caves[0].Queen));
            tunnels.Next = timing.CurTime;
        });

        await server.WaitRunTicks(6 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(WorkersOn(below), Has.Count.EqualTo(2), "The workers did not come up.");
            server.System<MobStateSystem>().ChangeMobState(queen, MobState.Dead);
        });

        await server.WaitRunTicks(6 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(WorkersOn(below), Is.Empty, "The workers dig on without a queen.");
            tunnels.Next = timing.CurTime;
        });

        await server.WaitRunTicks(5 * 30);
        await server.WaitAssertion(() =>
        {
            Assert.That(WorkersOn(below), Is.Empty, "Workers come up without a queen.");
            entMan.DeleteEntity(map);
        });
    }

    private List<EntityUid> WorkersOn(EntityUid level)
    {
        var entMan = Pair.Server.EntMan;
        var mobs = Pair.Server.System<MobStateSystem>();
        var found = new List<EntityUid>();
        var query = entMan.EntityQueryEnumerator<ST14TunnelWorkerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid == level && mobs.IsAlive(uid))
                found.Add(uid);
        }

        return found;
    }
}
