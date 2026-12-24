#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client._ST14.Mapping;
using Content.Client.Decals;
using Content.Client.Decals.UI;
using Content.Client.UserInterface.Systems.DecalPlacer;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._ST14.ZLevels.Layers;
using Content.Server.Sandbox;
using Content.Shared.Decals;
using Robust.Client.Placement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers.Implementations;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The menus a mapper works with: the floor eraser, our categories, no blood among the decals
/// </summary>
public sealed class ST14MapperMenuTest : InteractionTest
{
    private IUserInterfaceManager Ui => Client.ResolveDependency<IUserInterfaceManager>();

    private async Task MakeSector()
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<SandboxSystem>().IsSandboxEnabled = true;
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = -4; x <= 4; x++)
            for (var y = -4; y <= 4; y++)
                maps.SetTile(MapData.Grid, MapData.Grid.Comp, new Vector2i(x, y), new Tile(TileMan["ST14FloorDunes"].TileId));

            SEntMan.System<ST14ZLayerSystem>().EnsureLayers(MapData.MapUid, "ST14PlanetSector");
        });
        await RunTicks(10);
    }

    private EntityCoordinates ClientCoords(float x, float y)
    {
        return new EntityCoordinates(CEntMan.GetEntity(SEntMan.GetNetEntity(MapData.Grid.Owner)), new Vector2(x, y));
    }

    private async Task<bool> EraseFloor(Vector2i spot)
    {
        var placement = CEntMan.System<PlacementSystem>();
        await Client.WaitPost(() =>
        {
            placement.CurrentMode!.MouseCoords = ClientCoords(spot.X + 0.5f, spot.Y + 0.5f);
            placement.HandlePlacement();
        });
        await RunTicks(60);
        return SEntMan.System<SharedMapSystem>().GetTileRef(MapData.Grid, MapData.Grid.Comp, spot).Tile.IsEmpty;
    }

    /// <summary>
    /// The eraser of the tile window (F6) takes the floor of a sector away and it stays away. Closing the decal window
    /// (F8) meanwhile leaves the eraser the editor keys, and closing the eraser gives them back to the decal window
    /// </summary>
    [Test]
    public async Task EraseTileTest()
    {
        await MakeSector();
        var placement = CEntMan.System<PlacementSystem>();
        var decals = Ui.GetUIController<DecalPlacerUIController>();
        var tiles = Ui.GetUIController<TileSpawningUIController>();
        string Context() => InputManager.Contexts.ActiveContext.Name;

        await Client.WaitPost(decals.ToggleWindow);
        await RunTicks(5);
        Assert.That(Context(), Is.EqualTo("editor"));
        await Client.WaitPost(tiles.ToggleWindow);
        await RunTicks(5);
        await ClickControl<TileSpawnWindow>("EraseButton");
        await RunTicks(5);

        Assert.That(GetWindow<TileSpawnWindow>().EraseButton.Pressed, "the eraser did not stay pressed");
        Assert.That(placement.CurrentPermission?.TileType, Is.EqualTo(0), "the eraser does not place emptiness");
        Assert.That(await EraseFloor(new Vector2i(2, 2)), "the floor is still there");

        // the storm in the hole looks like the dunes round it, so the hole is marked
        var empty = CEntMan.System<ST14EmptyTileSystem>();
        await Client.WaitAssertion(() =>
        {
            Assert.That(empty.Active);
            var grid = CEntMan.GetEntity(SEntMan.GetNetEntity(MapData.Grid.Owner));
            var holes = empty.GetEmptyTiles((grid, CEntMan.GetComponent<MapGridComponent>(grid)), new Box2(-50f, -50f, 50f, 50f));
            Assert.That(holes, Is.EquivalentTo(new[] { new Vector2i(2, 2) }));
        });

        await Client.WaitPost(decals.ToggleWindow);
        await RunTicks(5);
        Assert.That(placement.IsActive);
        Assert.That(Context(), Is.EqualTo("editor"), "closing the decal window took the keys from the eraser");
        Assert.That(await EraseFloor(new Vector2i(-2, 2)), "the floor is still there");

        await Client.WaitPost(tiles.ToggleWindow);
        await RunTicks(5);
        Assert.That(placement.IsActive, Is.False);
        Assert.That(Context(), Is.Not.EqualTo("editor"));

        // the other way round: the tiles go, the decals stay
        await Client.WaitPost(tiles.ToggleWindow);
        await RunTicks(5);
        await ClickControl<TileSpawnWindow>("EraseButton");
        await Client.WaitPost(decals.ToggleWindow);
        await RunTicks(5);
        Assert.That(placement.IsActive, Is.False, "the window opened last does not have the mouse");
        await Client.WaitPost(tiles.ToggleWindow);
        await RunTicks(5);
        Assert.That(Context(), Is.EqualTo("editor"), "closing the tile window took the keys from the decals");
        await Client.WaitPost(decals.ToggleWindow);
    }

    /// <summary>
    /// A decal of ours is several tiles big: it comes off wherever on it the click lands, and only the one clicked
    /// </summary>
    [Test]
    public async Task EraseBigDecalTest()
    {
        await MakeSector();
        var server = SEntMan.System<Content.Server.Decals.DecalSystem>();
        var client = CEntMan.System<DecalPlacementSystem>();

        var half = Vector2.Zero;
        await Client.WaitPost(() => half = client.GetDecalHalfSize("_ST14FloorDecalDune1"));
        Assert.That(half.X, Is.GreaterThan(1f), "the dune is not big any more, take another decal");

        await Server.WaitAssertion(() =>
        {
            Assert.That(server.TryAddDecal("_ST14FloorDecalDune1", new EntityCoordinates(MapData.Grid, -half), out _));
            Assert.That(server.TryAddDecal("_ST14SmallRockDecal1", new EntityCoordinates(MapData.Grid, new Vector2(3f, 3f)), out _));
            Assert.That(server.TryAddDecal("_ST14FloorDecalDune1", new EntityCoordinates(MapData.Grid, new Vector2(-2f, 2f)), out _, rotation: Angle.FromDegrees(90)));
        });
        await RunTicks(10);

        string[] Left() => server.GetDecalsIntersecting(MapData.Grid, Box2.CenteredAround(Vector2.Zero, new Vector2(20f)))
            .Select(d => d.Decal.Id + d.Decal.Angle.Degrees.ToString("0"))
            .Order()
            .ToArray();
        Assert.That(Left(), Has.Length.EqualTo(3));

        // the middle of the dune, more than a tile away from its corner
        await Client.WaitPost(() => client.RequestRemoval(ClientCoords(0f, 0f)));
        await RunTicks(10);
        Assert.That(Left(), Is.EqualTo(new[] { "_ST14FloorDecalDune190", "_ST14SmallRockDecal10" }));

        // a turned one: over the box it would take if it was not turned
        await Client.WaitAssertion(() => Assert.That(client.GetDecalAt(ClientCoords(-2f + half.X, 2f + half.Y + half.X * 0.9f))?.Id, Is.EqualTo("_ST14FloorDecalDune1")));
        await Client.WaitAssertion(() => Assert.That(client.GetDecalAt(ClientCoords(-2f + 0.1f, 2f + half.Y)), Is.Null));
    }

    /// <summary>
    /// The mouse buttons themselves: left puts a decal down, right takes it away and does not get stuck on the engine's
    /// own "cancel placement", which is on the same button
    /// </summary>
    [Test]
    public async Task DecalMouseButtonsTest()
    {
        await MakeSector();
        var server = SEntMan.System<Content.Server.Decals.DecalSystem>();
        var client = CEntMan.System<DecalPlacementSystem>();
        var decals = Ui.GetUIController<DecalPlacerUIController>();
        var spot = new NetCoordinates(SEntMan.GetNetEntity(MapData.Grid.Owner), new Vector2(1.5f, 1.5f));
        int Count() => server.GetDecalsIntersecting(MapData.Grid, Box2.CenteredAround(Vector2.Zero, new Vector2(20f))).Count;

        await Client.WaitPost(decals.ToggleWindow);
        await Client.WaitPost(() => client.UpdateDecalInfo("_ST14FloorDecalDune1", Color.White, 0f, false, 0, false));
        await RunTicks(5);

        for (var i = 0; i < 2; i++)
        {
            await PressKey(EngineKeyFunctions.EditorPlaceObject, coordinates: spot);
            await RunTicks(10);
            Assert.That(Count(), Is.EqualTo(1), "the left button did not put the decal down");

            await PressKey(EngineKeyFunctions.EditorCancelPlace, coordinates: spot);
            await RunTicks(10);
            Assert.That(Count(), Is.EqualTo(0), "the right button did not take the decal away");
        }

        await Client.WaitPost(decals.ToggleWindow);
    }

    /// <summary>
    /// The spawn windows open on our content; "everything" brings SS14 back
    /// </summary>
    [Test]
    public async Task WindowsOpenOnOursTest()
    {
        await Client.WaitPost(() => Ui.GetUIController<EntitySpawningUIController>().ToggleWindow());
        await RunTicks(5);
        var window = GetWindow<EntitySpawnWindow>();
        var ours = window.PrototypeList.TotalItemCount;
        var expected = Client.ProtoMan.Categories[ST14SpawnCategories.All].Count(p => !p.Abstract && !p.HideSpawnMenu);
        Assert.That(ours, Is.EqualTo(expected));

        var dropDown = window.SearchBar.Parent!.Parent!.Children.OfType<OptionButton>().Single();
        Assert.That(dropDown.ItemCount, Is.EqualTo(ST14SpawnCategories.Entities.Length + 1));

        // opened again the window still has one drop-down
        await Client.WaitPost(() => Ui.GetUIController<EntitySpawningUIController>().ToggleWindow());
        await Client.WaitPost(() => Ui.GetUIController<EntitySpawningUIController>().ToggleWindow());
        Assert.That(window.SearchBar.Parent!.Parent!.Children.OfType<OptionButton>().Count(), Is.EqualTo(1));

        await Client.WaitPost(() => Ui.GetUIController<EntitySpawningUIController>().CloseWindow());
    }

    /// <summary>
    /// Whatever of ours can be spawned is in a category, or a mapper would not find it, and blood is not offered
    /// </summary>
    [Test]
    public async Task EverythingOfOursHasACategoryTest()
    {
        await Client.WaitAssertion(() =>
        {
            var proto = Client.ProtoMan;
            Assert.Multiple(() =>
            {
                foreach (var entity in proto.EnumeratePrototypes<EntityPrototype>())
                {
                    if (!entity.ID.StartsWith("ST14") || entity.Abstract || entity.HideSpawnMenu || Pair.IsTestPrototype(entity))
                        continue;

                    var categories = entity.Categories.Select(c => c.ID).ToHashSet();
                    Assert.That(categories, Does.Contain(ST14SpawnCategories.All.Id), entity.ID);
                    Assert.That(ST14SpawnCategories.Entities.Skip(1).Any(c => categories.Contains(c.Id)), $"{entity.ID} is in none of the lists");
                }

                foreach (var decal in proto.EnumeratePrototypes<DecalPrototype>())
                {
                    if (!decal.ID.StartsWith("ST14") && !decal.ID.StartsWith("_ST14"))
                        continue;

                    if (decal.ID.Contains("Blood"))
                        Assert.That(decal.ShowMenu, Is.False, $"{decal.ID} is in the decal menu");
                    else
                        Assert.That(ST14SpawnCategories.Decals.Skip(1).Any(c => c == decal.SpawnCategory), $"{decal.ID} is in none of the lists");
                }
            });
        });
    }
}
