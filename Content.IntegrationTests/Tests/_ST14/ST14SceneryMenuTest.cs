#nullable enable
using System.Linq;
using Content.Client.Verbs;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The menu of the right button lists what one can do something with, not the rock around it
/// </summary>
public sealed class ST14SceneryMenuTest : InteractionTest
{
    private static readonly ProtoId<TagPrototype> Hidden = "HideContextMenu";
    private static readonly EntProtoId Thing = "Table";

    private static readonly EntProtoId[] Scenery =
    [
        "ST14CaveWallNorthA", "ST14CaveLedgeRedNorth", "ST14CaveBoulder1", "ST14CaveMushroomBig1", "ST14CaveChasmDark", "ST14CaveChasmEast",
        "ST14WallRockFaceFront", "ST14RockFormation1", "ST14CactusLarge", "ST14Pit1",
    ];

    /// <summary>
    /// Not scenery, though it lies on the ground: what is used, what only a mapper sees and what is drawn by the client
    /// </summary>
    private static readonly string[] Others = ["ST14ResourceField", "EntityTableSpawner", "ST14SandstormWall", "ST14WeatherStrike"];

    /// <summary>
    /// A thing among rocks is found by itself. On a map that is being drawn the rocks are there too, to pick one and delete it
    /// </summary>
    [Test]
    public async Task RocksAreNotInTheMenuTest()
    {
        MapId drawn = default;
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedMapSystem>().CreateMap(out drawn, runMapInit: false);
            foreach (var id in Scenery.Append(Thing))
            {
                SEntMan.SpawnEntity(id, SEntMan.GetCoordinates(TargetCoords));
                SEntMan.SpawnEntity(id, new MapCoordinates(0f, 0f, drawn));
            }
        });
        await RunTicks(10);

        await Client.WaitAssertion(() =>
        {
            var verbs = CEntMan.System<VerbSystem>();
            verbs.Visibility |= MenuVisibility.NoFov;
            var played = Menu(CEntMan.System<SharedTransformSystem>().ToMapCoordinates(TargetCoords));
            var mapped = Menu(new MapCoordinates(0f, 0f, drawn));
            verbs.Visibility = MenuVisibility.Default;

            Assert.That(played, Does.Contain(Thing.Id), "The menu does not open.");
            Assert.That(played.Intersect(Scenery.Select(s => s.Id)), Is.Empty, "Rocks and pits are in the menu.");
            Assert.That(mapped, Is.SupersetOf(Scenery.Select(s => s.Id)), "A mapper does not find the rocks in the menu.");
            return;

            string[] Menu(MapCoordinates at)
            {
                return verbs.TryGetEntityMenuEntities(at, out var list)
                    ? list.Select(e => CEntMan.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID ?? string.Empty).ToArray()
                    : [];
            }
        });
    }

    /// <summary>
    /// Every piece of the caves and of the ground keeps out of the menu, also those that come later
    /// </summary>
    [Test]
    public async Task AllSceneryIsHiddenTest()
    {
        // each side knows only its own components, a sprite is one of the client
        string[] others = [];
        await Server.WaitPost(() => others = ProtoMan.EnumeratePrototypes<EntityPrototype>().Where(p => Others.Any(p.Components.ContainsKey)).Select(p => p.ID).ToArray());

        await Client.WaitAssertion(() =>
        {
            var tags = CEntMan.System<TagSystem>();
            var pieces = CProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(p => p.Categories.Any(c => c.ID is "ST14Cave" or "ST14Terrain") && p.Components.ContainsKey("Sprite") && !others.Contains(p.ID))
                .ToList();

            Assert.That(pieces, Has.Count.GreaterThan(300));
            Assert.Multiple(() =>
            {
                foreach (var piece in pieces)
                {
                    Assert.That(piece.TryGetComponent<TagComponent>(out var tag, CEntMan.ComponentFactory) && tags.HasTag(tag, Hidden), $"{piece.ID} is listed by the right button.");
                }
            });
        });
    }
}
