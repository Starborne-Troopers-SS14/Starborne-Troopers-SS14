#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Lobby;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Caves;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server._ST14.ZLevels.Layers;
using Content.Server.Decals;
using Content.Server.GameTicking;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Content.Shared.CCVar;
using Content.Shared.Decals;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Spawners.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The caves under the mountains: how they come out, the way in and out, and the hive waking up in them
/// </summary>
[TestFixture]
[TestOf(typeof(ST14CaveGenerator))]
public sealed class ST14CaveTest : GameTest
{
    private const int PerTile = ST14SectorShapes.CellsPerTile;
    private const string Dark = "ST14CaveChasmDark";

    /// <summary>
    /// Every style has room for all of its caves. Each of them is closed off by its walls all round, lies inside the
    /// sector and off the others, its ways are free, and the queen and everybody who wakes up beside her can walk out.
    /// Most have a second way out, and some a chasm one can walk round
    /// </summary>
    [Test]
    public async Task CavesAreSoundTest()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var styles = new List<ST14SectorStylePrototype>();
        await server.WaitPost(() => styles.AddRange(protoMan.EnumeratePrototypes<ST14SectorStylePrototype>()));

        var plans = await Task.WhenAll(styles.Select((style, i) => Task.Run(() => ST14SectorGenerator.Generate(style, 20 + i))));
        Assert.Multiple(() =>
        {
            foreach (var plan in plans)
            {
                var name = $"{plan.Style}, seed {plan.Seed}";
                Assert.That(plan.Caves, Has.Count.EqualTo(styles.Single(s => s.ID == plan.Style).Caves), $"{name}: caves.");
                Assert.That(plan.Entities.Where(e => e.Id == ST14SectorGenerator.CaveEntrance).Select(e => e.Tile), Is.EquivalentTo(plan.Caves.SelectMany(c => c.Entrances)),
                    $"{name}: the arches do not stand where the caves begin.");

                var dug = new HashSet<Vector2i>();
                foreach (var cave in plan.Caves)
                {
                    var here = $"{name}, cave at {string.Join(" and ", cave.Entrances)}";
                    Assert.That(cave.Floor.Keys.Where(t => !dug.Add(t)), Is.Empty, $"{here} runs into another one.");
                    Assert.That(cave.Floor.Keys.Min(t => ST14SectorLayout.EdgeDepth(t.X, t.Y)), Is.GreaterThan(ST14SectorLayout.StormDepth + 1), $"{here} runs into the storm.");
                    Assert.That(cave.Room, Is.InRange(250, 2200), $"{here}: its size.");
                    Assert.That(cave.WayToQueen, Is.InRange(15f, 160f), $"{here}: the way to the queen.");
                    Assert.That(cave.Larvae, Has.Count.GreaterThanOrEqualTo(5), $"{here}: places for larvae.");
                    CheckCave(cave, here);
                }

                CheckTunnels(plan, name);
            }

            var caves = plans.SelectMany(p => p.Caves).ToList();
            Assert.That(caves.Count(c => c.Entrances.Length > 1), Is.GreaterThan(caves.Count * 2 / 3), "Most caves are dead ends.");
            Assert.That(caves.Count(c => c.Entities.Any(e => e.Id == Dark)), Is.InRange(caves.Count / 4, caves.Count - 1), "How many caves have a chasm.");

            foreach (var id in caves.SelectMany(c => c.Entities).Select(e => e.Id).Distinct())
            {
                Assert.That(protoMan.HasIndex<EntityPrototype>(id), $"There is no entity {id}.");
            }

            foreach (var id in caves.SelectMany(c => c.Decals).Select(d => d.Id).Distinct())
            {
                Assert.That(protoMan.HasIndex<DecalPrototype>(id), $"There is no decal {id}.");
            }

            foreach (var group in caves.SelectMany(c => c.Floor.Values).GroupBy(f => f.Tile))
            {
                Assert.That(protoMan.TryIndex<ContentTileDefinition>(group.Key, out var tile), $"There is no floor {group.Key}.");
                Assert.That(group.Max(f => f.Variant), Is.LessThan(tile!.Variants), $"{group.Key} has not that many variants.");
            }
        });
    }

    private static void CheckCave(ST14CavePlan cave, string name)
    {
        // from the way in, wherever somebody a tile wide fits through, bit by bit: never out of the cave
        var walker = new ST14CaveWalker(cave.Entities, cave.Floor.ContainsKey);
        var seen = walker.WalkFrom(cave.Entrances[0] + new Vector2(2f, 1f), ST14CaveWalker.Trooper, out var outside);
        Assert.That(outside, Is.Null, $"{name}: the walls have a gap.");
        foreach (var entrance in cave.Entrances)
        {
            Assert.That(ST14CaveWalker.Reaches(seen, entrance + new Vector2(2f, 1f), 0.1f), $"{name}: nobody gets to the way out at {entrance}.");
        }

        foreach (var (who, tile) in cave.Larvae.Select(l => ("a larva", l)).Append(("the brain bug", cave.Brain)))
        {
            Assert.That(ST14CaveWalker.Reaches(seen, tile + new Vector2(0.5f), 0.8f), $"{name}: {who} at {tile} is shut in.");
        }

        // nobody wakes up with a foot over the edge
        foreach (var dark in cave.Entities.Where(e => e.Id == Dark))
        {
            Assert.That(cave.Larvae.Append(cave.Brain).Where(t => (t - dark.Tile).LengthSquared < 9), Is.Empty, $"{name}: a place beside the chasm.");
        }

        // the queen lies on free ground, three tiles across
        var under = walker.Solid.Where(c => MathF.Abs((c.X + 0.5f) / PerTile - cave.Queen.X) < 1.6f && MathF.Abs((c.Y + 0.5f) / PerTile - cave.Queen.Y + 0.25f) < 1.5f);
        Assert.That(under, Is.Empty, $"{name}: something stands where the queen sits.");
    }

    /// <summary>
    /// The tunnels of a sector, all of them dug: from any arch a trooper gets to every queen and out of every other arch,
    /// and even the brain bug fits through. One or two of them are there from the beginning, and lead from hive to hive
    /// </summary>
    private static void CheckTunnels(ST14SectorPlan plan, string name)
    {
        var tunnels = plan.Tunnels!;
        Assert.That(tunnels.Routes, Has.Count.InRange(plan.Caves.Count - 1, plan.Caves.Count + 1), $"{name}: tunnels.");

        var under = ST14CaveGenerator.LayUnderground(plan.Caves, tunnels, tunnels.Routes);
        var walker = new ST14CaveWalker(under.Entities, under.Floor.ContainsKey);
        var trooper = walker.WalkFrom(plan.Caves[0].Entrances[0] + new Vector2(2f, 1f), ST14CaveWalker.Trooper, out var outside);
        var bug = walker.WalkFrom(plan.Caves[0].Queen, ST14CaveWalker.BrainBug, out _);
        Assert.That(outside, Is.Null, $"{name}: the walls of the tunnels have a gap.");
        foreach (var cave in plan.Caves)
        {
            Assert.That(ST14CaveWalker.Reaches(trooper, cave.Queen, 4f), $"{name}: no trooper gets through the tunnels to the queen at {cave.Queen}.");
            Assert.That(ST14CaveWalker.Reaches(bug, cave.Queen, 4f), $"{name}: the brain bug does not get through the tunnels to the queen at {cave.Queen}.");
            foreach (var entrance in cave.Entrances)
            {
                Assert.That(ST14CaveWalker.Reaches(trooper, entrance + new Vector2(2f, 1f), 0.1f), $"{name}: no trooper gets out at {entrance}.");
            }
        }

        for (var a = 0; a < plan.Caves.Count; a++)
        {
            for (var b = 0; b < plan.Caves.Count; b++)
            {
                if (a == b)
                    continue;

                var first = tunnels.First(new[] { a, b }, 1, 2, new System.Random(a * 7 + b));
                Assert.That(first, Has.Count.InRange(1, 2).And.Unique, $"{name}: the first tunnels of the hives in {a} and {b}.");
                Assert.That(first.Any(r => r.From == a || r.To == a), $"{name}: no tunnel out of the hive in {a}.");
                if (tunnels.Routes.Any(r => r.From == a && r.To == b))
                    Assert.That(first.Any(r => r.From == a && r.To == b || first.Count > 1), $"{name}: the hives in {a} and {b} are not joined.");
            }
        }
    }

    /// <summary>
    /// The same arches and seed give the same caves, whatever the map they stand on. One that has no room gets none, two
    /// near each other lead into the same
    /// </summary>
    [Test]
    public async Task CavesFollowTheArchesTest()
    {
        var arches = new[] { new Vector2i(170, 90), new Vector2i(90, 150), new Vector2i(250, 160) };
        var pair = new[] { new Vector2i(150, 120), new Vector2i(186, 128) };
        var (first, again, other, none, both) = await Task.Run(() => (ST14CaveGenerator.Generate(arches, 5), ST14CaveGenerator.Generate(arches, 5),
            ST14CaveGenerator.Generate(arches, 6), ST14CaveGenerator.Generate(new[] { new Vector2i(173, 332) }, 5), ST14CaveGenerator.Generate(pair, 5)));

        Assert.Multiple(() =>
        {
            Assert.That(first.Select(c => c.Entrances.Single()), Is.EqualTo(arches));
            Assert.That(both.Select(c => c.Entrances), Is.EqualTo(new[] { pair }), "Two arches side by side do not lead into one cave.");
            Assert.That(again.SelectMany(c => c.Entities), Is.EqualTo(first.SelectMany(c => c.Entities)), "The same seed dug other caves.");
            Assert.That(again.SelectMany(c => c.Floor), Is.EquivalentTo(first.SelectMany(c => c.Floor)), "The same seed laid another floor.");
            Assert.That(other.SelectMany(c => c.Entities), Is.Not.EqualTo(first.SelectMany(c => c.Entities)), "Two seeds dug the same caves.");
            Assert.That(none, Is.Empty, "There is a cave under the storm.");
        });
    }

    /// <summary>
    /// An arch with no room for a cave behind it is closed: nobody walks into solid rock. The others stay open
    /// </summary>
    [Test]
    public async Task ArchWithoutCaveIsClosedTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var maps = server.System<SharedMapSystem>();
        await server.WaitAssertion(() =>
        {
            var map = maps.CreateMap(out _, runMapInit: false);
            var ground = server.System<ST14SectorGeneratorSystem>().BuildBlank(map);
            var arches = new[] { new Vector2i(170, 90), new Vector2i(173, 332) };
            foreach (var arch in arches)
            {
                entMan.SpawnAttachedTo("ST14CaveEntrance", new EntityCoordinates(ground, arch + new Vector2(0.5f)));
            }

            var system = server.System<ST14CaveSystem>();
            var caves = ST14CaveGenerator.Generate(system.Entrances(map), 5);
            var shut = ST14CaveSystem.WithoutCave(arches, caves);
            Assert.That(shut, Is.EqualTo(new[] { arches[1] }));
            system.Close(map, shut);
            Assert.That(system.Entrances(map), Is.EqualTo(new[] { arches[0] }), "The arch without a cave still leads into the ground.");
            entMan.DeleteEntity(map);
        });
    }

    /// <summary>
    /// Whoever walks into the arch walks on in the cave at the same place, and comes out of the arch again. What is
    /// dragged along comes too, a ghost flies by
    /// </summary>
    [Test]
    public async Task WalkInAndOutTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var maps = server.System<SharedMapSystem>();
        var transform = server.System<SharedTransformSystem>();
        var physics = server.System<SharedPhysicsSystem>();
        var arch = new Vector2i(170, 90);
        var caves = await Task.Run(() => ST14CaveGenerator.Generate(new[] { arch }, 5));
        Assert.That(caves, Has.Count.EqualTo(1));

        EntityUid map = default, below = default, walker = default, dragged = default, ghost = default;
        await server.WaitAssertion(() =>
        {
            map = maps.CreateMap(out var id, runMapInit: false);
            var ground = server.System<ST14SectorGeneratorSystem>().BuildBlank(map);
            entMan.SpawnAttachedTo("ST14CaveEntrance", new EntityCoordinates(ground, arch + new Vector2(0.5f)));
            maps.InitializeMap(id);
            var levels = server.System<ST14ZLayerSystem>().EnsureLayers(map, "ST14PlanetSector");
            below = levels[ST14CaveSystem.Depth];

            var system = server.System<ST14CaveSystem>();
            Assert.That(system.Entrances(map), Is.EqualTo(new[] { arch }), "The arch is not found.");
            system.Build(below, new ST14UndergroundPlan(caves));

            var before = new EntityCoordinates(ground, arch + new Vector2(2f, -1f));
            walker = entMan.SpawnAttachedTo("ST14MobBugWarrior", before);
            dragged = entMan.SpawnAttachedTo("MobHuman", before.Offset(new Vector2(0f, -1f)));
            ghost = entMan.SpawnAttachedTo("MobObserver", new EntityCoordinates(ground, arch + new Vector2(2f, 1.9f)));
            Assert.That(server.System<PullingSystem>().TryStartPull(walker, dragged), "The bug does not drag the trooper.");
        });

        // rock all round the cave, nobody can be put down in it
        await server.WaitAssertion(() =>
        {
            var grid = (below, entMan.GetComponent<MapGridComponent>(below));
            var subsectors = server.System<ST14SubsectorSystem>();
            var tiles = server.ResolveDependency<ITileDefinitionManager>();
            var rock = new Vector2i(80, 175);
            Assert.Multiple(() =>
            {
                Assert.That(tiles[maps.GetTileRef(grid, rock).Tile.TypeId].ID, Is.EqualTo(ST14CaveSystem.SolidRock.Id));
                Assert.That(subsectors.CanStand(grid, rock), Is.False, "Somebody may be put into solid rock.");
                Assert.That(caves[0].Larvae.Append(caves[0].Brain).Where(t => !subsectors.CanStand(grid, t)), Is.Empty, "Somebody of the hive wakes up in a wall.");
            });
        });

        await Walk(Vector2.UnitY, 60);
        await server.WaitAssertion(() =>
        {
            var at = transform.GetWorldPosition(walker) - (Vector2) arch;
            Assert.Multiple(() =>
            {
                Assert.That(entMan.GetComponent<TransformComponent>(walker).MapUid, Is.EqualTo(below), "The arch does not lead into the cave.");
                Assert.That(at.X, Is.InRange(0.5f, 3.5f), "The walker was thrown to the side.");
                Assert.That(at.Y, Is.GreaterThan(2f), "The walker does not get on in the cave.");
                Assert.That(entMan.GetComponent<TransformComponent>(dragged).MapUid, Is.EqualTo(below), "The dragged one stayed outside.");
                Assert.That(entMan.GetComponent<TransformComponent>(ghost).MapUid, Is.EqualTo(map), "The arch pulled a ghost in.");
            });
        });

        await Walk(-Vector2.UnitY, 90);
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<TransformComponent>(walker).MapUid, Is.EqualTo(map), "There is no way out of the cave.");
            Assert.That((transform.GetWorldPosition(walker) - (Vector2) arch).Y, Is.LessThan(0.5f), "The walker is stuck in the arch.");
            entMan.DeleteEntity(map);
        });
        return;

        async Task Walk(Vector2 way, int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                await server.WaitPost(() => physics.SetLinearVelocity(walker, way * 4f));
                await server.WaitRunTicks(1);
            }
        }
    }

    /// <summary>
    /// A new sector of the war has its queens in two different caves, far from where the troopers land, and nobody of the
    /// hive wakes up on the surface. A player of the hive wakes up there beside a queen, as a larva that can evolve at
    /// once. The caves come back from the save as they were
    /// </summary>
    [Test]
    public async Task HiveWakesUpInItsCavesTest()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false, Connected = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var ticker = server.System<GameTicker>();
        var sectors = server.System<ST14SectorSystem>();
        var war = server.System<ST14GalaxyWarSystem>();
        var planet = string.Empty;
        var cell = -1;
        Dictionary<string, int> things = new();
        var decals = 0;
        ST14Tunnel? dug = null;

        // a character of the hive with the job of a bug
        await pair.Client.WaitPost(() =>
        {
            var bug = HumanoidCharacterProfile.DefaultWithSpecies(ST14CharacterSide.BugSpecies)
                .WithName(ST14CharacterSide.ProfileBugName(394))
                .WithJobPriorities(new Dictionary<ProtoId<JobPrototype>, JobPriority> { ["ST14Bug"] = JobPriority.High });
            pair.Client.ResolveDependency<IClientPreferencesManager>().UpdateCharacter(bug, 0);
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, true);
            server.CfgMan.SetCVar(CCVars.GameMap, string.Empty);
            planet = war.CurrentPlanet()!;
            Assert.That(war.Reset(planet));
            war.SetSide(pair.Player!.UserId, ST14GalaxyFaction.Arachnid);
            ticker.RestartRound();
        });

        await pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            Assert.That(war.TryGetWar(planet, out _, out cell));
            var levels = sectors.LevelsOfCell(cell)!;
            var below = levels[ST14CaveSystem.Depth];
            var queens = Of<ST14HiveQueenComponent>(below);
            var troopers = Points(levels[0], false);
            var bugs = Points(below, true);
            var landing = troopers.Aggregate(Vector2.Zero, (a, b) => a + b) / troopers.Count;
            Assert.Multiple(() =>
            {
                Assert.That(queens, Has.Count.EqualTo(2), "The queens do not sit in the caves.");
                Assert.That((queens[0] - queens[1]).Length(), Is.GreaterThan(30f), "Both queens sit in one cave.");
                Assert.That(queens.Min(q => (q - landing).Length()), Is.GreaterThan(90f), "The troopers land on top of a queen.");
                Assert.That(Points(levels[0], true), Is.Empty, "The hive still wakes up on the surface.");
                Assert.That(bugs, Has.Count.GreaterThan(10), "Too few places for the hive in the caves.");
                Assert.That(bugs.Where(b => queens.Min(q => (q - b).Length()) > 20f), Is.Empty, "Bugs wake up far from the queens.");
            });

            var player = pair.Player!.AttachedEntity!.Value;
            var at = entMan.GetComponent<TransformComponent>(player);
            Assert.Multiple(() =>
            {
                Assert.That(entMan.GetComponent<MetaDataComponent>(player).EntityPrototype?.ID, Is.EqualTo("ST14MobBugLarvaFed"), "The player did not come in as a larva.");
                Assert.That(at.MapUid, Is.EqualTo(below), "The larva is not in a cave.");
                Assert.That(queens.Min(q => (q - at.LocalPosition).Length()), Is.LessThan(20f), "The larva is not beside a queen.");
                var larva = entMan.GetComponent<ST14BugLarvaComponent>(player);
                Assert.That(larva.Biomass, Is.EqualTo(larva.BiomassNeeded), "The larva cannot evolve.");
            });

            // one or two tunnels are there from the beginning, out of the caves of the queens. The hive digs the others
            var tunnels = entMan.GetComponent<ST14TunnelsComponent>(below);
            var done = tunnels.Tunnels.Where(t => t.Done).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(tunnels.Tunnels, Has.Count.InRange(3, 6), "How many tunnels there can be.");
                Assert.That(done, Has.Count.InRange(1, 2), "How many tunnels there are from the beginning.");
                Assert.That(done.SelectMany(t => new[] { t.From, t.To }).Any(c => queens.Any(q => (q - tunnels.Caves[c]).Length() < 1f)), "The first tunnels lead past the hives.");
            });

            // the hive has got some way when the round ends
            dug = tunnels.Tunnels.First(t => !t.Done);
            for (var i = 0; i < 6; i++)
            {
                server.System<ST14TunnelSystem>().DigOn((below, tunnels), dug);
            }

            things = Walls(below);
            decals = Decals(below);
            Assert.That(things.Values.Sum(), Is.GreaterThan(400), "The caves have no walls.");
            Assert.That(war.ApplyResult(planet, ST14GalaxyFaction.Federation));
            ticker.EndRound();
        });

        await pair.RunTicksSync(5);
        await server.WaitPost(() => ticker.RestartRound());
        await pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            var below = sectors.LevelsOfCell(cell)![ST14CaveSystem.Depth];
            Assert.Multiple(() =>
            {
                Assert.That(Walls(below), Is.EqualTo(things), "The caves came back from the save with other walls.");
                Assert.That(Decals(below), Is.EqualTo(decals), "The caves came back from the save with other decals.");
                Assert.That(Of<ST14HiveQueenComponent>(below), Has.Count.EqualTo(2), "The queens did not come back.");
                var tunnel = entMan.GetComponent<ST14TunnelsComponent>(below).Tunnels.First(t => !t.Done);
                Assert.That((tunnel.From, tunnel.To, tunnel.Dug, tunnel.Way.Count), Is.EqualTo((dug!.From, dug.To, dug.Dug, dug.Way.Count)), "The hive has forgotten how far it had dug.");
            });

            war.Reset(planet);
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, false);
            server.CfgMan.SetCVar(CCVars.GameMap, "Empty");
            ticker.RestartRound();
        });

        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
        return;

        List<Vector2> Of<T>(EntityUid map) where T : IComponent
        {
            var found = new List<Vector2>();
            var query = entMan.AllEntityQueryEnumerator<T, TransformComponent>();
            while (query.MoveNext(out _, out _, out var xform))
            {
                if (xform.MapUid == map)
                    found.Add(xform.LocalPosition);
            }

            return found;
        }

        List<Vector2> Points(EntityUid map, bool hive)
        {
            var found = new List<Vector2>();
            var query = entMan.AllEntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
            while (query.MoveNext(out _, out var point, out var xform))
            {
                if (xform.MapUid == map && (point.Job is { } job && ST14CharacterSide.IsBugJob(server.ProtoMan, job)) == hive)
                    found.Add(xform.LocalPosition);
            }

            return found;
        }

        Dictionary<string, int> Walls(EntityUid map)
        {
            var counts = new Dictionary<string, int>();
            var query = entMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out _, out var meta, out var xform))
            {
                if (xform.MapUid == map && meta.EntityPrototype is { } proto && proto.ID.StartsWith("ST14Cave"))
                    counts[proto.ID] = counts.GetValueOrDefault(proto.ID) + 1;
            }

            return counts;
        }

        int Decals(EntityUid map)
        {
            return server.System<DecalSystem>().GetDecalsIntersecting(map, new Box2(0f, 0f, ST14SectorGeometry.Size, ST14SectorGeometry.Size)).Count;
        }
    }
}
