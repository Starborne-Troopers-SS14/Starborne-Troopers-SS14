using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors;
using Content.Server._ST14.Sectors.Generator;
using Content.Server.GameTicking;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Hellwalls;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sandstorm;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.Supporter;
using Content.Shared.CCVar;
using Content.Shared.Chasm;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Parallax;
using Content.Shared.Spawners.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._ST14;

[TestFixture]
[TestOf(typeof(ST14SectorSystem))]
public sealed class ST14SectorTest : GameTest
{
    // a plain string: on a server without the hive this prototype does not exist
    private static readonly string BugSpawnPoint = "ST14SpawnPointBug";

    // the parallax of the sectors, a client prototype: the server only carries its id
    private const string SandstormSky = "ST14Sandstorm";

    private static readonly ResPath Template = new("/Maps/_ST14/Sectors/template.yml");

    private static readonly EntProtoId Figurine = "ST14Figurine";
    private static readonly EntProtoId Bag = "ST14ClothingBackpack";
    private static readonly EntProtoId[] Breakable = { "ST14HellWall", "ST14HellStairs", "ST14HellGate" };

    /// <summary>
    /// Every terrain of the galaxy map has ground for its sectors, the maps drawn for them exist, and the war has a next
    /// battle
    /// </summary>
    [Test]
    public async Task TerrainsHaveGroundTest()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var resources = server.ResolveDependency<IResourceManager>();

        await server.WaitAssertion(() =>
        {
            var terrains = protoMan.EnumeratePrototypes<ST14SectorTerrainPrototype>().ToList();
            var styles = protoMan.EnumeratePrototypes<ST14SectorStylePrototype>().ToList();
            for (var i = 0; i < ST14PlanetWar.TerrainKinds; i++)
            {
                Assert.That(terrains.Count(t => t.Index == i), Is.EqualTo(1), $"Terrain {i} is not described once.");
                Assert.That(styles.Any(s => s.Terrain == i), $"No style of the sector generator is for terrain {i}.");
            }

            foreach (var file in terrains.SelectMany(t => t.Maps))
            {
                Assert.That(resources.ContentFileExists(file), $"The sector map {file} does not exist.");
            }

            Assert.That(protoMan.EnumeratePrototypes<GameMapPrototype>().Any(map => map.ID == "ST14SectorWar"), "The sector rounds have no game map.");

            server.CfgMan.SetCVar(ST14CVars.SectorRounds, true);
            var forced = server.CfgMan.GetCVar(CCVars.GameMap);
            server.CfgMan.SetCVar(CCVars.GameMap, string.Empty);

            var next = server.System<ST14SectorSystem>().NextBattle(out _, out var cell);

            server.CfgMan.SetCVar(CCVars.GameMap, forced);
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, false);

            Assert.That(next, "The war has no next battle.");
            Assert.That(cell, Is.GreaterThanOrEqualTo(0), "The war has no target sector.");
        });
    }

    /// <summary>
    /// The sector template is a hexagon closed off all round by the storm (crossing works anywhere along an edge, there are no
    /// passages any more), the sandstorm sky, spawn points for both sides and places for queens
    /// </summary>
    [Test]
    public async Task TemplateLayoutTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<MapLoaderSystem>().TryLoadMap(Template, out var map, out _),
                "The sector template does not load.");

            var mapId = entMan.GetComponent<TransformComponent>(map!.Value).MapID;
            var storm = entMan.EntityQuery<ST14SandstormWallComponent, TransformComponent>(true).Count(x => x.Item2.MapID == mapId);
            var points = entMan.EntityQuery<SpawnPointComponent, TransformComponent>(true).Where(x => x.Item2.MapID == mapId).Select(x => x.Item1.Job?.Id).ToList();
            var queens = entMan.EntityQuery<ST14SectorQueenSlotComponent, TransformComponent>(true).Count(x => x.Item2.MapID == mapId);

            Assert.Multiple(() =>
            {
                Assert.That(storm, Is.GreaterThan(1000), "The storm does not run along the edges.");
                Assert.That(entMan.GetComponentOrNull<ParallaxComponent>(map.Value)?.Parallax, Is.EqualTo(SandstormSky),
                    "The template opens onto space instead of the sandstorm.");
                Assert.That(points, Does.Contain("ST14Engineer"), "No landing points for the troopers.");
                // the hive's points come with the hive
                if (server.ProtoMan.HasIndex<EntityPrototype>(BugSpawnPoint))
                {
                    Assert.That(points, Does.Contain("ST14Bug"), "No spawn points for the bugs.");
                    Assert.That(points, Does.Contain("ST14BrainBug"), "No spawn point for the brain bug.");
                }
                Assert.That(queens, Is.GreaterThanOrEqualTo(2), "Too few queen places.");
            });

            entMan.DeleteEntity(map.Value);
        });
    }

    /// <summary>
    /// A map saved while there were passages on the edges of the sectors still loads, without them
    /// </summary>
    [Test]
    public async Task OldPassagesAreGoneTest()
    {
        const string old = """
            meta:
              format: 7
              category: Map
              engineVersion: 266.0.0
              forkId: ""
              forkVersion: ""
              time: 12/01/2026 00:00:00
              entityCount: 2
            maps:
            - 1
            grids: []
            orphans: []
            nullspace: []
            tilemap:
              0: Space
            entities:
            - proto: ""
              entities:
              - uid: 1
                components:
                - type: MetaData
                  name: Old sector
                - type: Transform
                - type: Map
                - type: GridTree
                - type: Broadphase
                - type: OccluderTree
            - proto: ST14SectorGateEast
              entities:
              - uid: 2
                components:
                - type: Transform
                  pos: 0.5,0.5
                  parent: 1
                - type: ST14SectorGate
                  edge: 3
            ...

            """;

        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<MapLoaderSystem>().TryLoadGeneric(new StringReader(old), "old sector", out var result), "An old map does not load.");
            Assert.That(result!.Entities, Is.EquivalentTo(result.Maps.Select(m => m.Owner)), "The passage is still there.");
            foreach (var map in result.Maps)
            {
                server.EntMan.DeleteEntity(map);
            }
        });
    }

    /// <summary>
    /// Every sector map is drawn for the size of ST14SectorGeometry: its ground lies inside the square of the sector and
    /// reaches out to the hexagon, so a map drawn for another size (an old 200x200 one) is caught here
    /// </summary>
    [Test]
    public async Task SectorMapsFitTheSizeTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var paths = server.ProtoMan.EnumeratePrototypes<ST14SectorTerrainPrototype>().SelectMany(t => t.Maps).Append(Template).Distinct().ToList();

            foreach (var path in paths)
            {
                Assert.That(server.System<MapLoaderSystem>().TryLoadMap(path, out var map, out _), $"{path} does not load.");

                var bounds = entMan.GetComponent<MapGridComponent>(SectorGrid(entMan, map!.Value)).LocalAABB;
                const float size = ST14SectorGeometry.Size;
                var across = 2 * ST14SectorGeometry.Apothem;
                Assert.Multiple(() =>
                {
                    Assert.That(bounds.Left, Is.GreaterThanOrEqualTo(0f), $"{path} reaches past the left of the {size} tile square.");
                    Assert.That(bounds.Bottom, Is.GreaterThanOrEqualTo(0f), $"{path} reaches past the bottom of the {size} tile square.");
                    Assert.That(bounds.Right, Is.LessThanOrEqualTo(size), $"{path} reaches past the right of the {size} tile square.");
                    Assert.That(bounds.Top, Is.LessThanOrEqualTo(size), $"{path} reaches past the top of the {size} tile square.");
                    Assert.That(bounds.Width, Is.GreaterThanOrEqualTo(across - 2), $"{path} is narrower than the hexagon of a {size} tile sector: drawn for another size?");
                    Assert.That(bounds.Height, Is.GreaterThanOrEqualTo(across), $"{path} is lower than the hexagon of a {size} tile sector: drawn for another size?");
                });

                entMan.DeleteEntity(map.Value);
            }
        });
    }

    /// <summary>
    /// Where somebody is put down, by a side landing or by crossing from the next sector, goes by the hitboxes: a rock
    /// stands on one tile and covers several, and whoever is put into a pit is gone
    /// </summary>
    [Test]
    public async Task NobodyIsPutIntoARockTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var subsectors = server.System<ST14SubsectorSystem>();

        await server.WaitAssertion(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap();
            server.System<ST14SectorGeneratorSystem>().BuildBlank(map);
            var ground = SectorGrid(entMan, map);
            var grid = new Entity<MapGridComponent>(ground, entMan.GetComponent<MapGridComponent>(ground));
            var middle = ST14SectorLayout.Tile(ST14SectorGeometry.Center);

            Assert.Multiple(() =>
            {
                Assert.That(subsectors.FreeTile(grid, ST14SectorGeometry.Center), Is.EqualTo(middle), "Open ground is not free.");

                foreach (var id in new[] { "ST14RockFormation4", "ST14WallRockFaceFront", "ST14WallRockAngleL1", "ST14Pit4" })
                {
                    // the tiles a good part of its hitbox lies on
                    var covered = ST14SectorShapes.Get(id).Solid.Cells
                        .GroupBy(c => middle + new Vector2i((int) MathF.Floor(c.X / (float) ST14SectorShapes.CellsPerTile), (int) MathF.Floor(c.Y / (float) ST14SectorShapes.CellsPerTile)))
                        .Where(t => t.Count() > ST14SectorShapes.CellsPerTile * ST14SectorShapes.CellsPerTile / 4)
                        .Select(t => t.Key)
                        .ToList();
                    Assert.That(covered, Has.Count.GreaterThan(1), $"{id} covers one tile only, it tests nothing.");

                    var thing = entMan.SpawnEntity(id, new EntityCoordinates(ground, (Vector2) middle + new Vector2(0.5f)));
                    Assert.That(covered.Where(tile => subsectors.CanStand(grid, tile)), Is.Empty, $"Somebody may be put into {id}.");
                    Assert.That(covered.Select(tile => subsectors.FreeTile(grid, (Vector2) tile + new Vector2(0.5f))), Has.All.Not.Null.And.All.Matches<Vector2i?>(tile => !covered.Contains(tile!.Value)),
                        $"The tile found free beside {id} is under it.");
                    entMan.DeleteEntity(thing);
                }
            });

            entMan.DeleteEntity(map);
        });
    }

    /// <summary>
    /// A war over two rounds: the round loads the target, what stands on its map is saved when the round ends and comes
    /// back next round, the corpse does not, the next sector loads beside it, the storm between them leads there, and
    /// resetting the war wipes the saves
    /// </summary>
    [Test]
    public async Task RoundsKeepSectorsTest()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false, Connected = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var ticker = server.System<GameTicker>();
        var sectors = server.System<ST14SectorSystem>();
        var war = server.System<ST14GalaxyWarSystem>();
        var crossing = server.System<ST14SectorCrossingSystem>();
        var resources = server.ResolveDependency<IResourceManager>();

        var planet = string.Empty;
        var first = -1;
        var staging = -1;
        var edge = -1;
        var builtAt = ST14SectorGeometry.Center + new Vector2(0.5f, 0.5f);
        var standsAt = ST14SectorGeometry.Center + new Vector2(-9.5f, -4.5f);
        var bagAt = ST14SectorGeometry.Center + new Vector2(-6.5f, 3.5f);
        var brokenAt = ST14SectorGeometry.Center + new Vector2(6.5f, 9.5f);
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, true);
            server.CfgMan.SetCVar(CCVars.GameMap, string.Empty);
            planet = war.CurrentPlanet()!;
            Assert.That(war.Reset(planet));
            war.SetSide(pair.Player!.UserId, ST14GalaxyFaction.Federation);
            ticker.RestartRound();
        });

        await pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(war.TryGetWar(planet, out var state, out first));
            Assert.That(state.RegionCenters, Does.Contain(first), "The war does not start from the centre of a region.");
            Assert.That(sectors.LoadedMaps.Keys, Is.EquivalentTo(new[] { first }), "The first round should load the target alone.");

            var map = sectors.LoadedMaps[first];
            var grid = SectorGrid(entMan, map);

            // where there is no floor the sandstorm goes on, on the sector and on every level around it
            foreach (var level in server.System<Content.Server._ST14.ZLevels.Layers.ST14ZLayerSystem>().GetLevels(map).Values)
            {
                Assert.That(entMan.GetComponentOrNull<ParallaxComponent>(level)?.Parallax, Is.EqualTo(SandstormSky),
                    $"Level {entMan.GetComponent<MetaDataComponent>(level).EntityName} opens onto space instead of the sandstorm.");
            }
            entMan.SpawnEntity("WallSolid", new EntityCoordinates(grid, builtAt));

            // the bugs have begun to break a wall, stairs and a gate of the engineers
            var bug = entMan.SpawnEntity("ST14MobBugWarrior", new EntityCoordinates(grid, brokenAt + new Vector2(0, -8)));
            for (var i = 0; i < Breakable.Length; i++)
            {
                var broken = entMan.SpawnEntity(Breakable[i], new EntityCoordinates(grid, brokenAt + new Vector2(i * 4, 0)));
                var damage = new DamageSpecifier { DamageDict = { ["Slash"] = 100 + i } };
                Assert.That(server.System<DamageableSystem>().TryChangeDamage(broken, damage, ignoreResistances: true, origin: bug), $"{Breakable[i]} took no damage.");
            }

            entMan.DeleteEntity(bug);
            var corpse = entMan.SpawnEntity("MobHuman", new EntityCoordinates(grid, builtAt + new Vector2(2, 0)));
            server.System<Content.Shared.Mobs.Systems.MobStateSystem>().ChangeMobState(corpse, Content.Shared.Mobs.MobState.Dead);

            // the figurines of supporters left behind: one in the open and two in one bag, neither may break the save
            entMan.SpawnEntity(Figurine, new EntityCoordinates(grid, bagAt));
            var bag = entMan.SpawnEntity(Bag, new EntityCoordinates(grid, bagAt));
            for (var i = 0; i < 2; i++)
            {
                var figurine = entMan.SpawnEntity(Figurine, new EntityCoordinates(grid, bagAt));
                Assert.That(server.System<SharedStorageSystem>().Insert(bag, figurine, out _, playSound: false), "The figurine does not fit into the bag.");
            }

            // the player started in the sector of the battle and leaves their body at a place of their own
            Assert.That(pair.Player!.AttachedEntity, Is.Not.Null, "The player did not spawn.");
            var body = pair.Player.AttachedEntity!.Value;
            Assert.That(entMan.GetComponent<TransformComponent>(body).MapUid, Is.EqualTo(map), "The player did not spawn in the sector of the battle.");
            server.System<SharedTransformSystem>().SetCoordinates(body, new EntityCoordinates(grid, standsAt));

            Assert.That(war.ApplyResult(planet, ST14GalaxyFaction.Federation));
            Assert.That(state.Cells[first].Faction, Is.EqualTo(ST14GalaxyFaction.Federation));
            Assert.That(state.Turn, Is.EqualTo(ST14GalaxyFaction.Arachnid), "The turn did not pass to the bugs.");
            Assert.That(war.TryGetWar(planet, out _, out var next));
            Assert.That(next, Is.EqualTo(first), "The bugs can only strike back at the one sector the Federation holds.");

            ticker.EndRound();
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(war.TryGetWar(planet, out var state, out _));
            Assert.That(state.Cells[first].Initialized, "The sector was not marked as saved.");
            // ST14: a sector is saved with all its z-levels, one folder per sector
            Assert.That(resources.UserData.Exists(new ResPath($"/st14_sectors/{planet}_{first}/network.txt")), "The sector has no save.");
            for (var depth = -1; depth <= 2; depth++)
                Assert.That(resources.UserData.Exists(new ResPath($"/st14_sectors/{planet}_{first}/z{depth}.yml")), $"Level {depth} of the sector was not saved.");
            ticker.RestartRound();
        });

        await pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            staging = war.StagingOf(planet);
            Assert.That(staging, Is.GreaterThanOrEqualTo(0), "The bugs have no sector to gather in.");
            Assert.That(sectors.LoadedMaps.Keys, Is.EquivalentTo(new[] { first, staging }), "The saved sector and the staging sector should both load.");
            Assert.That(sectors.StartOf(ST14GalaxyFaction.Arachnid), Is.EqualTo(staging), "The bugs must start in their staging sector.");
            Assert.That(sectors.StartOf(ST14GalaxyFaction.Federation), Is.EqualTo(first), "The troopers must start in the sector they hold.");

            var map = sectors.LoadedMaps[first];
            var mapId = entMan.GetComponent<TransformComponent>(map).MapID;

            // ST14: the sector came back with all four z-levels
            var levels = server.System<Content.Server._ST14.ZLevels.Layers.ST14ZLayerSystem>().GetLevels(map);
            Assert.That(levels.Keys.OrderBy(d => d), Is.EqualTo(new[] { -1, 0, 1, 2 }), "The sector did not come back with its z-levels.");
            var walls = entMan.AllEntityQueryEnumerator<Robust.Shared.Physics.Components.PhysicsComponent, MetaDataComponent, TransformComponent>();
            var wall = false;
            while (walls.MoveNext(out _, out var meta, out var xform))
            {
                wall |= xform.MapID == mapId && meta.EntityPrototype?.ID == "WallSolid" && (xform.LocalPosition - builtAt).Length() < 0.1f;
            }

            Assert.That(wall, "The wall built last round did not come back.");

            // what the bugs had begun to break is as broken as it was, and the gate and the stairs have all their pieces
            var damaged = new Dictionary<string, float>();
            var pieces = 0;
            var breakable = entMan.AllEntityQueryEnumerator<ST14BreakableWallComponent, MetaDataComponent, TransformComponent>();
            while (breakable.MoveNext(out var uid, out var broken, out var meta, out var xform))
            {
                if (xform.MapID != mapId)
                    continue;

                Assert.That(broken.Wear, Is.GreaterThan(0f), $"{meta.EntityPrototype?.ID} came back sound.");
                if (broken.Whole == null)
                    damaged.Add(meta.EntityPrototype!.ID, server.System<DamageableSystem>().GetTotalDamage(uid).Float());
                else
                    pieces++;
            }

            Assert.That(damaged, Is.EquivalentTo(Breakable.Select((id, i) => KeyValuePair.Create(id.Id, 100f + i))));
            Assert.That(pieces, Is.EqualTo(3 + 2), "The steps of the stairs or the sides of the gate did not come back.");

            // the bag came back empty: the figurines belong to the round they were handed out in
            var bags = entMan.AllEntityQueryEnumerator<StorageComponent, MetaDataComponent, TransformComponent>();
            EntityUid? bag = null;
            while (bags.MoveNext(out var uid, out _, out var meta, out var xform))
            {
                if (xform.MapID == mapId && meta.EntityPrototype?.ID == Bag && (xform.LocalPosition - bagAt).Length() < 0.1f)
                    bag = uid;
            }

            Assert.That(bag, Is.Not.Null, "The bag left last round did not come back.");
            Assert.That(entMan.GetComponent<StorageComponent>(bag!.Value).Container.ContainedEntities, Is.Empty, "The figurines came back in the bag.");
            Assert.That(entMan.AllEntities<ST14FigurineComponent>(), Is.Empty, "The figurines of last round came back.");

            // the players are not kept: the body left last round did not come back with the save
            var player = pair.Player!.AttachedEntity;
            Assert.That(player, Is.Not.Null, "The player did not come back.");
            var at = entMan.GetComponent<TransformComponent>(player!.Value);
            Assert.That(at.MapID != mapId || (at.LocalPosition - standsAt).Length() > 0.1f, "The body of last round came back with the save.");

            var mobs = entMan.AllEntityQueryEnumerator<Content.Shared.Mobs.Components.MobStateComponent, TransformComponent>();
            while (mobs.MoveNext(out var uid, out _, out var xform))
            {
                Assert.That(xform.MapID != mapId || !server.System<Content.Shared.Mobs.Systems.MobStateSystem>().IsDead(uid) || entMan.GetComponent<MetaDataComponent>(uid).EntityLifeStage >= EntityLifeStage.Terminating,
                    "A corpse came back with the save.");
            }

            Assert.That(war.TryGetWar(planet, out var state, out _));
            edge = Array.IndexOf(state.Grid.Edges[first], staging);
            Assert.That(crossing.Leads(state, first, edge, false, out _), Is.EqualTo(staging), "The edge towards the loaded neighbour leads nowhere.");

            var closed = state.Grid.Edges[first].First(n => !sectors.LoadedMaps.ContainsKey(n));
            Assert.That(crossing.Leads(state, first, Array.IndexOf(state.Grid.Edges[first], closed), false, out var message), Is.Null, "An edge leads into a sector not loaded this round.");
            Assert.That(message, Is.Not.Null);

            // a mountain by the edge closes the crossing where it stands, and only there
            var ground = SectorGrid(entMan, map);
            var normal = ST14SectorGeometry.EdgeNormal(edge);
            var tangent = new Vector2(-normal.Y, normal.X);
            var foot = ST14SectorGeometry.Center + normal * (ST14SectorGeometry.Apothem - ST14SectorTemplateCommand.StormDepth - 2) + tangent * 10;
            var groundGrid = new Entity<MapGridComponent>(ground, entMan.GetComponent<MapGridComponent>(ground));
            Assert.That(crossing.MountainAt(groundGrid, edge, 10), Is.False, "The ground of the sector has a mountain by its edge.");
            var mountain = entMan.SpawnEntity("ST14WallRockFaceFront", new EntityCoordinates(ground, foot));
            Assert.That(crossing.MountainAt(groundGrid, edge, 10), "A mountain by the edge does not close the crossing.");
            Assert.That(crossing.MountainAt(groundGrid, edge, 40), Is.False, "A mountain closes the crossing far along the edge from it.");
            entMan.DeleteEntity(mountain);

            // a pit lies right where the body will come out on the other side
            var back = Array.IndexOf(state.Grid.Edges[staging], first);
            var exit = ST14SectorLayout.AlongEdge(back, 0.2f, -10);
            entMan.SpawnEntity("ST14Pit4", new EntityCoordinates(SectorGrid(entMan, sectors.LoadedMaps[staging]), (Vector2) ST14SectorLayout.Tile(exit) + new Vector2(0.5f)));
        });

        // the body wades out into the storm until the crossing takes it
        var walker = pair.Player!.AttachedEntity!.Value;
        for (var i = 0; i < 30; i++)
        {
            await server.WaitPost(() =>
            {
                if (sectors.CellOf(entMan.GetComponent<TransformComponent>(walker).MapUid!.Value) != first)
                    return;

                server.System<SharedTransformSystem>().SetCoordinates(walker, new EntityCoordinates(SectorGrid(entMan, sectors.LoadedMaps[first]), ST14SectorLayout.AlongEdge(edge, -0.6f, 10)));
                server.System<SharedPhysicsSystem>().SetLinearVelocity(walker, ST14SectorGeometry.EdgeNormal(edge) * 3);
            });
            await pair.RunTicksSync(1);
        }

        await server.WaitAssertion(() =>
        {
            var there = SectorGrid(entMan, sectors.LoadedMaps[staging]);
            var at = entMan.GetComponent<TransformComponent>(walker);
            Assert.That(at.GridUid, Is.EqualTo(there), "The storm did not lead into the sector behind it.");
            Assert.That(entMan.HasComponent<ChasmFallingComponent>(walker), Is.False, "The body came out in a pit.");
            Assert.That(server.System<ST14SubsectorSystem>().CanStand((there, entMan.GetComponent<MapGridComponent>(there)), ST14SectorLayout.Tile(at.LocalPosition)), "The body came out where nobody can stand.");

            war.Reset(planet);
            Assert.That(resources.UserData.Exists(new ResPath($"/st14_sectors/{planet}_{first}")), Is.False, "Resetting the war left the save.");

            server.CfgMan.SetCVar(ST14CVars.SectorRounds, false);
            server.CfgMan.SetCVar(CCVars.GameMap, "Empty");
            ticker.RestartRound();
        });

        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The biggest grid of a sector map: the ground of the sector
    /// </summary>
    private static EntityUid SectorGrid(IEntityManager entMan, EntityUid map)
    {
        var mapId = entMan.GetComponent<TransformComponent>(map).MapID;
        EntityUid? best = null;
        var size = -1f;
        var query = entMan.AllEntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var grid, out var xform))
        {
            if (xform.MapID != mapId || grid.LocalAABB.Size.LengthSquared() <= size)
                continue;

            best = uid;
            size = grid.LocalAABB.Size.LengthSquared();
        }

        Assert.That(best, Is.Not.Null, "The sector map has no ground.");
        return best!.Value;
    }
}
