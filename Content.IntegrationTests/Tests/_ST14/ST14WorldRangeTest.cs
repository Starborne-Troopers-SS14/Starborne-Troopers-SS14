#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Gameplay;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server._ST14.Camera;
using Content.Server._ST14.ZLevels.Core;
using Content.Server.Movement.Systems;
using Content.Server.Wieldable;
using Content.Shared._ST14.Camera;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.CCVar;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Wieldable.Components;
using Robust.Client.GameObjects;
using Robust.Client.State;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The world around a player is loaded as far as their screen shows it, and further when they pick so in the options
/// </summary>
[TestFixture]
[TestOf(typeof(ST14WorldRangeSystem))]
public sealed class ST14WorldRangeTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: ST14WorldRangeThing
";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    /// <summary>
    /// Whoever runs over a field sees every single thing on their screen all the way, on a usual screen, on the widest
    /// one and as a ghost that looks from high up: nothing appears in sight and nothing vanishes
    /// </summary>
    [Test]
    [TestCase(21, 1f)]
    [TestCase(31, 1f)]
    [TestCase(31, 1.44f)]
    public async Task NothingIsMissingOnScreenTest(int width, float zoom)
    {
        const float run = 6f / 30f;
        var things = new List<(NetEntity Net, Vector2 At)>();
        EntityUid ghost = default;

        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CVars.NetPVS, true);
            var map = SEntMan.System<SharedMapSystem>().CreateMap(out _);
            for (var x = -60; x <= 100; x += 2)
            {
                for (var y = -60; y <= 100; y += 2)
                {
                    var thing = SEntMan.SpawnEntity("ST14WorldRangeThing", new EntityCoordinates(map, new Vector2(x, y)));
                    things.Add((SEntMan.GetNetEntity(thing), new Vector2(x, y)));
                }
            }

            ghost = SEntMan.SpawnEntity("MobObserver", new EntityCoordinates(map, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, ghost, true);
            SEntMan.System<ContentEyeSystem>().SetZoom(ghost, new Vector2(zoom));
        });
        await ShowScreen(width);
        await RunTicksSync(90);

        var transform = SEntMan.System<SharedTransformSystem>();
        var at = Vector2.Zero;
        var missing = new HashSet<Vector2>();
        var half = new Vector2(width, 15) * zoom / 2 + new Vector2(ST14WorldRange.DrawnAside, ST14WorldRange.DrawnUp);
        for (var step = 0; step < 360; step++)
        {
            at += (step < 180 ? Vector2.UnitX : Vector2.UnitY) * run;
            await Server.WaitPost(() => transform.SetWorldPosition(ghost, at));
            await RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                missing.UnionWith(things.Where(t => Math.Abs(t.At.X - at.X) <= half.X && Math.Abs(t.At.Y - at.Y) <= half.Y && !Loaded(t.Net)).Select(t => t.At - at));
            });
        }

        Assert.That(missing, Is.Empty, "Things on the screen were not loaded.");
    }

    /// <summary>
    /// The sizes the range is worked out from hold for all of the terrain: a larger rock or wall would be seen appearing
    /// at the edges of the screen again
    /// </summary>
    [Test]
    public async Task DrawingsFitTheRangeTest()
    {
        await Client.WaitAssertion(() =>
        {
            var sprites = CEntMan.System<SpriteSystem>();
            var terrain = CProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(p => !p.Abstract && p.Components.ContainsKey("Sprite") && p.Categories.Any(c => c.ID is "ST14Terrain" or "ST14Cave")).ToList();
            Assert.That(terrain, Has.Count.GreaterThan(100), "The terrain is not found.");
            Assert.Multiple(() =>
            {
                foreach (var proto in terrain)
                {
                    var uid = CEntMan.Spawn(proto.ID);
                    var drawn = sprites.GetLocalBounds((uid, CEntMan.GetComponent<SpriteComponent>(uid)));
                    Assert.That(MathF.Max(-drawn.Left, drawn.Right), Is.LessThanOrEqualTo(ST14WorldRange.DrawnAside),
                        $"{proto.ID} is wider than ST14WorldRange.DrawnAside, make that larger.");
                    Assert.That(MathF.Max(-drawn.Bottom, drawn.Top), Is.LessThanOrEqualTo(ST14WorldRange.DrawnUp),
                        $"{proto.ID} is taller than ST14WorldRange.DrawnUp, make that larger.");
                    CEntMan.DeleteEntity(uid);
                }
            });
        });
    }

    /// <summary>
    /// Every step of the option loads more than the one before, the server keeps its limit whatever a client asks for.
    /// The limit does not hold for admins, they see as much as they zoom out
    /// </summary>
    [Test]
    public async Task RangeFollowsTheOptionTest()
    {
        var ranges = Server.System<ST14WorldRangeSystem>();
        var admins = Server.ResolveDependency<IAdminManager>();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            // the player of a test is an admin
            admins.DeAdmin(ServerSession!);
            var map = SEntMan.System<SharedMapSystem>().CreateMap(out _);
            body = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(map, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, body, true);
        });
        await ShowScreen(31);

        var scales = new List<float>();
        foreach (var level in Enum.GetValues<ST14WorldRangeLevel>())
        {
            await Client.WaitPost(() => Client.CfgMan.SetCVar(ST14CVars.WorldRange, (int) level));
            await RunTicksSync(20);
            scales.Add(Scale());
        }

        Assert.Multiple(() =>
        {
            Assert.That(scales[0], Is.EqualTo(1f), "The economy does not go back to the least the engine loads.");
            Assert.That(scales, Is.Ordered.Ascending.And.Unique, "A higher step does not load more.");
            Assert.That(ranges.RangeOf(ServerSession!), Is.LessThanOrEqualTo(Server.CfgMan.GetCVar(ST14CVars.WorldRangeFurthest)));
        });

        // a server short of power, and a client that asks for the whole planet
        await Server.WaitPost(() => Server.CfgMan.SetCVar(ST14CVars.WorldRangeFurthest, 20f));
        Assert.That(Scale(), Is.EqualTo(ranges.ScaleFor(20f)), "The limit of the server does not hold.");
        await Client.WaitPost(() =>
        {
            CEntMan.EntityNetManager.SendSystemNetworkMessage(new ST14WorldRangeRequestEvent(100000f));
            CEntMan.EntityNetManager.SendSystemNetworkMessage(new ST14WorldRangeRequestEvent(float.PositiveInfinity));
        });
        await RunTicksSync(5);
        Assert.That(Scale(), Is.EqualTo(ranges.ScaleFor(20f)), "A client got more than the server gives.");

        // an admin looks at half the sector from above, then goes back with the same command
        await Server.WaitPost(() => admins.ReAdmin(ServerSession!));
        await RunTicksSync(5);
        foreach (var (zoom, seen) in new[] { (6f, 31f * 6f / 2f), (1f, 31f / 2f), (1f, 31f / 2f) })
        {
            await Client.WaitPost(() => CEntMan.System<Content.Client.Movement.Systems.ContentEyeSystem>().RequestZoom(CEntMan.GetEntity(SEntMan.GetNetEntity(body)), new Vector2(zoom), true, true));
            await RunTicksSync(20);
            Assert.That(Scale(), Is.InRange(ranges.ScaleFor(seen), ranges.ScaleFor(seen + 30f)), $"What an admin gets at zoom {zoom}.");
        }

        float Scale() => SEntMan.GetComponent<EyeComponent>(body).PvsScale;
    }

    /// <summary>
    /// The range is kept through everything that touches the eye: a scope adds to it, the key that resets the zoom and
    /// blindness that has passed bring it back, a new body gets it at once, and the levels above and below have the same
    /// </summary>
    [Test]
    public async Task RangeStaysWithThePlayerTest()
    {
        var eyes = Server.System<ContentEyeSystem>();
        var blindness = Server.System<BlindableSystem>();
        var levels = Server.System<ST14ZLevelsSystem>();
        EntityUid ground = default, body = default, ghost = default;
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            ground = maps.CreateMap(out _);
            var network = levels.CreateMapNetwork();
            levels.TryAddMapsIntoNetwork(network, new Dictionary<EntityUid, int> { { ground, 0 }, { maps.CreateMap(out _), 1 }, { maps.CreateMap(out _), -1 } });
            body = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(ground, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, body, true);
        });
        await ShowScreen(31);
        await RunTicksSync(30);

        // and they go along with whoever runs
        var transform = SEntMan.System<SharedTransformSystem>();
        await Server.WaitPost(() => transform.SetWorldPosition(body, new Vector2(20f, 10f)));
        await RunTicksSync(2);

        var range = Server.System<ST14WorldRangeSystem>().ScaleFor(23f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Scale(body), Is.EqualTo(range), "The usual range on the widest screen.");
            var around = SEntMan.GetComponent<ST14ZLevelViewerComponent>(body).Eyes;
            Assert.That(around, Has.Count.EqualTo(2), "The levels above and below are not watched.");
            Assert.That(around.Select(Scale), Is.All.EqualTo(range), "The levels above and below are loaded less far.");
            Assert.That(around.Max(eye => (transform.GetWorldPosition(eye) - transform.GetWorldPosition(body)).Length()), Is.LessThan(1f), "The levels above and below are loaded where the player was before.");

            eyes.ResetZoom(body);
            Assert.That(Scale(body), Is.EqualTo(range), "Resetting the zoom took the range away.");

            var rifle = SEntMan.SpawnEntity("ST14WeaponRifleMoritaMarksman", new EntityCoordinates(ground, Vector2.Zero));
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(body, rifle));
            Assert.That(Server.System<WieldableSystem>().TryWield((rifle, SEntMan.GetComponent<WieldableComponent>(rifle)), body));
            Assert.That(Scale(body), Is.GreaterThan(range), "A scope does not add to the range.");
            SEntMan.DeleteEntity(rifle);
            eyes.UpdatePvsScale(body);

            blindness.AdjustEyeDamage(body, 100);
            Assert.That(Scale(body), Is.EqualTo(1f), "The blind are sent more than the least.");
            blindness.AdjustEyeDamage(body, -100);
            Assert.That(Scale(body), Is.EqualTo(range), "The range does not come back with the sight.");

            ghost = SEntMan.SpawnEntity("MobObserver", new EntityCoordinates(ground, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, ghost, true);
            Assert.That(Scale(ghost), Is.EqualTo(range), "A new body does not get the range.");
        });
        return;

        float Scale(EntityUid uid) => SEntMan.GetComponent<EyeComponent>(uid).PvsScale;
    }

    private bool Loaded(NetEntity net)
    {
        return CEntMan.TryGetEntity(net, out var uid) &&
               CEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta) &&
               (meta.Flags & MetaDataFlags.Detached) == 0;
    }

    /// <summary>
    /// The screen of the client shows this many tiles across, one to one: a test has no window that could be made wider
    /// </summary>
    private async Task ShowScreen(int width)
    {
        await Client.WaitPost(() =>
        {
            Client.CfgMan.SetCVar(CCVars.ViewportStretch, false);
            Client.CfgMan.SetCVar(CCVars.ViewportFixedScaleFactor, 1);
            Client.CfgMan.SetCVar(CCVars.ViewportWidth, width);
            Client.ResolveDependency<IStateManager>().RequestStateChange<GameplayState>();
        });
    }
}
