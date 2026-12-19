#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.ZLevels.Core;
using Content.Server.Weapons.Ranged.Systems;
using ST14TracerComponent = Content.Client._ST14.Weapons.ST14TracerComponent;
using Content.Shared.CombatMode;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Server._ST14.Weapons;
using Content.Shared._ST14.Weapons;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// Shots between the ground and the roofs, and the numbers of the guns
/// </summary>
public sealed class ST14ShootingTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: ST14ShootingDummy
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        density: 50
        layer:
        - MobLayer
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: ST14ZPhysics
  - type: LagCompensation
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      500: Dead

- type: entity
  id: ST14ShootingTestGun
  components:
  - type: Gun
    minAngle: 0
    maxAngle: 0
    angleIncrease: 0
    projectileSpeed: 40

- type: entity
  id: ST14ShootingTestTurret
  parent: ST14ShootingDummy
  components:
  - type: CombatMode
  - type: Gun
    minAngle: 10
    maxAngle: 30
    angleIncrease: 5
    fireRate: 10
    selectedMode: FullAuto
    availableModes:
    - FullAuto
  - type: BallisticAmmoProvider
    proto: ST14CartridgeMoritaCaseless
    capacity: 60
  - type: ContainerContainer
    containers:
      ballistic-ammo: !type:Container

- type: entity
  id: ST14ShootingTestRifleman
  parent: [ ST14ShootingDummy, ST14WeaponRifleMoritaRifle ]
  components:
  - type: CombatMode

- type: entity
  id: ST14ShootingTestMarksman
  parent: ST14ShootingTestGun
  components:
  - type: ST14GunDamage
    multiplier: 2
";

    public override PoolSettings PoolSettings => new() { Connected = true, Fresh = true };

    private EntityUid _lower;
    private EntityUid _upper;

    private void MakeLevels()
    {
        var map = SEntMan.System<SharedMapSystem>();
        var zLevels = SEntMan.System<ST14ZLevelsSystem>();
        var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);

        _lower = map.CreateMap(out _);
        _upper = map.CreateMap(out _);
        var lower = SEntMan.EnsureComponent<MapGridComponent>(_lower);
        var upper = SEntMan.EnsureComponent<MapGridComponent>(_upper);
        for (var x = -2; x < 14; x++)
        {
            for (var y = -3; y < 4; y++)
            {
                map.SetTile(_lower, lower, new Vector2i(x, y), plating);
                // the roof ends three tiles from the shooter
                if (x < 3)
                    map.SetTile(_upper, upper, new Vector2i(x, y), plating);
            }
        }

        var network = zLevels.CreateMapNetwork();
        Assert.That(zLevels.TryAddMapsIntoNetwork(network, new Dictionary<EntityUid, int> { { _lower, 0 }, { _upper, 1 } }));
    }

    private EntityUid Spawn(string proto, EntityUid map, float x)
    {
        return SEntMan.SpawnEntity(proto, new EntityCoordinates(map, new Vector2(x, 0.5f)));
    }

    /// <param name="aimed">The cursor is on the target, not only on the floor where it stands</param>
    private void Fire(EntityUid gun, EntityUid shooter, EntityUid target, string ammo, GameTick? seen = null, bool aimed = true)
    {
        var comp = SEntMan.GetComponent<GunComponent>(gun);
        var to = new EntityCoordinates(SEntMan.GetComponent<TransformComponent>(shooter).MapUid!.Value, new Vector2(SEntMan.GetComponent<TransformComponent>(target).LocalPosition.X, 0.5f));
#pragma warning disable RA0002
        comp.Target = aimed ? target : null;
        comp.SeenTick = seen;
        comp.ShootCoordinates = to;
#pragma warning restore RA0002
        SEntMan.System<GunSystem>().Shoot((gun, comp), SEntMan.SpawnEntity(ammo, SEntMan.GetComponent<TransformComponent>(shooter).Coordinates),
            SEntMan.GetComponent<TransformComponent>(shooter).Coordinates, to, out _, shooter);
    }

    private float Damage(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>().GetTotalDamage((uid, SEntMan.GetComponent<DamageableComponent>(uid))).Float();
    }

    /// <summary>
    /// Down from a roof and up onto it: a bullet gets through open air, and not through a wall by either end of the way
    /// </summary>
    [TestCase(true, null, false, true)]
    [TestCase(true, 10.5f, false, false)]
    [TestCase(true, 1.5f, true, false)]
    [TestCase(false, null, false, true)]
    [TestCase(false, 9.5f, false, false)]
    public async Task ShotBetweenLevelsTest(bool down, float? wall, bool wallAbove, bool hits)
    {
        EntityUid target = default;
        await Server.WaitPost(() =>
        {
            MakeLevels();
            var shooter = Spawn("ST14ShootingDummy", down ? _upper : _lower, down ? 0.5f : 12.5f);
            target = Spawn("ST14ShootingDummy", down ? _lower : _upper, down ? 12.5f : 0.5f);
            if (wall is { } x)
                Spawn("WallSolid", wallAbove ? _upper : _lower, x);

            Fire(Spawn("ST14ShootingTestGun", down ? _upper : _lower, 0.5f), shooter, target, "ST14CartridgeMoritaCaseless");
        });

        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() => Assert.That(Damage(target) > 0f, Is.EqualTo(hits)));
    }

    /// <summary>
    /// The one who stands on stairs is not hit through a wall of the same level
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task HigherTargetBehindWallTest(bool wall, bool hits)
    {
        EntityUid target = default;
        await Server.WaitPost(() =>
        {
            MakeLevels();
            var shooter = Spawn("ST14ShootingDummy", _lower, 0.5f);
            target = Spawn("ST14ShootingDummy", _lower, 8.5f);
            SEntMan.System<ST14ZLevelsSystem>().SetZPosition((target, SEntMan.GetComponent<ST14ZPhysicsComponent>(target)), 0.6f);
            if (wall)
                Spawn("WallSolid", _lower, 4.5f);

            Fire(Spawn("ST14ShootingTestGun", _lower, 0.5f), shooter, target, "ST14CartridgeMoritaCaseless");
        });

        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() => Assert.That(Damage(target) > 0f, Is.EqualTo(hits)));
    }

    /// <summary>
    /// A rock face stops the bullet, unless the cursor was on the one behind it. Past him it stops the bullet again
    /// </summary>
    [TestCase(true, 4.5f, false, true)]
    [TestCase(false, 4.5f, false, false)]
    [TestCase(true, 10.5f, true, false)]
    public async Task RockWallTest(bool aimed, float rock, bool missed, bool hits)
    {
        EntityUid target = default;
        EntityUid behind = default;
        await Server.WaitPost(() =>
        {
            MakeLevels();
            var shooter = Spawn("ST14ShootingDummy", _lower, 0.5f);
            target = Spawn("ST14ShootingDummy", _lower, 8.5f);
            behind = Spawn("ST14ShootingDummy", _lower, 12.5f);
            // the bullet went by him
            if (missed)
                SEntMan.System<SharedPhysicsSystem>().SetCanCollide(target, false);

            Spawn("ST14WallRockTopVerticalLongL", _lower, rock);

            Fire(Spawn("ST14ShootingTestGun", _lower, 0.5f), shooter, target, "ST14CartridgeMoritaCaseless", aimed: aimed);
        });

        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(target) > 0f, Is.EqualTo(hits));
            Assert.That(Damage(behind), Is.Zero);
        });
    }

    /// <summary>
    /// Between the levels the bullet goes as far off the line to the target as the gun threw it off the line to the cursor
    /// </summary>
    [Test]
    public async Task SpreadBetweenLevelsTest()
    {
        await Server.WaitAssertion(() =>
        {
            MakeLevels();
            var shooter = Spawn("ST14ShootingDummy", _upper, 0.5f);
            var target = Spawn("ST14ShootingDummy", _lower, 12.5f);
            var gun = Spawn("ST14ShootingTestGun", _upper, 0.5f);
            var off = Angle.FromDegrees(7).ToVec();
            var path = SEntMan.System<ST14ShotSystem>().GetPath(gun, shooter, _upper, new Vector2(0.5f, 0.5f), off, new Vector2(12.5f, 0.5f), target, 50f);

            Assert.That(path.Hit, Is.Null);
            Assert.That((path.End - path.Start).ToAngle().Degrees, Is.EqualTo(7).Within(0.1));
        });
    }

    [TestCase("ST14ShootingTestGun", 19f)]
    [TestCase("ST14ShootingTestMarksman", 38f)]
    public async Task DamageTest(string gun, float damage)
    {
        await Server.WaitAssertion(() =>
        {
            MakeLevels();
            var shooter = Spawn("ST14ShootingDummy", _lower, 0.5f);
            var target = Spawn("ST14ShootingDummy", _lower, 8.5f);
            Fire(Spawn(gun, _lower, 0.5f), shooter, target, "ST14CartridgeMoritaCaseless");

            // at once, not when the bullet has flown there
            Assert.That(Damage(target), Is.EqualTo(damage).Within(0.01f));
        });
    }

    /// <summary>
    /// The target has run away while the shot was on its way to the server: it is hit where the shooter saw it
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public async Task RunningTargetTest(bool seen, bool hits)
    {
        EntityUid shooter = default, target = default, gun = default;
        var timing = Server.ResolveDependency<IGameTiming>();
        var tick = GameTick.Zero;
        var xform = SEntMan.System<SharedTransformSystem>();
        await Server.WaitPost(() =>
        {
            MakeLevels();
            shooter = Spawn("ST14ShootingDummy", _lower, 0.5f);
            target = Spawn("ST14ShootingDummy", _lower, 8.5f);
            gun = Spawn("ST14ShootingTestGun", _lower, 0.5f);
            xform.SetLocalPosition(target, new Vector2(8.4f, 0.5f));
        });
        await Server.WaitRunTicks(2);
        await Server.WaitPost(() => tick = timing.CurTick);
        await Server.WaitRunTicks(2);

        for (var i = 1; i <= 4; i++)
        {
            var y = 0.5f + i * 0.5f;
            await Server.WaitPost(() => xform.SetLocalPosition(target, new Vector2(8.4f, y)));
            await Server.WaitRunTicks(1);
        }

        await Server.WaitAssertion(() =>
        {
            Fire(gun, shooter, target, "ST14CartridgeMoritaCaseless", seen ? tick : null);
            Assert.That(Damage(target) > 0f, Is.EqualTo(hits));
        });
    }

    /// <summary>
    /// The player who fires sees the trace in the same tick, before the server has answered, and the server fires the
    /// bullet the same way
    /// </summary>
    [Test]
    public async Task PredictedTraceTest()
    {
        EntityUid turret = default;
        await Server.WaitPost(() =>
        {
            MakeLevels();
            turret = Spawn("ST14ShootingTestTurret", _lower, 0.5f);
            Server.PlayerMan.SetAttachedEntity(ServerSession, turret);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(turret, true);
        });
        await RunTicksSync(10);

        for (var shot = 0; shot < 4; shot++)
        {
            var angle = Angle.Zero;
            await Client.WaitAssertion(() =>
            {
                var uid = CEntMan.GetEntity(SEntMan.GetNetEntity(turret));
                var before = Traces().Count;
                CEntMan.RaisePredictiveEvent(new RequestShootEvent
                {
                    Gun = CEntMan.GetNetEntity(uid),
                    Coordinates = CEntMan.GetNetCoordinates(new EntityCoordinates(CEntMan.GetComponent<TransformComponent>(uid).MapUid!.Value, new Vector2(12.5f, 0.5f))),
                    Continuous = true,
                });

                var traces = Traces();
                Assert.That(traces, Has.Count.EqualTo(before + 1), "No trace in the tick of the shot.");
                angle = CEntMan.System<SharedTransformSystem>().GetWorldRotation(traces[^1]);
            });

            await RunTicksSync(6);
            await Server.WaitAssertion(() =>
            {
                var gun = SEntMan.GetComponent<GunComponent>(turret);
                Assert.That(gun.CurrentAngle.Degrees, Is.GreaterThan(1), "The server has not fired.");
                var server = gun.CurrentAngle.Degrees * SharedST14ShotSystem.SpreadRoll(SEntMan.GetNetEntity(turret), gun.NextFire);
                Assert.That(Angle.ShortestDistance(Angle.FromDegrees(server + 90), angle).Degrees, Is.EqualTo(0).Within(0.1), "The trace is off the bullet.");
            });
        }

        List<EntityUid> Traces()
        {
            var list = new List<EntityUid>();
            var query = CEntMan.EntityQueryEnumerator<ST14TracerComponent>();
            while (query.MoveNext(out var uid, out _))
            {
                list.Add(uid);
            }

            list.Sort();
            return list;
        }
    }

    /// <summary>
    /// Full strength near the barrel, less far away
    /// </summary>
    [TestCase(8.5f, 19f)]
    [TestCase(40.5f, 7.6f)]
    public async Task DamageFallsWithDistanceTest(float x, float damage)
    {
        await Server.WaitAssertion(() =>
        {
            MakeLevels();
            var shooter = Spawn("ST14ShootingDummy", _lower, 0.5f);
            var target = Spawn("ST14ShootingDummy", _lower, x);
            Fire(Spawn("ST14ShootingTestGun", _lower, 0.5f), shooter, target, "ST14CartridgeMoritaCaseless");
            Assert.That(Damage(target), Is.EqualTo(damage).Within(0.01f));
        });
    }

    /// <summary>
    /// The cartridge out of the chamber must not show up on the ground while the server has not answered
    /// </summary>
    [Test]
    public async Task NoCartridgeOnTheGroundTest()
    {
        // the next cartridge is predicted into the chamber, which the engine warns about
        Pair.ClientLogHandler.FailureLevel = LogLevel.Error;
        EntityUid rifleman = default;
        await Server.WaitPost(() =>
        {
            MakeLevels();
            rifleman = Spawn("ST14ShootingTestRifleman", _lower, 0.5f);
            SEntMan.System<GunSystem>().SetBoltClosed(rifleman, SEntMan.GetComponent<ChamberMagazineAmmoProviderComponent>(rifleman), true);
            Server.PlayerMan.SetAttachedEntity(ServerSession, rifleman);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(rifleman, true);
        });
        await RunTicksSync(10);

        var fired = 0;
        for (var shot = 0; shot < 5; shot++)
        {
            await Client.WaitPost(() =>
            {
                var uid = CEntMan.GetEntity(SEntMan.GetNetEntity(rifleman));
                CEntMan.RaisePredictiveEvent(new RequestShootEvent
                {
                    Gun = CEntMan.GetNetEntity(uid),
                    Coordinates = CEntMan.GetNetCoordinates(new EntityCoordinates(CEntMan.GetComponent<TransformComponent>(uid).MapUid!.Value, new Vector2(12.5f, 0.5f))),
                    Continuous = true,
                });
            });

            for (var tick = 0; tick < 6; tick++)
            {
                await Client.WaitAssertion(() =>
                {
                    var map = CEntMan.GetEntity(SEntMan.GetNetEntity(_lower));
                    var tracers = CEntMan.EntityQueryEnumerator<ST14TracerComponent>();
                    while (tracers.MoveNext(out _, out _))
                    {
                        fired++;
                    }

                    var cartridges = CEntMan.EntityQueryEnumerator<CartridgeAmmoComponent, TransformComponent>();
                    while (cartridges.MoveNext(out var cartridge, out _, out var xform))
                    {
                        Assert.That(xform.ParentUid, Is.Not.EqualTo(map), $"{CEntMan.ToPrettyString(cartridge)} lies on the ground.");
                    }
                });
                await RunTicksSync(1);
            }
        }

        Assert.That(fired, Is.GreaterThan(0), "Nothing was fired.");
    }
}
