#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Hive;
using Content.Server._ST14.Medicine;
using Content.Server._ST14.ZLevels.Core;
using Content.Server._ST14.ZLevels.Layers;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.Medicine;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.Actions.Components;
using Content.Shared.Atmos;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.CombatMode;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.MouseRotator;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Whitelist;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The numbers of the bugs from the user's list of 2026-12-31: what weapons do to each of them, what their abilities cost, and
/// what the spitter and the shard do
/// </summary>
[TestOf(typeof(ST14BugAbilitySystem))]
public sealed class ST14BugBalanceTest : GameTest
{
    private const string Dummy = "ST14BalanceDummy";
    private const string Bullet = "ST14CartridgeMoritaCaseless";
    private const string Charge = "ST14CartridgeEPulse";
    private const string Spitter = "ST14MobBugSpitter";
    private const string Shard = "ST14MobBugShard";
    private const string Warrior = "ST14MobBugWarrior";
    private const string Tiger = "ST14MobBugTiger";
    private const string Marksman = "ST14WeaponRifleMoritaMarksman";
    private const string Shotgun = "ST14WeaponShotgun";

    /// <summary>
    /// What a bullet of the Morita does to somebody without any armour
    /// </summary>
    private const float BulletDamage = 7f;
    private const float ChargeDamage = 5f;
    private const int Magazine = 60;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: ST14BalanceDummy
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
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      5000: Dead

- type: entity
  id: ST14BalanceGun
  components:
  - type: Gun
    minAngle: 0
    maxAngle: 0
    angleIncrease: 0
";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private EntityUid _map;
    private Entity<MapGridComponent> _grid;
    private Dictionary<int, EntityUid> _levels = new();

    /// <summary>
    /// Ground to stand on, with air to breathe, or everybody on it is hurt once a second
    /// </summary>
    private async Task MakeGround(int width = 34, int height = 20, bool levels = false)
    {
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var floor = Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId;
            _map = maps.CreateMap(out var mapId);
            _grid = maps.CreateGridEntity(mapId);
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
                tiles.Add((new Vector2i(x, y), new Tile(floor)));

            maps.SetTiles(_grid, tiles);
            if (levels)
                _levels = SEntMan.System<ST14ZLayerSystem>().EnsureLayers(_map, "ST14PlanetSector");

            foreach (var level in levels ? _levels.Values.ToList() : new List<EntityUid> { _map })
            {
                var air = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
                air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
                air.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
                SEntMan.System<AtmosphereSystem>().SetMapAtmosphere(level, false, air);
            }
        });
    }

    private EntityUid Put(string proto, float x, float y, int level = 0)
    {
        return SEntMan.SpawnAttachedTo(proto, new EntityCoordinates(level == 0 ? _grid.Owner : _levels[level], x, y));
    }

    /// <summary>
    /// Somebody on top of a wall
    /// </summary>
    private EntityUid PutOnTop(string proto, float x, float y)
    {
        var uid = Put(proto, x, y, level: 1);
        SEntMan.System<ST14ZLevelsSystem>().SetZPosition((uid, SComp<ST14ZPhysicsComponent>(uid)), 0.9f);
        // the ground is looked for when a body moves
        SEntMan.System<SharedTransformSystem>().SetLocalPosition(uid, new Vector2(x, y + 0.01f));
        return uid;
    }

    private EntityCoordinates At(float x, float y)
    {
        return new EntityCoordinates(_grid.Owner, x, y);
    }

    private float Damage(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>().GetTotalDamage(uid).Float();
    }

    private void Hurt(EntityUid uid, string type, float amount, bool ignoreResistances = false)
    {
        var damage = new DamageSpecifier { DamageDict = { [type] = FixedPoint2.New(amount) } };
        SEntMan.System<DamageableSystem>().TryChangeDamage(uid, damage, ignoreResistances);
    }

    /// <summary>
    /// A shot out of a gun that changes nothing about it, four tiles away
    /// </summary>
    private void Fire(EntityUid gun, EntityUid shooter, EntityUid target, string ammo, bool aimed = true)
    {
        var comp = SComp<GunComponent>(gun);
        var to = SEntMan.GetComponent<TransformComponent>(target).Coordinates;
        var from = SEntMan.GetComponent<TransformComponent>(shooter).Coordinates;
#pragma warning disable RA0002
        comp.Target = aimed ? target : null;
        comp.ShootCoordinates = to;
#pragma warning restore RA0002
        SEntMan.System<GunSystem>().Shoot((gun, comp), SEntMan.SpawnEntity(ammo, from), from, to, out _, shooter);
    }

    private float Reserve(EntityUid bug)
    {
        return SEntMan.System<ST14BugReserveSystem>().GetAmount(bug);
    }

    private void SetReserve(EntityUid bug, float amount)
    {
        SEntMan.System<ST14BugReserveSystem>().Set((bug, SComp<ST14BugReserveComponent>(bug)), amount);
    }

    private float Armor(EntityUid bug)
    {
        return SEntMan.System<ST14BugArmorSystem>().GetAmount(SComp<ST14BugArmorComponent>(bug));
    }

    private bool Use(EntityUid bug, Content.Shared.Actions.BaseActionEvent ev)
    {
        ev.Performer = bug;
        SEntMan.EventBus.RaiseLocalEvent(bug, (object) ev);
        return ev.Handled;
    }

    /// <summary>
    /// Presses the button of the plain shot
    /// </summary>
    private void Shooting(EntityUid bug)
    {
        Assert.That(Use(bug, new ST14BugShotActionEvent()), "The button of the shot does nothing.");
        Assert.That(SComp<ST14BugShooterComponent>(bug).On, "The button of the shot is not on.");
    }

    private bool Shoot(EntityUid bug, EntityCoordinates to, EntityUid? target)
    {
        return SEntMan.System<GunSystem>().AttemptShoot(bug, (bug, SComp<GunComponent>(bug)), to, target);
    }

    private List<EntityUid> Pools()
    {
        var pools = new List<EntityUid>();
        var query = SEntMan.EntityQueryEnumerator<ST14AcidPoolComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!SEntMan.IsQueuedForDeletion(uid))
                pools.Add(uid);
        }

        return pools;
    }

    private void Clear(params EntityUid[] things)
    {
        foreach (var uid in things.Concat(Pools()))
        {
            SEntMan.DeleteEntity(uid);
        }
    }

    /// <summary>
    /// Health, bullets, charges of the E-Pulse and fire, bug by bug. The plates of the warrior and the tiger wear off under the
    /// bullets, and only bullets, and grow again when nobody shoots
    /// </summary>
    [Test]
    public async Task WeaponsTest()
    {
        const float WarriorHide = 1f;
        const float TigerHide = 0.7675f;
        await MakeGround();
        var bugs = new (string Id, float Health, float Guns, float Bullet, float Charge, float Fire)[]
        {
            ("ST14MobBugQueen", 3000, 0.626f, 1f, 1f, 1.2f),
            ("ST14MobBugLarva", 100, 0.77f, 1.1f, 1.1f, 1.1f),
            (Warrior, 450, WarriorHide, 0.9f, 1f, 1f),
            (Tiger, 600, TigerHide, 0.75f, 1f, 1f),
            ("ST14MobBrainBug", 1500, 0.408f, 1.1f, 1.05f, 1.15f),
            (Spitter, 650, 0.494f, 1f, 1.1f, 0.9f),
            (Shard, 650, 0.494f, 1f, 1.1f, 1f),
        };

        EntityUid gun = default, shooter = default, warrior = default, tiger = default;
        await Server.WaitAssertion(() =>
        {
            shooter = Put(Dummy, 2.5f, 8.5f);
            gun = Put("ST14BalanceGun", 2.5f, 8.5f);
            Assert.Multiple(() =>
            {
                foreach (var (id, health, guns, bullet, charge, fire) in bugs)
                {
                    var bug = Put(id, 6.5f, 8.5f);
                    Assert.That(SEntMan.System<MobThresholdSystem>().TryGetThresholdForState(bug, MobState.Dead, out var dead), id);
                    Assert.That(dead, Is.EqualTo(FixedPoint2.New(health)), $"{id} has the wrong health.");

                    Fire(gun, shooter, bug, Bullet);
                    Assert.That(Damage(bug), Is.EqualTo(BulletDamage * guns * bullet).Within(0.03f), $"A bullet does the wrong damage to {id}.");
                    var before = Damage(bug);
                    Fire(gun, shooter, bug, Charge);
                    Assert.That(Damage(bug) - before, Is.EqualTo(ChargeDamage * guns * charge).Within(0.03f), $"A charge does the wrong damage to {id}.");
                    before = Damage(bug);
                    Hurt(bug, "Heat", 10);
                    Assert.That(Damage(bug) - before, Is.EqualTo(10f * fire).Within(0.02f), $"Fire does the wrong damage to {id}.");
                    before = Damage(bug);
                    Hurt(bug, "Slash", 10);
                    Assert.That(Damage(bug) - before, Is.EqualTo(10f).Within(0.02f), $"A blade does the wrong damage to {id}.");
                    SEntMan.DeleteEntity(bug);
                }

                // everybody else takes the charge like a bullet
                var other = Put(Dummy, 6.5f, 8.5f);
                Fire(gun, shooter, other, Charge);
                Assert.That(Damage(other), Is.EqualTo(ChargeDamage).Within(0.02f), "The charge does the wrong damage to somebody who is no bug.");
                SEntMan.DeleteEntity(other);
            });

            warrior = Put(Warrior, 6.5f, 8.5f);
            Assert.That(Wear(warrior, WarriorHide, 0.1f, 0f), Is.EqualTo(43), "The plates of the warrior hold the wrong number of bullets.");
            tiger = Put(Tiger, 6.5f, 12.5f);
            shooterTo(12.5f);
            Assert.That(Wear(tiger, TigerHide, 0.25f, 0.1f), Is.EqualTo(75), "The plates of the tiger hold the wrong number of bullets.");
            Assert.That(Armor(warrior), Is.Zero);
        });

        // not at once, and evenly after that: all of it in two minutes
        await RunSeconds(4);
        await Server.WaitAssertion(() => Assert.That(Armor(warrior), Is.Zero, "The plates grow right after a hit."));
        await RunSeconds(13);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Armor(warrior), Is.EqualTo(3f).Within(0.2f), "The plates of the warrior grow at the wrong pace.");
            Assert.That(Armor(tiger), Is.EqualTo(10f).Within(0.6f), "The plates of the tiger grow at the wrong pace.");

            // fire does not wear them off, but they stop growing
            var before = Armor(warrior);
            Hurt(warrior, "Heat", 5);
            Assert.That(Armor(warrior), Is.EqualTo(before).Within(0.05f), "Fire wears the plates off.");
        });
        await RunSeconds(3);
        await Server.WaitAssertion(() => Assert.That(Armor(warrior), Is.EqualTo(3f).Within(0.25f), "The plates grow while the bug burns."));
        return;

        void shooterTo(float y)
        {
            SEntMan.System<SharedTransformSystem>().SetCoordinates(shooter, At(2.5f, y));
        }

        // how many bullets the plates take their share of
        int Wear(EntityUid bug, float hide, float share, float broken)
        {
            for (var shot = 0; shot < 200; shot++)
            {
                var before = Damage(bug);
                Fire(gun, shooter, bug, Bullet);
                var dealt = Damage(bug) - before;
                if (Math.Abs(dealt - BulletDamage * hide * (1f - share)) < 0.03f)
                    continue;

                Assert.That(dealt, Is.EqualTo(BulletDamage * hide * (1f - broken)).Within(0.03f), "Broken plates take the wrong share.");
                return shot;
            }

            return -1;
        }
    }

    /// <summary>
    /// What a shot of each gun does to somebody without any armour and how many are in its magazine: the numbers of the user.
    /// The marksman Morita shares neither magazine nor cartridge with the other two
    /// </summary>
    [Test]
    public async Task GunsTest()
    {
        await MakeGround();
        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            var guns = new (string Id, float Damage, int Magazine)[]
            {
                ("ST14WeaponRifleMoritaRifle", 7f, Magazine),
                ("ST14WeaponRifleMoritaCarbine", 7f, Magazine),
                (Marksman, 70f, 15),
                ("ST14WeaponRifleEPulse44", 15f, 30),
                ("ST14WeaponMachineGunEPulse88", 11f, 50),
                (Shotgun, 54f, 20),
                ("ST14WeaponPistolPeacemaker", 11f, 12),
                ("ST14WeaponEngineerPistol", 11f, 12),
                ("ST14WeaponPistolEmancipator", 20f, 7),
            };

            var slots = SEntMan.System<ItemSlotsSystem>();
            var whitelists = SEntMan.System<EntityWhitelistSystem>();
            var ordinary = Put("ST14MagazineMorita", 20.5f, 3.5f);
            foreach (var (id, damage, count) in guns)
            {
                var shooter = Put(Dummy, 2.5f, 8.5f);
                var target = Put(Dummy, 3.4f, 8.5f);
                var gun = Put(id, 2.5f, 8.5f);
                Assert.That(slots.TryGetSlot(gun, "gun_magazine", out var slot) && slot!.Item != null, $"{id} comes without a magazine.");
                Assert.That(slots.TryGetSlot(gun, "gun_chamber", out var chamber), $"{id} has no chamber.");
                var magazine = SComp<BallisticAmmoProviderComponent>(slot!.Item!.Value);
                Assert.That(magazine.Capacity, Is.EqualTo(count), $"The magazine of {id} has the wrong size.");

                string ammo = magazine.Proto!.Value;
                var cartridge = Put(ammo, 20.5f, 5.5f);
                Assert.That(whitelists.IsWhitelistPass(chamber!.Whitelist, cartridge), $"What is in the magazine of {id} does not go into its chamber.");
                Assert.That(whitelists.IsWhitelistPass(slot.Whitelist, ordinary), Is.EqualTo(count == Magazine), $"The magazine of the Morita rifle and {id} go together or not, the wrong way round.");

                Fire(gun, shooter, target, ammo);
                Assert.That(Damage(target), Is.EqualTo(damage).Within(0.05f), $"A shot of {id} does the wrong damage.");
                Clear(shooter, target, gun, cartridge);
            }
        }));
    }

    /// <summary>
    /// One magazine of the marksman Morita, or of the shotgun right before its barrel, is enough for two warriors
    /// </summary>
    [TestCase(Marksman)]
    [TestCase(Shotgun)]
    public async Task TwoWarriorsTest(string id)
    {
        await MakeGround();
        await Server.WaitAssertion(() =>
        {
            var shooter = Put(Dummy, 2.5f, 8.5f);
            var gun = Put(id, 2.5f, 8.5f);
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryGetSlot(gun, "gun_magazine", out var slot) && slot!.Item != null);
            var magazine = SComp<BallisticAmmoProviderComponent>(slot!.Item!.Value);
            string ammo = magazine.Proto!.Value;
            var shots = 0;
            for (var i = 0; i < 2; i++)
            {
                var warrior = Put(Warrior, 3.6f, 8.5f);
                for (; shots < 100 && !SEntMan.System<MobStateSystem>().IsDead(warrior); shots++)
                {
                    Fire(gun, shooter, warrior, ammo);
                }

                Clear(warrior);
            }

            Assert.That(shots, Is.LessThanOrEqualTo(magazine.Capacity), $"A magazine of {id} is not enough for two warriors.");
        });
    }

    /// <summary>
    /// How many bullets of the Morita rifle each bug takes when all of them hit, there are 60 in a magazine. The tiger rages then
    /// </summary>
    [TestCase("ST14MobBugLarva", 17)]
    [TestCase("ST14MobBugWorker", 28)]
    [TestCase(Warrior, 69)]
    [TestCase(Tiger, 137)]
    [TestCase(Spitter, 189)]
    [TestCase(Shard, 189)]
    [TestCase("ST14MobBrainBug", 478)]
    [TestCase("ST14MobBugQueen", 685)]
    public async Task MagazinesTest(string id, int expected)
    {
        await MakeGround();
        await Server.WaitAssertion(() =>
        {
            var shooter = Put(Dummy, 2.5f, 8.5f);
            var gun = Put("ST14BalanceGun", 2.5f, 8.5f);
            var bug = Put(id, 6.5f, 8.5f);
            var bullets = 0;
            while (bullets < 1500 && !SEntMan.System<MobStateSystem>().IsDead(bug) && !(SEntMan.TryGetComponent(bug, out ST14LastRushComponent? rush) && rush.Active))
            {
                Fire(gun, shooter, bug, Bullet);
                bullets++;
            }

            Assert.That(bullets, Is.EqualTo(expected).Within(1), $"{id} takes the wrong number of bullets.");
        });
    }

    /// <summary>
    /// The grip, the execution, the stupor and the scream are paid for and do not happen without enough to pay with. The last
    /// rush is the longer the more stamina is left. What was spent comes back in two minutes
    /// </summary>
    [Test]
    public async Task ReservesTest()
    {
        await MakeGround();
        EntityUid warrior = default, tiger = default, brain = default, trooper = default;
        await Server.WaitAssertion(() =>
        {
            warrior = Put(Warrior, 6.5f, 8.5f);
            trooper = Put("MobHuman", 11.5f, 8.5f);
            Assert.That(Reserve(warrior), Is.EqualTo(100f));

            SetReserve(warrior, 59f);
            Assert.That(Use(warrior, new ST14BugGrabActionEvent { Target = At(11.5f, 8.5f) }), Is.False, "The warrior leaps without stamina.");
            Assert.That(SEntMan.HasComponent<ST14HiveGrabLeapComponent>(warrior), Is.False);
            Assert.That(Reserve(warrior), Is.EqualTo(59f).Within(0.01f), "A leap that did not happen cost stamina.");

            SetReserve(warrior, 100f);
            Assert.That(Use(warrior, new ST14BugGrabActionEvent { Target = At(11.5f, 8.5f) }), "The warrior does not leap.");
            Assert.That(Reserve(warrior), Is.EqualTo(40f).Within(0.01f), "The leap costs the wrong stamina.");
        });

        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ST14HiveGrabbedComponent>(trooper), "The trooper was not caught.");
            Assert.That(Use(warrior, new ST14BugGrabActionEvent()), "The warrior does not let go.");
            Assert.That(Reserve(warrior), Is.LessThan(45f), "Letting go gives the stamina back.");
            SEntMan.DeleteEntity(warrior);
            SEntMan.System<SharedTransformSystem>().SetCoordinates(trooper, At(11.5f, 8.5f));
            SEntMan.System<ST14WoundSystem>().SetTrauma(trooper, ST14BodyZone.Torso, 120);

            tiger = Put(Tiger, 12.5f, 11.5f);
            Assert.That(Reserve(tiger), Is.EqualTo(50f));
            SetReserve(tiger, 29f);
            var there = SEntMan.GetComponent<TransformComponent>(trooper).Coordinates;
            Assert.That(Use(tiger, new ST14BugExecuteActionEvent { Target = there }), Is.False, "The tiger executes without stamina.");
            SetReserve(tiger, 50f);
            Assert.That(Use(tiger, new ST14BugExecuteActionEvent { Target = there }), "The tiger does not execute.");
            Assert.That(Reserve(tiger), Is.EqualTo(20f).Within(0.01f), "The execution costs the wrong stamina.");
        });

        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(trooper), "The trooper was not executed.");
            SEntMan.DeleteEntity(tiger);

            // four seconds, and one for every whole ten
            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            foreach (var (stamina, seconds) in new[] { (0f, 4f), (9.5f, 4f), (37f, 7f), (50f, 9f) })
            {
                var dying = Put(Tiger, 12.5f, 11.5f);
                SetReserve(dying, stamina);
                Hurt(dying, "Slash", 5000);
                var rush = SComp<ST14LastRushComponent>(dying);
                Assert.That(rush.Active, "The tiger does not rage.");
                Assert.That((rush.End - now).TotalSeconds, Is.EqualTo(seconds).Within(0.01f), $"With {stamina} stamina the rush is too long or too short.");
                SEntMan.DeleteEntity(dying);
            }

            tiger = Put(Tiger, 12.5f, 11.5f);
            SetReserve(tiger, 0f);
            Hurt(tiger, "Slash", 5000);

            brain = Put("ST14MobBrainBug", 20.5f, 8.5f);
            var victim = Put("MobHuman", 22.5f, 8.5f);
            var at = At(22.5f, 8.5f);
            Assert.That(Reserve(brain), Is.EqualTo(80f));
            Assert.That(Use(brain, new ST14BrainStuporActionEvent { Target = at }), "The brain bug has no stupor.");
            Assert.That(Reserve(brain), Is.EqualTo(40f).Within(0.01f), "The stupor costs the wrong neuro.");
            Assert.That(Use(brain, new ST14BrainScreamActionEvent()), Is.False, "The brain bug screams without neuro.");
            SetReserve(brain, 60f);
            Assert.That(Use(brain, new ST14BrainScreamActionEvent()), "The brain bug does not scream.");
            Assert.That(Reserve(brain), Is.Zero.Within(0.01f), "The scream costs the wrong neuro.");
            Assert.That(Use(brain, new ST14BrainStuporActionEvent { Target = at }), Is.False, "The brain bug reaches into minds without neuro.");
        });

        await RunSeconds(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(tiger), "Without stamina the rush lasts too long.");
            Assert.That(Reserve(brain), Is.EqualTo(80f * 5f / 120f).Within(0.15f), "The neuro comes back at the wrong pace.");

            // what the user took away
            foreach (var id in new[] { "ST14MobBugLarva", Tiger, Spitter, Shard })
            {
                Assert.That(Server.ProtoMan.Index<EntityPrototype>(id).Components.ContainsKey("ST14TunnelDigger"), Is.False, $"{id} digs.");
                Assert.That(Server.ProtoMan.Index<EntityPrototype>(id).Components.ContainsKey("ST14NestPlanter"), Is.False, $"{id} grows nests.");
            }

            var fast = SComp<MovementSpeedModifierComponent>(Put(Warrior, 26.5f, 3.5f));
            foreach (var id in new[] { Tiger, Spitter, Shard })
            {
                var speed = SComp<MovementSpeedModifierComponent>(Put(id, 26.5f, 6.5f));
                Assert.That(speed.BaseSprintSpeed, Is.LessThan(fast.BaseSprintSpeed), $"{id} runs as fast as a warrior.");
                Assert.That(speed.BaseWalkSpeed, Is.LessThan(fast.BaseWalkSpeed), $"{id} walks as fast as a warrior.");
            }
        });
    }

    /// <summary>
    /// The plain spit flies past the hive and hits a trooper. The glob needs the bug to stand still, and leaves a pool on four
    /// tiles: it burns the longer the worse, puts venom into the blood, melts walls and pylons and leaves the hive alone
    /// </summary>
    [Test]
    public async Task AcidTest()
    {
        await MakeGround();
        EntityUid spitter = default, target = default, friend = default;
        await Server.WaitAssertion(() =>
        {
            spitter = Put(Spitter, 4.5f, 8.5f);
            friend = Put(Warrior, 6.5f, 8.5f);
            target = Put(Dummy, 9.5f, 8.5f);
            Assert.That(Reserve(spitter), Is.EqualTo(160f));
            Shooting(spitter);
            Assert.That(Spit(target), "The spitter does not spit.");
            Assert.That(Reserve(spitter), Is.EqualTo(155f).Within(0.01f), "The spit costs the wrong acid.");
            Assert.That(Spit(target), Is.False, "The spitter spits without a pause.");
            Assert.That(Damage(target), Is.EqualTo(8f).Within(0.01f), "The spit does not hit at once like a bullet.");
        });

        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(target), Is.EqualTo(8f).Within(0.01f), "The spit hit twice.");
            Assert.That(Damage(friend), Is.Zero, "The spit hit the hive.");
            SetReserve(spitter, 4f);
            Assert.That(Spit(target), Is.False, "The spitter spits without acid.");
            SetReserve(spitter, 160f);

            // on the move it does not even begin
            SEntMan.GetComponent<InputMoverComponent>(spitter).HeldMoveButtons = MoveButtons.Right;
            Assert.That(Lob(9.9f, 8.1f), Is.False, "The spitter gathers a glob while it walks.");
            SEntMan.GetComponent<InputMoverComponent>(spitter).HeldMoveButtons = MoveButtons.None;
            Assert.That(Lob(9.9f, 8.1f), "The spitter does not gather a glob.");
            Assert.That(Lob(9.9f, 8.1f), Is.False, "The spitter gathers two globs at once.");
        });

        // pushed aside a moment later: nothing flies and nothing is lost
        await RunSeconds(1);
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(spitter, At(4.5f, 9.5f)));
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Pools(), Is.Empty, "A glob flew off a bug that had moved.");
            Assert.That(Reserve(spitter), Is.EqualTo(160f), "A spoilt glob cost acid.");
            Assert.That(SEntMan.HasComponent<ST14LobbingComponent>(spitter), Is.False);
            Assert.That(Lob(9.9f, 8.1f), "The spitter does not gather a glob again.");
        });

        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Spit(target), Is.False, "The spitter spits with its mouth full.");
            Assert.That(Reserve(spitter), Is.EqualTo(160f), "The glob was paid before it flew.");
            Assert.That(Damage(target), Is.EqualTo(8f).Within(0.01f));
        });

        // half a second more to throw it, and a bit over one in the air
        await RunSeconds(0.8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Reserve(spitter), Is.EqualTo(85f).Within(1f), "The glob costs the wrong acid.");
            Assert.That(Pools(), Is.Empty, "The glob comes down at once.");
        });
        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(target), Is.GreaterThan(47f), "The glob did not burn the one it fell on.");
            var tiles = Pools().Select(p => SEntMan.System<SharedTransformSystem>().GetWorldPosition(p)).Select(at => new Vector2i((int) at.X, (int) at.Y)).ToHashSet();
            Assert.That(tiles, Is.EquivalentTo(new[] { new Vector2i(9, 7), new Vector2i(10, 7), new Vector2i(9, 8), new Vector2i(10, 8) }), "The pool is not two tiles by two.");
        });

        // the longer, the worse
        EntityUid trooper = default, wall = default, pylon = default, bug = default, beside = default;
        await Server.WaitPost(() =>
        {
            Clear(target, friend);
            target = Put(Dummy, 14.5f, 4.5f);
            trooper = Put("MobHuman", 15.5f, 4.5f);
            bug = Put(Warrior, 14.6f, 5.5f);
            pylon = Put("ST14EnergyPylon", 15.5f, 5.5f);
            beside = Put(Dummy, 12.5f, 4.5f);
            Spill(15f, 5f);
        });
        var last = 0f;
        var burns = new List<float>();
        for (var i = 0; i < 10; i++)
        {
            await RunSeconds(1);
            await Server.WaitPost(() =>
            {
                burns.Add(Damage(target) - last);
                last = Damage(target);
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(burns[0], Is.InRange(4f, 6f), "The first second in the pool is wrong.");
            Assert.That(burns[8], Is.InRange(11f, 14f), $"The pool does not get worse: {string.Join(", ", burns)}");
            Assert.That(burns.Zip(burns.Skip(1)).All(b => b.Second > b.First), $"The pool gets better in between: {string.Join(", ", burns)}");
            Assert.That(Damage(bug), Is.Zero, "The pool burns the hive.");
            Assert.That(Damage(beside), Is.Zero, "The pool burns beside itself.");
            Assert.That(Damage(pylon), Is.InRange(80f, 110f), "The pylon in the pool melts at the wrong pace.");
            Assert.That(Venom(trooper), Is.InRange(1f, 9f), "There is no venom in the blood of somebody who stood in the pool for long.");
            Assert.That(ST14TestDamage.Taken(SEntMan, trooper), Is.GreaterThan(40f), "The pool does not hurt a trooper.");
            Clear(target, trooper, bug, pylon, beside);

            // a wall melts by itself, however many tiles of however many pools it stands in, and slower than under a tiger
            wall = Put("ST14HellWall", 15.5f, 5.5f);
            Spill(15f, 5f);
            Spill(16f, 6f);
        });
        await RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(wall), Is.InRange(80f, 110f), "The wall melts at the wrong pace.");
            Assert.That(Pools(), Is.Not.Empty);
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() => Assert.That(Pools(), Is.Empty, "The pool does not dry up."));
        return;

        bool Spit(EntityUid at)
        {
            return Shoot(spitter, SEntMan.GetComponent<TransformComponent>(at).Coordinates, at);
        }

        bool Lob(float x, float y)
        {
            return Use(spitter, new ST14AcidLobActionEvent { Target = At(x, y) });
        }

        void Spill(float x, float y)
        {
            SEntMan.System<ST14AcidPoolSystem>().Spill(new ST14Throw(_map, new Vector2(x, y), 0f, 0, new Vector2(x, y), default, true), new Vector2(x, y), "ST14AcidPool", spitter);
        }
    }

    private float Venom(EntityUid uid)
    {
        var blood = SComp<BloodstreamComponent>(uid);
        return SEntMan.System<SharedSolutionContainerSystem>().ResolveSolution(uid, blood.BloodSolutionName, ref blood.BloodSolution, out var solution)
            ? solution.GetTotalPrototypeQuantity("ST14BugVenom").Float()
            : 0f;
    }

    /// <summary>
    /// The crushing spit: all of it into one, half into each of those beside, never more than five. A wall or a pylon near
    /// leaves only one, and if it hits the wall it is the one behind it
    /// </summary>
    [Test]
    public async Task CrushTest()
    {
        await MakeGround();
        const float whole = 50f;
        EntityUid spitter = default;
        var others = new[] { new Vector2(0f, 0.9f), new Vector2(0f, -0.9f), new Vector2(1f, 0f), new Vector2(0.8f, 0.75f), new Vector2(0.8f, -0.75f) };
        var far = new Vector2(0f, 2.2f);

        await Server.WaitPost(() => spitter = Put(Spitter, 4.5f, 8.5f));

        // alone, with somebody two tiles away
        Check(await Shoot(new[] { far }), "one", whole, 0f);
        // two
        Check(await Shoot(new[] { others[0] }), "two", whole, whole / 2f);
        // six: the last one gets away
        var six = await Shoot(others);
        Assert.That(six[0], Is.EqualTo(whole).Within(0.02f), "The one that was hit among six did not take all of it.");
        Assert.That(six.Skip(1).OrderByDescending(d => d).Select(d => MathF.Round(d, 1)), Is.EqualTo(new[] { 25f, 25f, 25f, 25f, 0f }), "Among six the damage is shared out wrong.");
        // beside a pylon, and beside a wall
        Check(await Shoot(new[] { others[0], others[1] }, "ST14EnergyPylon", new Vector2(1f, 0f)), "a pylon near", whole, 0f, 0f);
        Check(await Shoot(new[] { others[0], others[1] }, "ST14HellWall", new Vector2(1f, 0f)), "a wall near", whole, 0f, 0f);
        // behind a wall: the one right behind it takes it
        Check(await Shoot(new[] { others[0], others[2] }, "ST14HellWall", new Vector2(-1f, 0f)), "a wall before them", whole, 0f, 0f);
        await Server.WaitAssertion(() =>
        {
            SetReserve(spitter, 49f);
            Assert.That(Use(spitter, new ST14CrushSpitActionEvent { Target = At(10.5f, 8.5f) }), Is.False, "The spitter crushes without acid.");
        });
        return;

        async Task<List<float>> Shoot(Vector2[] beside, string? building = null, Vector2 where = default)
        {
            var troopers = new List<EntityUid>();
            EntityUid? built = null;
            await Server.WaitAssertion(() =>
            {
                SetReserve(spitter, 160f);
                troopers.Add(Put(Dummy, 10.5f, 8.5f));
                troopers.AddRange(beside.Select(off => Put(Dummy, 10.5f + off.X, 8.5f + off.Y)));
                if (building != null)
                    built = Put(building, 10.5f + where.X, 8.5f + where.Y);

                Assert.That(Use(spitter, new ST14CrushSpitActionEvent { Target = At(10.5f, 8.5f), Entity = troopers[0] }), "The spitter does not crush.");
                Assert.That(Reserve(spitter), Is.EqualTo(110f).Within(0.01f), "The crushing spit costs the wrong acid.");
            });
            await RunSeconds(1);
            var damage = new List<float>();
            await Server.WaitPost(() =>
            {
                damage.AddRange(troopers.Select(Damage));
                Clear(troopers.ToArray());
                if (built is { } uid)
                    SEntMan.DeleteEntity(uid);
            });
            return damage;
        }

        void Check(List<float> damage, string what, params float[] expected)
        {
            Assert.That(damage, Has.Count.EqualTo(expected.Length));
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.That(damage[i], Is.EqualTo(expected[i]).Within(0.02f), $"With {what} number {i} took the wrong damage.");
            }
        }
    }

    /// <summary>
    /// The plain shot has a button of its own. The one of the combat mode is for the claws, and from shooting it goes over to
    /// them. Only one of the two is on
    /// </summary>
    [Test]
    public async Task ShotButtonTest()
    {
        await MakeGround();
        await Server.WaitAssertion(() =>
        {
            var y = 4.5f;
            foreach (var id in new[] { Spitter, Shard })
            {
                var bug = Put(id, 4.5f, y);
                var target = Put(Dummy, 9.5f, y);
                y += 6f;
                var shooter = SComp<ST14BugShooterComponent>(bug);
                var combat = SComp<CombatModeComponent>(bug);
                Assert.That(Lit(shooter.ActionEntity) || Lit(combat.CombatToggleActionEntity), Is.False, $"{id} begins with a button on.");
                Assert.That(Fire(), Is.False, $"{id} shoots at peace.");

                Assert.That(Use(bug, new ToggleCombatActionEvent()), $"{id} has no combat mode.");
                Assert.That(combat.IsInCombatMode && Lit(combat.CombatToggleActionEntity) && !Lit(shooter.ActionEntity));
                Assert.That(Fire(), Is.False, $"{id} shoots instead of using its claws.");

                Use(bug, new ST14BugShotActionEvent());
                Assert.That(shooter.On && combat.IsInCombatMode, $"{id} does not go over from its claws to shooting.");
                Assert.That(Lit(shooter.ActionEntity) && !Lit(combat.CombatToggleActionEntity), $"The wrong button of {id} is on.");
                Assert.That(Fire(), $"{id} does not shoot.");

                Use(bug, new ToggleCombatActionEvent());
                Assert.That(!shooter.On && combat.IsInCombatMode, $"{id} does not go over from shooting to its claws.");
                Assert.That(!Lit(shooter.ActionEntity) && Lit(combat.CombatToggleActionEntity), $"The wrong button of {id} is on after shooting.");

                Use(bug, new ST14BugShotActionEvent());
                Use(bug, new ST14BugShotActionEvent());
                Assert.That(!shooter.On && !combat.IsInCombatMode && !Lit(shooter.ActionEntity) && !Lit(combat.CombatToggleActionEntity), $"{id} does not calm down.");
                continue;

                bool Fire()
                {
                    return Shoot(bug, SEntMan.GetComponent<TransformComponent>(target).Coordinates, target);
                }
            }
        });
        return;

        bool Lit(EntityUid? action)
        {
            return SComp<ActionComponent>(action!.Value).Toggled;
        }
    }

    /// <summary>
    /// The breath: a stream of acid five tiles long that burns whoever is in it, but not the hive and not behind a wall. The bug
    /// goes slower and turns it after the cursor. The toxins on the skin go on hurting outside of it for a while
    /// </summary>
    [Test]
    public async Task BreathTest()
    {
        await MakeGround();
        EntityUid spitter = default, near = default, far = default, beyond = default, behind = default, above = default,
            friend = default, trooper = default, covered = default;
        await Server.WaitAssertion(() =>
        {
            spitter = Put(Spitter, 6.5f, 8.5f);
            near = Put(Dummy, 8.5f, 8.5f);
            far = Put(Dummy, 11f, 8.5f);
            beyond = Put(Dummy, 13f, 8.5f);
            behind = Put(Dummy, 4.5f, 8.5f);
            above = Put(Dummy, 6.5f, 12f);
            friend = Put(Warrior, 9.5f, 9f);
            trooper = Put("MobHuman", 9.5f, 7.9f);

            SetReserve(spitter, 49f);
            Assert.That(Breathe(12f, 8.5f), Is.False, "The spitter breathes without acid.");
            SetReserve(spitter, 160f);
            Assert.That(Breathe(12f, 8.5f), "The spitter does not breathe.");
            Assert.That(Reserve(spitter), Is.EqualTo(110f).Within(0.01f), "The breath costs the wrong acid.");
            var speed = SComp<MovementSpeedModifierComponent>(spitter);
            Assert.That(speed.CurrentSprintSpeed, Is.EqualTo(speed.BaseSprintSpeed / 1.5f).Within(0.01f), "The bug does not go 1.5 times slower.");
            Assert.That(speed.CurrentWalkSpeed, Is.EqualTo(speed.BaseWalkSpeed / 1.5f).Within(0.01f));

            // its mouth is full
            Assert.That(Breathe(12f, 8.5f), Is.False, "It breathes twice at once.");
            Assert.That(Use(spitter, new ST14AcidLobActionEvent { Target = At(12f, 8.5f) }), Is.False, "It gathers a glob while it breathes.");
            Assert.That(Use(spitter, new ST14CrushSpitActionEvent { Target = At(12f, 8.5f) }), Is.False, "It crushes while it breathes.");
            Shooting(spitter);
            Assert.That(Shoot(spitter, At(8.5f, 8.5f), near), Is.False, "It spits while it breathes.");
            Use(spitter, new ST14BugShotActionEvent());
        });

        await RunSeconds(2.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(near), Is.InRange(20f, 40f), "The stream does not burn two tiles away.");
            Assert.That(Damage(far), Is.GreaterThan(9f), "The stream does not get four tiles and a half far.");
            Assert.That(Damage(beyond), Is.Zero, "The stream gets further than five tiles.");
            Assert.That(Damage(behind), Is.Zero, "The stream comes out of the back.");
            Assert.That(Damage(above), Is.Zero, "The stream goes to the side.");
            Assert.That(Damage(friend), Is.Zero, "The stream burns the hive.");
            var wounds = SComp<ST14WoundsComponent>(trooper);
            Assert.That(wounds.Wounds.Any(w => w.Kind == ST14WoundKind.Burn), "The stream leaves no burns.");
            Assert.That(wounds.Toxic, Is.GreaterThan(1f), "There are no toxins on the skin.");

            // the trooper gets out, and the cursor goes up: the bug turns after it, not at once
            SEntMan.System<SharedTransformSystem>().SetCoordinates(trooper, At(20.5f, 3.5f));
            Assert.That(SEntMan.TryGetComponent(spitter, out MouseRotatorComponent? rotator) && !rotator!.Simple4DirMode, "The stream does not follow the cursor.");
            rotator!.GoalRotation = new Vector2(0f, 1f).ToWorldAngle();
        });
        var burnt = 0f;
        await RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
        {
            var facing = SEntMan.System<SharedTransformSystem>().GetWorldRotation(spitter).ToWorldVec();
            Assert.That(facing.X, Is.InRange(0.1f, 0.99f), "The stream turns at once or not at all.");
            burnt = SComp<ST14WoundsComponent>(trooper).Toxic;
        });
        await RunSeconds(1.8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(above), Is.GreaterThan(9f), "The stream does not go where the cursor is.");
            var toxic = SComp<ST14WoundsComponent>(trooper).Toxic;
            Assert.That(toxic, Is.GreaterThan(burnt + 1f), "The toxins do nothing outside of the stream.");
            Assert.That(SEntMan.HasComponent<ST14ToxicSkinComponent>(trooper));
        });

        // five seconds, and then it is a bug like before
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ST14BreathingComponent>(spitter), Is.False, "The breath does not end.");
            Assert.That(SEntMan.HasComponent<MouseRotatorComponent>(spitter), Is.False, "The bug goes on turning after the cursor.");
            Assert.That(SEntMan.HasComponent<NoRotateOnMoveComponent>(spitter), Is.False);
            var speed = SComp<MovementSpeedModifierComponent>(spitter);
            Assert.That(speed.CurrentSprintSpeed, Is.EqualTo(speed.BaseSprintSpeed).Within(0.01f), "The bug stays slow.");
        });
        await RunSeconds(4.5f);
        var last = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ST14ToxicSkinComponent>(trooper), Is.False, "The toxins never wear off.");
            last = Damage(near);
        });
        await RunSeconds(6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ST14ToxicSkinComponent>(near), Is.False, "The toxins stay for longer than twelve seconds.");
            Assert.That(Damage(near) - last, Is.LessThan(12f));
            Clear(near, far, beyond, behind, above, friend, trooper);

            // a wall keeps it away, and what is beside the wall not
            Put("ST14HellWall", 8.5f, 8.5f);
            Put("ST14HellWall", 8.5f, 7.5f);
            Put("ST14HellWall", 8.5f, 9.5f);
            near = Put(Dummy, 7.7f, 8.5f);
            covered = Put(Dummy, 10f, 8.5f);
            SetReserve(spitter, 160f);
            Assert.That(Breathe(12f, 8.5f), "The spitter does not breathe at a wall.");
        });
        await RunSeconds(3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(near), Is.GreaterThan(19f), "The stream does not get to the foot of the wall.");
            Assert.That(Damage(covered), Is.Zero, "The stream goes through a wall.");
        });
        return;

        bool Breathe(float x, float y)
        {
            return Use(spitter, new ST14AcidBreathActionEvent { Target = At(x, y) });
        }
    }

    /// <summary>
    /// The spikes: they run ten tiles over the ground, hurt everybody on their way once and throw them down, go along the way
    /// their player has bent and stop at a wall
    /// </summary>
    [Test]
    public async Task SpikesTest()
    {
        await MakeGround();
        EntityUid shard = default, first = default, second = default, beyond = default, side = default, friend = default, trooper = default;
        await Server.WaitAssertion(() =>
        {
            shard = Put(Shard, 4.5f, 8.5f);
            first = Put(Dummy, 7.5f, 8.7f);
            friend = Put(Warrior, 9f, 8.5f);
            trooper = Put("MobHuman", 10.5f, 8.4f);
            second = Put(Dummy, 14f, 8.5f);
            beyond = Put(Dummy, 16f, 8.5f);
            side = Put(Dummy, 9.5f, 10.5f);

            SetReserve(shard, 49f);
            Assert.That(Strike(12f, 8.5f), Is.False, "It strikes without shards.");
            SetReserve(shard, 100f);
            Assert.That(Strike(12f, 8.5f), "It does not strike the ground.");
            Assert.That(Reserve(shard), Is.EqualTo(50f).Within(0.01f), "The spikes cost the wrong number of shards.");
            Assert.That(Strike(12f, 8.5f), Is.False, "It strikes twice at once.");
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(first), Is.EqualTo(45f).Within(0.01f), "The spikes do not get whoever is near.");
            Assert.That(Damage(second), Is.Zero, "The spikes are everywhere at once.");
        });
        // for a second, and they got there two thirds of a second after the blow
        await RunSeconds(0.6f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<KnockedDownComponent>(trooper), "The spikes do not throw a trooper down."));
        await RunSeconds(0.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(first), Is.EqualTo(45f).Within(0.01f), "The spikes hurt somebody twice.");
            Assert.That(Damage(second), Is.EqualTo(45f).Within(0.01f), "The spikes do not get ten tiles far.");
            Assert.That(Damage(beyond), Is.Zero, "The spikes get too far.");
            Assert.That(Damage(side), Is.Zero, "The spikes hurt beside their way.");
            Assert.That(Damage(friend), Is.Zero, "The spikes hurt the hive.");
            Assert.That(ST14TestDamage.Taken(SEntMan, trooper), Is.GreaterThan(20f), "The spikes do not hurt a trooper.");
            Assert.That(SEntMan.HasComponent<ST14SpikeWaveComponent>(shard), Is.False, "The spikes never stop.");

            // whoever walks into them while they stand is hurt too
            SEntMan.System<SharedTransformSystem>().SetCoordinates(side, At(13.9f, 8.5f));
        });
        await RunSeconds(0.3f);
        await Server.WaitAssertion(() => Assert.That(Damage(side), Is.EqualTo(45f).Within(0.01f), "Standing spikes hurt nobody."));

        // bent to the left before, as far as it goes: past the one straight ahead, round to the one on the side
        await RunSeconds(3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Spikes(), Is.Zero, "The spikes stay in the ground for ever.");
            Clear(first, second, beyond, side, friend, trooper);
            first = Put(Dummy, 13.5f, 8.5f);
            // half a circle ten tiles long
            var radius = 10f / MathF.PI;
            side = Put(Dummy, 4.5f + radius, 8.5f + radius);
            second = Put(Dummy, 4.8f, 8.5f + radius * 2f);
            SetReserve(shard, 100f);
            SComp<ST14GroundSpikesComponent>(shard).Bend = 5f;
            Assert.That(Strike(12f, 8.5f));
        });
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(first), Is.Zero, "The way of the spikes does not bend.");
            Assert.That(Damage(side), Is.EqualTo(45f).Within(0.01f), "The way of the spikes bends to the wrong place.");
            Assert.That(Damage(second), Is.EqualTo(45f).Within(0.01f), "The bent way of the spikes is too short.");
            Clear(first, side, second);

            // a wall stops them, and right before a wall there is no room for them
            Put("ST14HellWall", 9.5f, 8.5f);
            Put("ST14HellWall", 9.5f, 7.5f);
            Put("ST14HellWall", 9.5f, 9.5f);
            first = Put(Dummy, 8.5f, 8.5f);
            second = Put(Dummy, 11f, 8.5f);
            SetReserve(shard, 100f);
            Assert.That(Strike(12f, 8.5f));
        });
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(first), Is.EqualTo(45f).Within(0.01f), "The spikes do not get to the foot of the wall.");
            Assert.That(Damage(second), Is.Zero, "The spikes go through a wall.");
            SEntMan.System<SharedTransformSystem>().SetCoordinates(shard, At(8.3f, 8.5f));
            SetReserve(shard, 100f);
            Assert.That(Strike(12f, 8.5f), Is.False, "The spikes come out of a wall.");
            Assert.That(Reserve(shard), Is.EqualTo(100f), "Spikes that did not come cost shards.");
            Assert.That(Strike(2f, 8.5f), "The spikes do not run away from the wall.");
        });
        return;

        bool Strike(float x, float y)
        {
            return Use(shard, new ST14GroundSpikesActionEvent { Target = At(x, y) });
        }

        int Spikes()
        {
            var count = 0;
            var query = SEntMan.EntityQueryEnumerator<ST14SpikesComponent>();
            while (query.MoveNext(out _))
                count++;

            return count;
        }
    }

    /// <summary>
    /// The shard: a shot a second for two shards, three volleys on the place it was pointed at, and shards to all sides
    /// </summary>
    [Test]
    public async Task ShardsTest()
    {
        await MakeGround();
        EntityUid shard = default, target = default, friend = default, away = default;
        await Server.WaitAssertion(() =>
        {
            shard = Put(Shard, 4.5f, 8.5f);
            target = Put(Dummy, 10.5f, 8.5f);
            Assert.That(Reserve(shard), Is.EqualTo(100f));
            Shooting(shard);
            Assert.That(Shoot(shard, At(10.5f, 8.5f), target), "The shard does not shoot.");
            Assert.That(Reserve(shard), Is.EqualTo(98f).Within(0.01f), "The shot costs the wrong number of shards.");
            Assert.That(Shoot(shard, At(10.5f, 8.5f), target), Is.False, "The shard shoots without a pause.");
        });
        await RunSeconds(1.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(target), Is.EqualTo(16f).Within(0.01f), "The shot did not hit.");
            Assert.That(Shoot(shard, At(10.5f, 8.5f), target), "The shard does not shoot once a second.");
        });
        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(target), Is.EqualTo(32f).Within(0.01f), "The second shot did not hit.");
            Clear(target);

            // down from above, past everything on the way
            SetReserve(shard, 79f);
            Assert.That(Use(shard, new ST14ShardRainActionEvent { Target = At(16.5f, 8.5f) }), Is.False, "It rains without shards.");
            SetReserve(shard, 100f);
            target = Put(Dummy, 16.5f, 8.5f);
            friend = Put(Warrior, 16.5f, 9.4f);
            away = Put(Dummy, 10.5f, 8.5f);
            Assert.That(Use(shard, new ST14ShardRainActionEvent { Target = At(16.5f, 8.5f) }), "It does not rain.");
            Assert.That(Reserve(shard), Is.EqualTo(20f).Within(0.01f), "The rain costs the wrong number of shards.");
        });

        // the first volley is in the air for more than a second, two more follow
        await RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(Damage(target), Is.Zero, "The shards come down at once."));
        await RunSeconds(0.8f);
        var first = 0f;
        await Server.WaitAssertion(() =>
        {
            first = Damage(target);
            Assert.That(first, Is.InRange(16f, 16f * 4), "The first volley did not come down on the place.");
        });
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(target), Is.InRange(47f, 16f * 12), "Three volleys did not come down on the place.");
            Assert.That(Damage(target), Is.GreaterThan(first));
            Assert.That(Damage(friend), Is.Zero, "The rain hurts the hive.");
            Assert.That(Damage(away), Is.Zero, "The rain hurts somebody it only flew over.");
            Clear(target, friend, away);
        });

        // further than it reaches: it comes down at the end of its way
        await Server.WaitPost(() =>
        {
            SetReserve(shard, 100f);
            target = Put(Dummy, 19.5f, 8.5f);
            Use(shard, new ST14ShardRainActionEvent { Target = At(30.5f, 8.5f) });
        });
        await RunSeconds(4f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(target), Is.GreaterThan(0f), "The rain does not end 15 tiles away.");
            Clear(target);
        });

        // to all sides
        var near = new List<EntityUid>();
        await Server.WaitAssertion(() =>
        {
            SetReserve(shard, 49f);
            Assert.That(Use(shard, new ST14ShardBurstActionEvent()), Is.False, "It scatters without shards.");
            SetReserve(shard, 100f);
            foreach (var way in new[] { new Vector2(2f, 0f), new Vector2(-2f, 0f), new Vector2(0f, 2f), new Vector2(0f, -2f) })
                near.Add(Put(Dummy, 4.5f + way.X, 8.5f + way.Y));

            away = Put(Dummy, 9.3f, 8.5f);
            Assert.That(Use(shard, new ST14ShardBurstActionEvent()), "It does not scatter.");
            Assert.That(Reserve(shard), Is.EqualTo(50f).Within(0.01f), "Scattering costs the wrong number of shards.");
        });
        await RunSeconds(1.2f);
        var half = 0f;
        await Server.WaitAssertion(() =>
        {
            half = near.Sum(Damage);
            Assert.That(near.Select(Damage), Is.All.GreaterThan(0f), "The shards do not fly to all sides.");
            Assert.That(SEntMan.HasComponent<ST14BurstingShardsComponent>(shard), "The scattering is over too soon.");
        });
        await RunSeconds(1.8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(near.Sum(Damage), Is.GreaterThan(half * 1.5f), "The scattering is over too soon.");
            Assert.That(Damage(away), Is.Zero, "The shards fly further than three tiles.");
            Assert.That(SEntMan.HasComponent<ST14BurstingShardsComponent>(shard), Is.False, "The scattering does not end.");
        });
    }

    /// <summary>
    /// On a sector with its levels: over the wall of the engineers and on top of it, and in a cave not past the rock
    /// </summary>
    [Test]
    public async Task WallsAndCavesTest()
    {
        await MakeGround(levels: true);
        EntityUid spitter = default, shard = default, wall = default, onTop = default, foot = default, behind = default;
        await Server.WaitAssertion(() =>
        {
            for (var y = 4; y < 14; y++)
            {
                var piece = Put("ST14HellWall", 10.5f, y + 0.5f);
                if (y == 8)
                    wall = piece;
            }

            spitter = Put(Spitter, 5.5f, 8.5f);
            shard = Put(Shard, 5.5f, 11.5f);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            onTop = PutOnTop(Dummy, 10.5f, 8.5f);
            foot = Put(Dummy, 9.5f, 8.5f);
            behind = Put(Dummy, 14.5f, 8.5f);
        });
        await RunSeconds(0.5f);

        // the spit at the one on top of the wall goes up to it
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(onTop).MapUid, Is.EqualTo(_levels[1]), "Nobody stands on the wall.");
            SEntMan.DeleteEntity(foot);
            Shooting(spitter);
            Assert.That(Shoot(spitter, At(10.5f, 8.5f), onTop));
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(onTop), Is.EqualTo(8f).Within(0.01f), "The spit does not reach the top of a wall.");

            // over the wall
            var arcs = SEntMan.System<ST14ArcSystem>();
            var over = arcs.Aim(spitter, new Vector2(14.5f, 8.5f), 12f);
            Assert.That(over.Lands && over.Landing.Map == _map && over.Landing.Height == 0f, "The glob does not get over a wall.");
            var up = arcs.Aim(spitter, new Vector2(10.6f, 8.6f), 12f);
            Assert.That(up.Lands && up.Landing.Map == _levels[1] && up.Landing.Holder == wall, "The glob does not fall on top of a wall.");
            Assert.That(up.Landing.Height, Is.EqualTo(0.9f).Within(0.01f));

            foot = Put(Dummy, 9.5f, 8.5f);
            Assert.That(Use(spitter, new ST14AcidLobActionEvent { Target = At(10.1f, 8.9f) }), "The spitter does not gather a glob.");
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            var pools = Pools();
            Assert.That(pools, Has.Count.EqualTo(4));
            Assert.That(pools.Count(p => SEntMan.GetComponent<TransformComponent>(p).MapUid == _levels[1]), Is.EqualTo(2), "Two quarters of the pool lie on the wall and two at its foot.");
            Assert.That(Damage(onTop), Is.GreaterThan(50f), "Nobody on top of the wall is burnt.");
            Assert.That(Damage(foot), Is.GreaterThan(4f), "Nobody at the foot of the wall is burnt.");
            Assert.That(Damage(wall), Is.InRange(10f, 40f), "The wall does not melt.");
            Assert.That(Damage(behind), Is.Zero);
            Clear(foot);

            // the rain finds those on top as well, and those behind
            Assert.That(Use(shard, new ST14ShardRainActionEvent { Target = At(10.5f, 8.5f) }), "It does not rain.");
        });
        var before = 0f;
        await Server.WaitPost(() => before = Damage(onTop));
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(onTop) - before, Is.GreaterThan(47f), "The rain does not come down on top of the wall.");
            SetReserve(shard, 100f);
            Assert.That(Use(shard, new ST14ShardRainActionEvent { Target = At(14.5f, 8.5f) }), "It does not rain.");
        });
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(behind), Is.GreaterThan(47f), "The rain does not get over the wall.");

            // right under the wall the shards off the back of the bug fly up to the one on it
            before = Damage(onTop);
            SEntMan.System<SharedTransformSystem>().SetCoordinates(shard, At(9.2f, 8.5f));
            SetReserve(shard, 100f);
            Assert.That(Use(shard, new ST14ShardBurstActionEvent()), "It does not scatter.");
        });
        await RunSeconds(5.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(onTop) - before, Is.GreaterThan(14f), "The scattered shards do not reach the top of the wall.");
            Clear(onTop, behind);

            // the wall comes down under the acid: what lay on it is gone too
            SEntMan.System<ST14AcidPoolSystem>().Spill(SEntMan.System<ST14ArcSystem>().Aim(spitter, new Vector2(10.4f, 8.6f), 12f), new Vector2(10.4f, 8.6f), "ST14AcidPool", spitter);
            Assert.That(Pools(), Is.Not.Empty);
            SEntMan.DeleteEntity(wall);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Pools().All(p => SComp<ST14AcidPoolComponent>(p).Holder != wall), "Acid hangs in the air where the wall was.");
            Clear();

            // under the ground
            var maps = SEntMan.System<SharedMapSystem>();
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            var below = _levels[-1];
            var cave = SComp<MapGridComponent>(below);
            for (var x = 2; x < 26; x++)
            for (var y = 2; y < 18; y++)
                maps.SetTile(below, cave, new Vector2i(x, y), new Tile(tiles[x is 12 or 13 && y < 12 ? "ST14FloorCaveRock" : "ST14FloorCaveRed"].TileId));

            var bug = Put(Spitter, 8.5f, 8.5f, level: -1);
            var arcs = SEntMan.System<ST14ArcSystem>();
            Assert.That(arcs.Aim(bug, new Vector2(11f, 8.5f), 12f).Lands, "The glob does not fly in a cave.");
            Assert.That(arcs.Aim(bug, new Vector2(11f, 8.5f), 12f).Landing.Map, Is.EqualTo(below), "The glob flew out of the cave.");
            var past = arcs.Aim(bug, new Vector2(17.5f, 8.5f), 12f);
            Assert.That(past.Lands, Is.False, "The glob flies through the rock.");
            Assert.That(past.End.X, Is.InRange(11f, 12f), "The way does not end at the rock.");
            Assert.That(arcs.Aim(bug, new Vector2(11.5f, 15.5f), 12f).Lands, "The glob does not fly beside the rock.");
            Assert.That(Use(bug, new ST14AcidLobActionEvent { Target = new EntityCoordinates(below, 17.5f, 8.5f) }), Is.False, "The spitter throws at the rock.");

            // a pool beside the rock does not get into it
            var pool = new List<ST14PoolTile>();
            arcs.GetPool(arcs.Aim(bug, new Vector2(11.9f, 8.1f), 12f), new Vector2(11.9f, 8.1f), pool);
            Assert.That(pool.Select(t => t.Center.X), Is.All.LessThan(12f), "The pool runs into the rock.");
            Assert.That(pool, Has.Count.EqualTo(2));

            behind = Put(Dummy, 11.5f, 8.5f, level: -1);
            Assert.That(Use(bug, new ST14CrushSpitActionEvent { Target = new EntityCoordinates(below, 11.5f, 8.5f), Entity = behind }));
        });
        await RunSeconds(1);
        EntityUid spikes = default, hidden = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(behind), Is.EqualTo(50f).Within(0.02f), "The crushing spit does not work in a cave.");

            // the rock stops the breath and the spikes
            var below = _levels[-1];
            SEntMan.DeleteEntity(behind);
            behind = Put(Dummy, 11.5f, 8.5f, level: -1);
            hidden = Put(Dummy, 14.6f, 8.5f, level: -1);
            var bug = Put(Spitter, 9.8f, 8.5f, level: -1);
            spikes = Put(Shard, 7.5f, 5.5f, level: -1);
            Assert.That(Use(bug, new ST14AcidBreathActionEvent { Target = new EntityCoordinates(below, 14.6f, 8.5f) }), "It does not breathe in a cave.");
            Assert.That(Use(spikes, new ST14GroundSpikesActionEvent { Target = new EntityCoordinates(below, 14.6f, 5.5f) }), "It does not strike in a cave.");
        });
        await RunSeconds(0.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ST14SpikeWaveComponent>(spikes), Is.False, "The spikes run through the rock.");
        });
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(behind), Is.GreaterThan(9f), "The breath does not work in a cave.");
            Assert.That(Damage(hidden), Is.Zero, "The breath goes through the rock.");

            // on top of a wall there is no ground to strike, and whoever stands up there is out of the breath at its foot
            Put("ST14HellWall", 20.5f, 8.5f);
        });
        await RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var up = PutOnTop(Shard, 20.5f, 8.5f);
            Assert.That(Use(up, new ST14GroundSpikesActionEvent { Target = At(26f, 8.5f) }), Is.False, "Spikes come out of the top of a wall.");
            SEntMan.DeleteEntity(up);
            onTop = PutOnTop(Dummy, 20.5f, 8.5f);
            Assert.That(Use(Put(Spitter, 18.5f, 8.5f), new ST14AcidBreathActionEvent { Target = At(20.5f, 8.5f) }));
        });
        await RunSeconds(2f);
        await Server.WaitAssertion(() => Assert.That(Damage(onTop), Is.Zero, "The breath gets on top of the wall."));
    }

    /// <summary>
    /// The tiger grows into either of them once the third tier is open and it has the points
    /// </summary>
    [Test]
    public async Task EvolutionTest()
    {
        await MakeGround();
        await Server.WaitAssertion(() =>
        {
            var hive = SEntMan.System<ST14HiveSystem>();
            var brain = Put("ST14MobBrainBug", 20.5f, 8.5f);
            foreach (var (caste, entity) in new[] { ("ST14CasteSpitter", Spitter), ("ST14CasteShard", Shard) })
            {
                var proto = Server.ProtoMan.Index<ST14HiveCastePrototype>(caste);
                var tiger = Put(Tiger, 6.5f, 8.5f);
                var member = SComp<ST14HiveMemberComponent>(tiger);
                hive.AddEvolutionPoints((tiger, member), 199f);
                if (caste == "ST14CasteSpitter")
                {
                    Assert.That(hive.GetStatus((tiger, member), proto), Is.EqualTo(ST14CasteStatus.TabClosed));
                    hive.AddHivePoints(120);
                    SEntMan.EventBus.RaiseLocalEvent(brain, new ST14HiveOpenTabMessage(ST14HiveTab.T3));
                }

                Assert.That(hive.GetStatus((tiger, member), proto), Is.EqualTo(ST14CasteStatus.NotEnoughPoints));
                hive.AddEvolutionPoints((tiger, member), 1f);
                Assert.That(hive.GetStatus((tiger, member), proto), Is.EqualTo(ST14CasteStatus.Available));

                var grown = hive.Evolve((tiger, member), proto);
                Assert.That(grown, Is.Not.Null);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(grown!.Value).EntityPrototype?.ID, Is.EqualTo(entity));

                var warrior = Put(Warrior, 6.5f, 12.5f);
                var small = SComp<ST14HiveMemberComponent>(warrior);
                hive.AddEvolutionPoints((warrior, small), 500f);
                Assert.That(hive.GetStatus((warrior, small), proto), Is.EqualTo(ST14CasteStatus.Unreachable), "A warrior skips the tiger.");
            }
        });
    }
}
