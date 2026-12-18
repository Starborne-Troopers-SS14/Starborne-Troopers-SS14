#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Psionic;
using Content.Shared._ST14.Psionic;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Server.Gravity;
using Content.Shared.Gravity;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The psionic: its phantom bears its name, blows break it, time ends it; it feels a bug rushing at it from behind and
/// not one it looks at or one that only creeps
/// </summary>
[TestOf(typeof(ST14PsionicSystem))]
public sealed class ST14PsionicTest : GameTest
{
    private const string Warrior = "ST14MobBugWarrior";
    private const string Phantom = "ST14PsiPhantom";
    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, Fresh = true };

    private EntityUid MakeGround(int width, int height)
    {
        var map = SEntMan.System<SharedMapSystem>();
        var plating = Server.ResolveDependency<ITileDefinitionManager>()["Plating"];
        var uid = map.CreateMap(out _);
        Entity<MapGridComponent> grid = (uid, SEntMan.EnsureComponent<MapGridComponent>(uid));
        var tiles = new List<(Vector2i, Tile)>();
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                tiles.Add((new Vector2i(x, y), new Tile(plating.TileId)));
            }
        }

        map.SetTiles(grid, tiles);
        var gravity = SEntMan.EnsureComponent<GravityComponent>(uid);
        SEntMan.System<GravitySystem>().EnableGravity(uid, gravity);
        gravity.Inherent = true;
        return uid;
    }

    private EntityUid Put(string proto, EntityUid grid, float x, float y)
    {
        return SEntMan.SpawnEntity(proto, new EntityCoordinates(grid, new Vector2(x, y)));
    }

    /// <summary>
    /// The psionic job gives the power and the action
    /// </summary>
    [Test]
    public async Task PsionicGetsPhantomActionTest()
    {
        EntityUid psionic = default;
        await Server.WaitPost(() =>
        {
            var ground = MakeGround(10, 10);
            psionic = Put("MobHuman", ground, 5, 5);
            SEntMan.AddComponent<ST14PsionicComponent>(psionic);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<ST14PsionicComponent>(psionic);
            Assert.That(comp.PhantomActionEntity, Is.Not.Null, "The psionic got no phantom action.");
            var actions = SEntMan.System<SharedActionsSystem>().GetActions(psionic).Select(a => a.Owner);
            Assert.That(actions, Does.Contain(comp.PhantomActionEntity!.Value));
        });
    }

    /// <summary>
    /// The action puts the phantom where the psionic sees and not behind a wall; a new one takes the old one's place
    /// </summary>
    [Test]
    public async Task PhantomActionTest()
    {
        EntityUid ground = default, psionic = default;
        await Server.WaitPost(() =>
        {
            ground = MakeGround(30, 10);
            for (var y = 0; y < 10; y++)
            {
                Put("WallPlastitaniumIndestructible", ground, 20.5f, y + 0.5f);
            }

            psionic = Put("MobHuman", ground, 5, 5);
            SEntMan.AddComponent<ST14PsionicComponent>(psionic);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<ST14PsionicComponent>(psionic);

            var behindWall = Cast(psionic, new EntityCoordinates(ground, new Vector2(24, 5)));
            Assert.That(behindWall.Handled, Is.False, "A phantom came up behind a wall.");
            Assert.That(comp.CurrentPhantom, Is.Null);

            var first = Cast(psionic, new EntityCoordinates(ground, new Vector2(12, 5)));
            Assert.That(first.Handled, "No phantom where the psionic sees.");
            var phantom = comp.CurrentPhantom!.Value;
            Assert.That(SEntMan.GetComponent<ST14PsiPhantomComponent>(phantom).Source, Is.EqualTo(psionic));
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(phantom).EntityName,
                Is.EqualTo(SEntMan.GetComponent<MetaDataComponent>(psionic).EntityName), "A bug would read that the phantom is one.");

            Cast(psionic, new EntityCoordinates(ground, new Vector2(10, 7)));
            Assert.That(comp.CurrentPhantom, Is.Not.EqualTo(phantom));
            Assert.That(SEntMan.Deleted(phantom) || SEntMan.IsQueuedForDeletion(phantom), "The old phantom stays.");
        });
    }

    private ST14PsiPhantomActionEvent Cast(EntityUid psionic, EntityCoordinates target)
    {
        var ev = new ST14PsiPhantomActionEvent { Performer = psionic, Target = target };
        SEntMan.EventBus.RaiseLocalEvent(psionic, ev);
        return ev;
    }

    /// <summary>
    /// Three blows break a phantom, time ends it
    /// </summary>
    [Test]
    public async Task PhantomBreaksTest()
    {
        EntityUid ground = default, struck = default, waiting = default;
        await Server.WaitPost(() =>
        {
            ground = MakeGround(20, 10);
            struck = Put(Phantom, ground, 5, 5);
            waiting = Put(Phantom, ground, 15, 5);
            var timing = Server.ResolveDependency<IGameTiming>();
            SEntMan.GetComponent<ST14PsiPhantomComponent>(struck).End = timing.CurTime + TimeSpan.FromHours(1);
            SEntMan.GetComponent<ST14PsiPhantomComponent>(waiting).End = timing.CurTime + TimeSpan.FromSeconds(1);
        });

        await Server.WaitPost(() =>
        {
            var damage = SEntMan.System<DamageableSystem>();
            var blow = new DamageSpecifier(Server.ProtoMan.Index(Slash), FixedPoint2.New(10));
            damage.TryChangeDamage(struck, blow, ignoreResistances: true);
            damage.TryChangeDamage(struck, blow, ignoreResistances: true);
            Assert.That(SEntMan.IsQueuedForDeletion(struck) || SEntMan.Deleted(struck), Is.False, "Two blows broke the phantom.");
            damage.TryChangeDamage(struck, blow, ignoreResistances: true);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(struck), "Three blows did not break the phantom."));

        await RunTicksSync(90);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(waiting), "The phantom outlived its time."));
    }

    /// <summary>
    /// A bug rushing from behind is felt; one the psionic looks at, one that creeps and one running away are not
    /// </summary>
    [Test]
    public async Task PremonitionTest()
    {
        EntityUid psionic = default, behind = default, ahead = default;
        await Server.WaitPost(() =>
        {
            var ground = MakeGround(30, 12);
            psionic = Put("MobHuman", ground, 15, 6);
            SEntMan.AddComponent<ST14PsionicComponent>(psionic);
            // rotation zero looks south, to lower y
            SEntMan.System<SharedTransformSystem>().SetWorldRotation(psionic, Angle.Zero);
            behind = Put(Warrior, ground, 15, 11);
            ahead = Put(Warrior, ground, 15, 1);
        });
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            var physics = SEntMan.System<SharedPhysicsSystem>();
            var system = SEntMan.System<ST14PsionicSystem>();

            physics.SetLinearVelocity(behind, new Vector2(0, -4));
            physics.SetLinearVelocity(ahead, new Vector2(0, 4));
            Assert.That(system.WouldFeel(psionic, behind), "A bug rushing from behind is not felt.");
            Assert.That(system.WouldFeel(psionic, ahead), Is.False, "A bug in sight is felt.");

            physics.SetLinearVelocity(behind, new Vector2(0, -0.5f));
            Assert.That(system.WouldFeel(psionic, behind), Is.False, "A creeping bug is felt.");

            physics.SetLinearVelocity(behind, new Vector2(0, 4));
            Assert.That(system.WouldFeel(psionic, behind), Is.False, "A bug running away is felt.");
        });
    }
}
