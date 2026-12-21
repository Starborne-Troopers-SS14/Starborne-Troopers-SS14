using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors;
using Content.Server.GameTicking;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sandstorm;
using Content.Shared._ST14.Sectors;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Parallax;
using Content.Shared.Spawners.Components;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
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

    /// <summary>
    /// Every terrain of the galaxy map has a sector map file and the war has a next battle
    /// </summary>
    [Test]
    public async Task TerrainsHaveMapsTest()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var resources = server.ResolveDependency<IResourceManager>();

        await server.WaitAssertion(() =>
        {
            var terrains = protoMan.EnumeratePrototypes<ST14SectorTerrainPrototype>().ToList();
            for (var i = 0; i < ST14PlanetWar.TerrainKinds; i++)
            {
                Assert.That(terrains.Any(t => t.Index == i && t.Maps.Count > 0), $"Terrain {i} has no sector map.");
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
            Assert.That(server.System<MapLoaderSystem>().TryLoadMap(new ResPath("/Maps/_ST14/Sectors/template.yml"), out var map, out _),
                "The sector template does not load.");

            var mapId = entMan.GetComponent<TransformComponent>(map!.Value).MapID;
            var storm = entMan.EntityQuery<ST14SandstormWallComponent, TransformComponent>(true).Count(x => x.Item2.MapID == mapId);
            var points = entMan.EntityQuery<SpawnPointComponent, TransformComponent>(true).Where(x => x.Item2.MapID == mapId).Select(x => x.Item1.Job?.Id).ToList();
            var queens = entMan.EntityQuery<ST14SectorQueenSlotComponent, TransformComponent>(true).Count(x => x.Item2.MapID == mapId);
            var gates = entMan.EntityQuery<ST14SectorGateComponent, TransformComponent>(true).Where(x => x.Item2.MapID == mapId).Select(x => x.Item1.Edge).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(storm, Is.GreaterThan(1000), "The storm does not run along the edges.");
                Assert.That(gates, Is.Empty, "The template still has the old passages: every stretch of an edge crosses now.");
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
            var paths = server.ProtoMan.EnumeratePrototypes<ST14SectorTerrainPrototype>().SelectMany(t => t.Maps).Distinct().ToList();
            Assert.That(paths, Is.Not.Empty, "No sector maps.");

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
    /// A war over two rounds: the round loads the target, what stands on its map is saved when the round ends and comes
    /// back next round, the corpse does not, the next sector loads beside it, a passage leads there, and resetting the war wipes the saves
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
        var builtAt = ST14SectorGeometry.Center + new Vector2(0.5f, 0.5f);
        var standsAt = ST14SectorGeometry.Center + new Vector2(-9.5f, -4.5f);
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
            var corpse = entMan.SpawnEntity("MobHuman", new EntityCoordinates(grid, builtAt + new Vector2(2, 0)));
            server.System<Content.Shared.Mobs.Systems.MobStateSystem>().ChangeMobState(corpse, Content.Shared.Mobs.MobState.Dead);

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
            var staging = war.StagingOf(planet);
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
            var edge = Array.IndexOf(state.Grid.Edges[first], staging);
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
            Assert.That(crossing.MountainAt(groundGrid, edge, 10), Is.False, "The template has a mountain by its edge.");
            var mountain = entMan.SpawnEntity("ST14WallRockFaceFront", new EntityCoordinates(ground, foot));
            Assert.That(crossing.MountainAt(groundGrid, edge, 10), "A mountain by the edge does not close the crossing.");
            Assert.That(crossing.MountainAt(groundGrid, edge, 40), Is.False, "A mountain closes the crossing far along the edge from it.");
            entMan.DeleteEntity(mountain);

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
