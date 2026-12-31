#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ST14.Caves;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Caves;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server._ST14.ZLevels.Core;
using Content.Server._ST14.ZLevels.Layers;
using Content.Server.Light.EntitySystems;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Roles;
using Content.Shared.Station.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// It is dark in the caves: the troopers see by their flashlights, by shots and by what glows there, the hive sees without
/// </summary>
[TestFixture]
[TestOf(typeof(ST14CaveSightSystem))]
public sealed class ST14CaveLightTest : GameTest
{
    private const string Flash = "ST14MuzzleFlashBullet";

    /// <summary>
    /// No floor of a cave has a light of its own, not even in a sector saved while they still had. A bug sees there all the
    /// same, a trooper does not. Through the way out falls as much light as the sky has, and a shot reaches further than by day
    /// </summary>
    [Test]
    public async Task CavesAreDarkTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var client = Pair.Client.EntMan;
        var maps = server.System<SharedMapSystem>();
        var arch = new Vector2i(170, 90);
        var caves = await Task.Run(() => ST14CaveGenerator.Generate(new[] { arch }, 5));

        EntityUid map = default, below = default, bug = default, trooper = default;
        await server.WaitAssertion(() =>
        {
            map = maps.CreateMap(out var id, runMapInit: false);
            var ground = server.System<ST14SectorGeneratorSystem>().BuildBlank(map);
            entMan.SpawnAttachedTo("ST14CaveEntrance", new EntityCoordinates(ground, arch + new Vector2(0.5f)));
            maps.InitializeMap(id);
            below = server.System<ST14ZLayerSystem>().EnsureLayers(map, "ST14PlanetSector")[ST14CaveSystem.Depth];
            server.System<ST14CaveSystem>().Build(below, new ST14UndergroundPlan(caves));
            Assert.That(Lit(), Is.Empty, "There is light on the floor of a cave.");

            // as it comes out of an old save
            var roof = entMan.GetComponent<RoofComponent>(below);
            roof.Color = Color.FromHex("#B8B0A8");
            Assert.That(Lit(), Is.Not.Empty);
            var network = entMan.GetComponent<ST14ZMapComponent>(below).NetworkUid;
            entMan.EventBus.RaiseLocalEvent(network, new ST14ZLevelMapNetworkUpdatedEvent(network), true);
            Assert.That(Lit(), Is.Empty, "The caves of an old save are still lit.");

            var queen = new EntityCoordinates(below, caves[0].Queen);
            bug = entMan.SpawnAttachedTo("ST14MobBugWarrior", queen);
            trooper = entMan.SpawnAttachedTo("MobHuman", queen.Offset(new Vector2(2f, 0f)));
        });

        var sight = client.System<ST14CaveSightSystem>();
        await Become(bug);
        await Pair.Client.WaitAssertion(() =>
        {
            Assert.That(sight.Under(ToClient(below))?.R, Is.GreaterThan(0.3f), "The hive does not see in its caves.");
            Assert.That(sight.Under(ToClient(map)), Is.Null, "The roofs on the surface look different to a bug.");
        });
        await Become(trooper);
        await Pair.Client.WaitAssertion(() => Assert.That(sight.Under(ToClient(below)), Is.Null, "A trooper sees in the dark."));

        // by day, then by night
        var (day, sun) = await Look(Color.FromHex("#F3EBD6"));
        var (night, moon) = await Look(Color.Black);
        Assert.Multiple(() =>
        {
            Assert.That(sun, Is.GreaterThan(2f), "No daylight falls in through the way out.");
            Assert.That(moon, Is.Zero, "The sun shines into the cave by night.");
            Assert.That(day.Outside, Is.LessThan(2.5f), "A shot lights up the desert by day.");
            Assert.That(new[] { day.Inside, night.Inside, night.Outside }, Is.All.InRange(3f, 3.5f), "How far a shot lights up the dark.");
        });

        await server.WaitPost(() => entMan.DeleteEntity(map));
        return;

        List<Vector2i> Lit()
        {
            var grid = (below, entMan.GetComponent<MapGridComponent>(below), entMan.GetComponent<RoofComponent>(below));
            return caves[0].Floor.Keys.Where(tile => server.System<SharedRoofSystem>().GetColor(grid, tile) != Color.Black).ToList();
        }

        async Task Become(EntityUid body)
        {
            await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(Pair.Player!, body));
            await Pair.RunTicksSync(10);
        }

        // how far a shot reaches down here and up there, and how strong the light at the way out is
        async Task<((float Inside, float Outside) Shot, float Way)> Look(Color sky)
        {
            await server.WaitPost(() =>
            {
                maps.SetAmbientLight(entMan.GetComponent<MapComponent>(map).MapId, sky);
                maps.SetAmbientLight(entMan.GetComponent<MapComponent>(below).MapId, sky);
            });
            await Pair.RunTicksSync(10);

            var inside = 0f;
            var outside = 0f;
            var way = -1f;
            await Pair.Client.WaitPost(() =>
            {
                inside = Reach(ToClient(below));
                outside = Reach(ToClient(map));
                client.System<ST14CaveDaylightSystem>().FrameUpdate(0.1f);
                var query = client.EntityQueryEnumerator<ST14CavePassageComponent, PointLightComponent>();
                while (query.MoveNext(out _, out _, out var light))
                {
                    way = light.Energy;
                }
            });
            return ((inside, outside), way);
        }

        float Reach(EntityUid level)
        {
            var flash = client.SpawnEntity(Flash, new EntityCoordinates(level, caves[0].Queen));
            var radius = client.GetComponent<PointLightComponent>(flash).Radius;
            client.DeleteEntity(flash);
            return radius;
        }
    }

    /// <summary>
    /// Every trooper comes into the round with a flashlight, where it shines while both hands are full
    /// </summary>
    [Test]
    public async Task EveryTrooperHasAFlashlightTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var testMap = await Pair.CreateTestMap();
        var lamps = new Dictionary<string, EntityUid>();

        await server.WaitAssertion(() =>
        {
            var inventory = server.System<InventorySystem>();
            var lights = server.System<HandheldLightSystem>();
            foreach (var job in server.ProtoMan.EnumeratePrototypes<JobPrototype>())
            {
                if (!job.ID.StartsWith("ST14") || job.StartingGear is not { } gear || ST14CharacterSide.IsBugJob(server.ProtoMan, job.ID))
                    continue;

                var body = entMan.SpawnEntity("MobHuman", testMap.GridCoords);
                server.System<StationSpawningSystem>().EquipStartingGear(body, gear);
                var slots = inventory.GetSlotEnumerator(body);
                while (slots.NextItem(out var item))
                {
                    if (entMan.TryGetComponent(item, out HandheldLightComponent? light) && lights.TurnOn(body, (item, light)))
                        lamps[job.ID] = item;
                }

                Assert.That(lamps, Contains.Key(job.ID), $"{job.ID} has no flashlight that shines.");
            }
        });

        await Pair.RunTicksSync(10);
        await Pair.Client.WaitAssertion(() =>
        {
            Assert.That(lamps, Has.Count.GreaterThanOrEqualTo(7));
            Assert.Multiple(() =>
            {
                foreach (var (job, lamp) in lamps)
                {
                    var light = Pair.Client.EntMan.GetComponent<PointLightComponent>(ToClient(lamp));
                    Assert.That(light.Enabled && !light.ContainerOccluded, $"Nobody sees the flashlight of {job} shine.");
                }
            });
        });
    }

    private EntityUid ToClient(EntityUid uid)
    {
        return Pair.Client.EntMan.GetEntity(Pair.Server.EntMan.GetNetEntity(uid));
    }
}
