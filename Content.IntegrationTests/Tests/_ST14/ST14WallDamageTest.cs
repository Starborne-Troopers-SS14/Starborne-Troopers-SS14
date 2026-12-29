#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.Client._ST14.Hellwalls;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Construction;
using Content.Server._ST14.ZLevels.Core;
using Content.Server._ST14.ZLevels.Layers;
using Content.Server.Destructible;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._ST14.Construction.Components;
using Content.Shared._ST14.Hellwalls;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Prying.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The bugs break down the walls, stairs and gates of the engineers, and nobody else does
/// </summary>
[TestOf(typeof(ST14BreakableWallComponent))]
public sealed class ST14WallDamageTest : GameTest
{
    private const string Wall = "ST14HellWall";
    private const string Stairs = "ST14HellStairs";
    private const string Gate = "ST14HellGate";
    private const string Warrior = "ST14MobBugWarrior";
    private const string Tiger = "ST14MobBugTiger";
    private const string Trooper = "MobHuman";

    /// <summary>
    /// The levels a test builds stay on the server, see ST14ZLayersTest
    /// </summary>
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private Dictionary<int, EntityUid> _levels = default!;
    private Entity<MapGridComponent> _grid;

    private void MakeSector(int width = 24, int height = 20)
    {
        var maps = SEntMan.System<SharedMapSystem>();
        var floor = Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId;
        var mapUid = maps.CreateMap(out var mapId);
        _grid = maps.CreateGridEntity(mapId);
        var tiles = new List<(Vector2i, Tile)>();
        for (var x = 0; x < width; x++)
        for (var y = 0; y < height; y++)
            tiles.Add((new Vector2i(x, y), new Tile(floor)));

        maps.SetTiles(_grid, tiles);
        _levels = SEntMan.System<ST14ZLayerSystem>().EnsureLayers(mapUid, "ST14PlanetSector");
    }

    private EntityUid Put(string proto, float x, float y, Direction facing = Direction.South, int level = 0)
    {
        var at = new EntityCoordinates(level == 0 ? _grid.Owner : _levels[level], x, y);
        return SEntMan.SpawnAttachedTo(proto, at, rotation: facing.ToAngle());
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

    private bool Strike(EntityUid attacker, EntityUid target)
    {
        var melee = SEntMan.System<SharedMeleeWeaponSystem>();
        SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(attacker, true);
        return melee.TryGetWeapon(attacker, out var weapon, out var comp) && melee.AttemptLightAttack(attacker, weapon, comp, target);
    }

    private float Damage(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>().GetTotalDamage(uid).Float();
    }

    /// <summary>
    /// How much damage brings it down, see walls_durability.yml
    /// </summary>
    private float Strength(EntityUid uid)
    {
        Assert.That(SEntMan.System<DestructibleSystem>().TryGetDestroyedAt(uid, out var limit), $"Nothing brings {SEntMan.ToPrettyString(uid)} down.");
        return limit!.Value.Float();
    }

    private void Hurt(EntityUid target, float amount, EntityUid? origin)
    {
        var damage = new DamageSpecifier { DamageDict = { ["Slash"] = FixedPoint2.New(amount) } };
        SEntMan.System<DamageableSystem>().TryChangeDamage(target, damage, ignoreResistances: true, origin: origin);
    }

    private List<EntityUid> PiecesOf(EntityUid whole)
    {
        var list = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<ST14BreakableWallComponent>();
        while (query.MoveNext(out var uid, out var wall))
        {
            if (wall.Whole == whole)
                list.Add(uid);
        }

        return list;
    }

    /// <summary>
    /// How many of each piece of a wall there are on the levels of the sector
    /// </summary>
    private Dictionary<string, int> Census()
    {
        var count = new Dictionary<string, int>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var meta, out var xform))
        {
            if (meta.EntityPrototype?.ID is { } id && (id.StartsWith("ST14Hell") || id == "ST14WallRailing") &&
                xform.MapUid is { } map && _levels.ContainsValue(map))
                count[id] = count.GetValueOrDefault(id) + 1;
        }

        return count;
    }

    /// <summary>
    /// A railing stands on every tile beside high ground and nowhere else
    /// </summary>
    private void AssertRailings()
    {
        var maps = SEntMan.System<SharedMapSystem>();
        var high = new HashSet<Vector2i>();
        var ground = SEntMan.AllEntityQueryEnumerator<ST14ZLevelHighGroundComponent, TransformComponent>();
        while (ground.MoveNext(out _, out _, out var xform))
        {
            if (xform.GridUid == _grid.Owner)
                high.Add(maps.TileIndicesFor(_grid, xform.Coordinates));
        }

        var wanted = high.SelectMany(t => new[] { t + new Vector2i(1, 0), t - new Vector2i(1, 0), t + new Vector2i(0, 1), t - new Vector2i(0, 1) })
            .Where(t => !high.Contains(t))
            .ToHashSet();

        var there = new List<Vector2i>();
        var railings = SEntMan.AllEntityQueryEnumerator<ST14RailingComponent, TransformComponent>();
        while (railings.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapUid == _levels[1])
                there.Add(maps.WorldToTile(_grid, _grid, SEntMan.System<SharedTransformSystem>().GetWorldPosition(xform)));
        }

        Assert.That(there, Is.EquivalentTo(wanted));
    }

    private sealed record Siege(string Name, EntityUid[] Bugs, EntityUid Target, EntityUid Whole, float From, float To)
    {
        public TimeSpan? Began;
        public TimeSpan? Fell;
        public float Damage;
    }

    /// <summary>
    /// How long each bug needs for each thing, striking as fast as it can: a warrior alone breaks a wall in three minutes,
    /// a tiger alone in two. All at once, far enough from one another that no warrior spurs on those of another siege
    /// </summary>
    [Test]
    public async Task SiegeTest()
    {
        var sieges = new List<Siege>();
        var timing = Server.ResolveDependency<IGameTiming>();
        await Server.WaitPost(() =>
        {
            MakeSector(80, 24);

            void Add(string name, string proto, float x, float y, string bug, int bugs, float from, float to,
                Func<EntityUid, EntityUid>? piece = null, Vector2? place = null, float gone = 0f)
            {
                var whole = Put(proto, x, y);
                var target = piece?.Invoke(whole) ?? whole;
                var at = SComp<TransformComponent>(target).LocalPosition;
                // one to the south, the others round it
                var places = new[] { place ?? new Vector2(0.3f, -1.15f), new Vector2(-1.15f, 0f), new Vector2(1.15f, 0f), new Vector2(0f, 1.15f) };
                var swarm = Enumerable.Range(0, bugs).Select(i => Put(bug, at.X + places[i].X, at.Y + places[i].Y)).ToArray();
                sieges.Add(new Siege(name, swarm, target, whole, from, to));
                if (gone > 0f)
                    Hurt(whole, Strength(whole) * gone, swarm[0]);
            }

            EntityUid LastStep(EntityUid stairs) => PiecesOf(stairs).MinBy(p => SComp<TransformComponent>(p).LocalPosition.Y);
            EntityUid Flight(EntityUid stairs) => PiecesOf(stairs).MaxBy(p => SComp<TransformComponent>(p).LocalPosition.Y);
            EntityUid Near(EntityUid gate) => PiecesOf(gate).First(p => SComp<MetaDataComponent>(p).EntityPrototype!.ID == "ST14HellGatePartNear");
            EntityUid Far(EntityUid gate) => PiecesOf(gate).First(p => SComp<MetaDataComponent>(p).EntityPrototype!.ID == "ST14HellGatePartFar");

            Add("warrior, wall", Wall, 4.5f, 5.5f, Warrior, 1, 177, 183);
            Add("tiger, wall", Wall, 14.5f, 5.5f, Tiger, 1, 117, 123);
            Add("four warriors, wall", Wall, 34.5f, 5.5f, Warrior, 4, 34, 43);
            Add("warrior, stairs", Stairs, 44.5f, 5.5f, Warrior, 1, 177, 183);
            Add("tiger, the last step of stairs", Stairs, 54.5f, 7.5f, Tiger, 1, 117, 123, LastStep);
            Add("warrior on the stairs, the step it stands on", Stairs, 44.5f, 18.5f, Warrior, 1, 177, 183, LastStep, new Vector2(0f, 0.1f));
            Add("warrior on the stairs, the flight over it", Stairs, 54.5f, 18.5f, Warrior, 1, 177, 183, Flight, new Vector2(0f, -1.3f));
            Add("tiger, near side of a gate", Gate, 4.5f, 16.5f, Tiger, 1, 146, 154, Near);
            Add("tiger, far side of a gate", Gate, 14.5f, 16.5f, Tiger, 1, 146, 154, Far);
            // these would take the longest, so half of it is gone already
            Add("warrior, half a gate", Gate, 64.5f, 5.5f, Warrior, 1, 109, 116, gone: 0.5f);
            Add("brain bug, half a wall", Wall, 24.5f, 5.5f, "ST14MobBrainBug", 1, 120, 128, gone: 0.5f);
            Add("larva, wall", Wall, 24.5f, 16.5f, "ST14MobBugLarvaFed", 1, 0, 0);
            Add("trooper, wall", Wall, 34.5f, 16.5f, Trooper, 1, 0, 0);
        });

        await RunTicksSync(5);

        for (var i = 0; i < 190 * 30 && sieges.Any(s => s.To > 0 && s.Fell == null); i++)
        {
            await Server.WaitPost(() =>
            {
                foreach (var siege in sieges)
                {
                    if (siege.Fell != null)
                        continue;

                    if (SEntMan.Deleted(siege.Whole))
                    {
                        siege.Fell = timing.CurTime;
                        continue;
                    }

                    siege.Damage = Damage(siege.Whole);
                    foreach (var bug in siege.Bugs)
                    {
                        if (!SEntMan.Deleted(siege.Target) && Strike(bug, siege.Target))
                            siege.Began ??= timing.CurTime;
                    }
                }
            });
            await Server.WaitRunTicks(1);
        }

        // the times go into the output of the test, whoever changes the numbers of the walls wants to see them
        var report = new StringBuilder();
        foreach (var siege in sieges)
        {
            report.AppendLine($"{siege.Name}: {(siege.Fell is { } fell ? $"{(fell - siege.Began!.Value).TotalSeconds:F1} s" : $"stands, damage {siege.Damage}")}");
        }

        await TestContext.Out.WriteLineAsync(report.ToString());

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var siege in sieges)
                {
                    Assert.That(siege.Began, Is.Not.Null, $"{siege.Name}: nobody could strike.");
                    if (siege.To <= 0)
                    {
                        Assert.That(siege.Fell, Is.Null, $"{siege.Name}: it fell.");
                        Assert.That(siege.Damage, Is.Zero, $"{siege.Name}: it was hurt.");
                        continue;
                    }

                    Assert.That(siege.Fell, Is.Not.Null, $"{siege.Name}: it still stands, damage {siege.Damage}.");
                    if (siege.Fell is { } fell)
                        Assert.That((fell - siege.Began!.Value).TotalSeconds, Is.InRange(siege.From, siege.To), siege.Name);
                }

                // a wall is worth about as much to a bug as a pylon, it is not where a warrior grows into a tiger
                foreach (var siege in sieges.Where(s => s.Name is "warrior, wall" or "tiger, wall"))
                {
                    Assert.That(SComp<ST14HiveMemberComponent>(siege.Bugs[0]).EvolutionPoints, Is.InRange(45f, 60f), $"{siege.Name}: evolution points.");
                }
            });
        });
    }

    /// <summary>
    /// Blows, bullets and blasts of the troopers do nothing to their walls. The same blow of a bug does
    /// </summary>
    [Test]
    public async Task OnlyTheHiveBreaksWallsTest()
    {
        EntityUid wall = default, stairs = default, gate = default, trooper = default, bug = default;
        await Server.WaitPost(() =>
        {
            MakeSector();
            wall = Put(Wall, 4.5f, 10.5f);
            stairs = Put(Stairs, 9.5f, 10.5f);
            gate = Put(Gate, 15.5f, 10.5f);
            trooper = Put(Trooper, 4.5f, 9.4f);
            bug = Put(Warrior, 20.5f, 3.5f);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var things = new[] { wall, stairs, gate }.Concat(PiecesOf(stairs)).Concat(PiecesOf(gate)).ToArray();
            Assert.That(things, Has.Length.EqualTo(3 + 3 + 2));
            foreach (var thing in things)
            {
                Hurt(thing, 100, trooper);
                Hurt(thing, 100, null);
            }

            Assert.That(Strike(trooper, wall), "The trooper could not strike at all.");
            foreach (var x in new[] { 4.5f, 9.5f, 15.5f })
            {
                SEntMan.System<ExplosionSystem>().QueueExplosion(
                    SEntMan.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(_grid, x, 9.5f)), "Default", 200, 5, 60, trooper,
                    tileBreakScale: 0, maxTileBreak: 0, canCreateVacuum: false, addLog: false);
            }
        });
        await Server.WaitRunTicks(60);

        await Server.WaitAssertion(() =>
        {
            foreach (var thing in new[] { wall, stairs, gate })
            {
                Assert.That(SEntMan.Deleted(thing), Is.False, "Something of the troopers broke a wall.");
                Assert.That(Damage(thing), Is.Zero, $"Something of the troopers hurt {SEntMan.ToPrettyString(thing)}.");
            }

            Hurt(wall, 30, bug);
            Hurt(PiecesOf(stairs)[0], 40, bug);
            Hurt(PiecesOf(gate)[1], 50, bug);
            Assert.That(Damage(wall), Is.EqualTo(30), "A blow at a wall did not hurt it.");
            Assert.That(Damage(stairs), Is.EqualTo(40), "A blow at a step did not hurt the stairs.");
            Assert.That(Damage(gate), Is.EqualTo(50), "A blow at the side of a gate did not hurt the gate.");
        });

        // a bug on the wall, or in the caves under it, does not reach it
        EntityUid beside = default, onTop = default, below = default, outside = default;
        await Server.WaitPost(() =>
        {
            beside = Put(Wall, 5.5f, 10.5f);
            onTop = PutOnTop(Warrior, 5.4f, 10.5f);
            below = Put(Warrior, 4.5f, 9.4f, level: -1);
            outside = Put(Warrior, 5.5f, 9.3f);
        });
        await RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(onTop).MapUid, Is.EqualTo(_levels[1]), "The bug fell off the wall.");
            Strike(onTop, wall);
            Strike(onTop, beside);
            Strike(below, wall);
            Assert.That(Damage(wall), Is.EqualTo(30), "A bug reached the wall from another level.");
            Assert.That(Damage(beside), Is.Zero, "A bug reached the wall it stands on.");
            Strike(outside, beside);
            Assert.That(Damage(beside), Is.GreaterThan(0), "A bug beside the wall did not reach it.");
        });
    }

    /// <summary>
    /// A gate opens to a trooper who walks into it. A bug has to break it down: it opens neither to a bug that walks into
    /// it nor to one that pries it, and a trooper in the claws of a bug or a dead one is no key
    /// </summary>
    [Test]
    public async Task GateIsShutToBugsTest()
    {
        var doors = SEntMan.System<SharedDoorSystem>();
        var walkers = new List<(EntityUid Body, EntityUid Gate, bool Opens, string Who)>();
        var pushed = new List<(EntityUid Body, EntityUid Gate, string Who)>();
        EntityUid dragger = default;
        await Server.WaitPost(() =>
        {
            MakeSector(60, 40);
            var x = 4.5f;
            EntityUid Next(out float middle)
            {
                var gate = Put(Gate, x, 10.5f);
                // the leaves are between this tile and the one to the west of it
                middle = x - 0.5f;
                x += 7;
                return gate;
            }

            foreach (var who in new[] { Warrior, Tiger, "ST14MobBrainBug", "ST14MobBugLarvaFed", Trooper })
            {
                var gate = Next(out var middle);
                walkers.Add((Put(who, middle, 8.6f), gate, who == Trooper, who));
            }

            var first = Next(out var at);
            var caught = Put(Trooper, at, 9.3f);
            dragger = Put(Warrior, at, 8.3f);
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(dragger, caught), "The bug does not drag the trooper.");
            pushed.Add((caught, first, "a trooper dragged by a bug"));

            var second = Next(out at);
            var dead = Put(Trooper, at, 9.3f);
            SEntMan.System<MobStateSystem>().ChangeMobState(dead, MobState.Dead);
            pushed.Add((dead, second, "a dead trooper"));
        });
        await RunTicksSync(5);

        DoorState State(EntityUid gate) => SComp<DoorComponent>(gate).State;

        async Task Push(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                await Server.WaitPost(() =>
                {
                    foreach (var (body, _, _) in pushed)
                    {
                        SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(body, new Vector2(0f, 3f));
                    }
                });
                await Server.WaitRunTicks(1);
            }
        }

        // everybody walks north, into the gate
        await Server.WaitPost(() =>
        {
            foreach (var (body, _, _, _) in walkers)
            {
                SComp<InputMoverComponent>(body).HeldMoveButtons = MoveButtons.Up;
            }
        });
        await Push(5 * 30);
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var (body, gate, opens, who) in walkers)
                {
                    var y = SComp<TransformComponent>(body).LocalPosition.Y;
                    Assert.That(y, opens ? Is.GreaterThan(11.5f) : Is.InRange(8.9f, 10f), $"{who} is at {y}.");
                    Assert.That(State(gate), Is.EqualTo(opens ? DoorState.Open : DoorState.Closed), $"The gate before {who}.");
                }

                foreach (var (body, gate, who) in pushed)
                {
                    Assert.That(SComp<TransformComponent>(body).LocalPosition.Y, Is.InRange(9.3f, 10f), $"The body of {who} did not get to the gate.");
                    Assert.That(State(gate), Is.EqualTo(DoorState.Closed), $"The gate opened to {who}.");
                }
            });

            var (warrior, shut, _, _) = walkers[0];
            var (trooper, open, _, _) = walkers[^1];

            // the claws find nothing to pry, as they do on other doors, and a bug does not work the gate at all
            var pry = SEntMan.System<PryingSystem>();
            pry.TryPry(shut, warrior, out var prying, warrior);
            Assert.That(prying, Is.Null, "A bug pries the gate open.");
            var airlock = Put("Airlock", MathF.Floor(SComp<TransformComponent>(warrior).LocalPosition.X) + 0.5f, 8.5f);
            pry.TryPry(airlock, warrior, out prying, warrior);
            Assert.That(prying, Is.Not.Null, "A bug cannot pry an airlock any more.");
            SEntMan.DeleteEntity(airlock);
            SEntMan.System<SharedInteractionSystem>().InteractionActivate(warrior, shut);
            Assert.That(State(shut), Is.EqualTo(DoorState.Closed), "A bug opened the gate by hand.");

            // it can only be caught open, and a trooper can shut it before it
            Assert.That(doors.TryOpen(shut, user: trooper), "A trooper cannot open the gate.");
            Assert.That(doors.TryClose(open, user: trooper), "A trooper cannot shut the gate.");

            // whoever got out of the claws opens it again
            var caught = pushed[0].Body;
            SEntMan.System<PullingSystem>().TryStopPull(caught, SComp<PullableComponent>(caught), dragger);
            Assert.That(SComp<PullableComponent>(caught).BeingPulled, Is.False, "The bug did not let go.");
            SEntMan.System<SharedTransformSystem>().SetCoordinates(caught, new EntityCoordinates(_grid, SComp<TransformComponent>(caught).LocalPosition - new Vector2(0f, 0.7f)));
        });
        await Push(2 * 30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(walkers[0].Body).LocalPosition.Y, Is.GreaterThan(10.5f), "The bug does not get through an open gate.");
            Assert.That(State(walkers[^1].Gate), Is.EqualTo(DoorState.Closed));
            Assert.That(State(pushed[0].Gate), Is.Not.EqualTo(DoorState.Closed), "The gate does not open to a trooper the bug has let go.");
            Assert.That(State(pushed[1].Gate), Is.EqualTo(DoorState.Closed), "The gate opened to a dead trooper.");
        });
    }

    /// <summary>
    /// A broken gate goes with both its sides and stairs with all their steps, the walls beside them stay, and the railings
    /// close round what is left
    /// </summary>
    [Test]
    public async Task NothingIsLeftOfItTest()
    {
        EntityUid bug = default;
        var doomed = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            MakeSector();
            // a wall with a gate and stairs in it, and one of each standing alone
            for (var x = 2; x <= 9; x++)
            {
                if (x is not (5 or 6))
                    Put(Wall, x + 0.5f, 12.5f);
            }

            doomed.Add(Put(Gate, 6.5f, 12.5f));
            doomed.Add(Put(Stairs, 8.5f, 11.5f));
            doomed.Add(Put(Gate, 15.5f, 12.5f, Direction.East));
            doomed.Add(Put(Stairs, 19.5f, 12.5f, Direction.North));
            bug = Put(Warrior, 20.5f, 3.5f);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var before = Census();
            Assert.That(before["ST14HellGatePartNear"] + before["ST14HellGatePartFar"], Is.EqualTo(4));
            Assert.That(before["ST14HellStairsFlight"] + before["ST14HellStairsStep"], Is.EqualTo(6));
            AssertRailings();

            foreach (var thing in doomed)
            {
                Hurt(PiecesOf(thing)[1], Strength(thing), bug);
            }
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(doomed, Has.All.Matches<EntityUid>(SEntMan.Deleted));
            Assert.That(Census().Keys, Is.EquivalentTo(new[] { Wall, "ST14WallRailing" }));
            Assert.That(Census()[Wall], Is.EqualTo(6));
            AssertRailings();
        });
    }

    /// <summary>
    /// Whoever stands on a wall when it goes lands right under it and lives, even if they had not moved for so long that the
    /// physics had put them to sleep
    /// </summary>
    [Test]
    public async Task DefendersFallTest()
    {
        // what goes, how far from its middle the trooper stands, whether they came just now
        var falls = new (string Proto, float Aside, bool Awake)[]
        {
            (Wall, 0f, true),
            (Wall, 0f, false),
            (Wall, 0.3f, false),
            (Gate, 0f, false),
            (Gate, -1f, false),
            (Stairs, 0f, false),
        };
        var walls = new EntityUid[falls.Length];
        var troopers = new EntityUid[falls.Length];
        var stood = new Vector2[falls.Length];
        EntityUid bug = default;

        float Row(int i) => 4.5f + i * 6;
        void Climb(int i) => troopers[i] = PutOnTop(Trooper, 6.5f + falls[i].Aside, Row(i) + 0.1f);

        await Server.WaitPost(() =>
        {
            MakeSector(16, 42);
            for (var i = 0; i < falls.Length; i++)
            {
                for (var x = 2; x <= 10; x++)
                {
                    if (x != 6 && (falls[i].Proto != Gate || x != 5))
                        Put(Wall, x + 0.5f, Row(i));
                }

                walls[i] = Put(falls[i].Proto, 6.5f, Row(i));
            }

            bug = Put(Warrior, 14.5f, 2.5f);
        });
        await RunTicksSync(5);
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < falls.Length; i++)
            {
                if (!falls[i].Awake)
                    Climb(i);
            }
        });
        await RunTicksSync(200);
        await Server.WaitPost(() => Climb(0));
        await RunTicksSync(20);

        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < falls.Length; i++)
            {
                var xform = SComp<TransformComponent>(troopers[i]);
                var height = SComp<ST14ZPhysicsComponent>(troopers[i]);
                Assert.That(xform.MapUid, Is.EqualTo(_levels[1]), $"{falls[i]}: the trooper does not stand on the wall.");
                Assert.That(height.LocalPosition, Is.EqualTo(0.9f).Within(0.01f), falls[i].ToString());
                Assert.That(height.Sleeping, Is.EqualTo(!falls[i].Awake), $"{falls[i]}: the test does not try what it means to.");
                stood[i] = xform.LocalPosition;
            }

            foreach (var wall in walls)
            {
                Hurt(wall, Strength(wall), bug);
            }
        });
        await RunTicksSync(90);

        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            for (var i = 0; i < falls.Length; i++)
            {
                Assert.That(SEntMan.Deleted(walls[i]), falls[i].ToString());
                Assert.That(SEntMan.Deleted(troopers[i]), Is.False, falls[i].ToString());
                var xform = SComp<TransformComponent>(troopers[i]);
                var height = SComp<ST14ZPhysicsComponent>(troopers[i]);
                Assert.That(xform.MapUid, Is.EqualTo(_levels[0]), $"{falls[i]}: the trooper hangs in the air.");
                Assert.That(height.LocalPosition, Is.EqualTo(0f).Within(0.05f), falls[i].ToString());
                Assert.That((SEntMan.System<SharedTransformSystem>().GetWorldPosition(xform) - stood[i]).Length(), Is.LessThan(0.35f),
                    $"{falls[i]}: the trooper was thrown aside.");
                Assert.That(SEntMan.System<MobStateSystem>().IsDead(troopers[i]), Is.False, falls[i].ToString());
            }

            AssertRailings();
        }));
    }

    /// <summary>
    /// A saved sector keeps the damage, and what is not in the save comes back by itself: the sides of a gate, the steps,
    /// the cracks. The strength is not written into it, so walls saved before it was changed go by today's
    /// </summary>
    [Test]
    public async Task DamageIsSavedTest()
    {
        var folder = new ResPath("/ZNetworkSaves/ST14WallDamageTest");
        var shares = new Dictionary<string, float> { [Wall] = 0.3f, [Stairs] = 0.5f, [Gate] = 0.6f };
        var expected = new Dictionary<string, float>();
        await Server.WaitPost(() =>
        {
            MakeSector();
            var bug = Put(Warrior, 20.5f, 3.5f);
            Put(Wall, 3.5f, 15.5f); // a sound one
            foreach (var (id, share) in shares)
            {
                var whole = Put(id, 3.5f + expected.Count * 6, 10.5f);
                expected[id] = MathF.Round(Strength(whole) * share);
                Hurt(whole, expected[id], bug);
            }

            SEntMan.DeleteEntity(bug);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ST14ZNetworkSaveSystem>().TrySaveNetwork(_levels[0], folder));
            var text = Server.ResolveDependency<IResourceManager>().UserData.ReadAllText(folder / "z0.yml");
            Assert.That(text, Does.Contain($"Slash: {expected[Stairs]}"));
            Assert.That(text, Does.Not.Contain("Destructible"), "The strength of a wall went into the save.");
            foreach (var level in _levels.Values)
            {
                SEntMan.DeleteEntity(level);
            }
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ST14ZNetworkSaveSystem>().TryLoadNetwork(folder, out var loaded));
            _levels = loaded!.ToDictionary(kv => kv.Key, kv => kv.Value.Owner);
            Assert.That(SEntMan.System<ST14ZLevelsSystem>().TryGetLayerGrid(_levels[0], out var grid));
            _grid = grid!.Value;
            Server.ResolveDependency<IResourceManager>().UserData.Delete(folder);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var census = Census();
            Assert.That(census[Wall], Is.EqualTo(2));
            Assert.That(census["ST14HellGatePartNear"] + census["ST14HellGatePartFar"], Is.EqualTo(2), "The gate came back without its sides.");
            Assert.That(census["ST14HellStairsFlight"] + census["ST14HellStairsStep"], Is.EqualTo(3), "The stairs came back without the steps.");
            AssertRailings();

            var bug = Put(Warrior, 20.5f, 3.5f);
            var wholes = new List<EntityUid>();
            var query = SEntMan.AllEntityQueryEnumerator<ST14BreakableWallComponent, MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var wall, out var meta, out var xform))
            {
                if (wall.Whole != null || xform.GridUid != _grid.Owner)
                    continue;

                wholes.Add(uid);
                var id = meta.EntityPrototype!.ID;
                var sound = id == Wall && xform.LocalPosition.Y > 15;
                Assert.That(Damage(uid), Is.EqualTo(sound ? 0 : expected[id]), id);
                Assert.That(wall.Wear, sound ? Is.Zero : Is.EqualTo(shares[id]).Within(0.01f), id);
                foreach (var piece in PiecesOf(uid))
                {
                    Assert.That(SComp<ST14BreakableWallComponent>(piece).Wear, Is.EqualTo(wall.Wear));
                }
            }

            Assert.That(wholes, Has.Count.EqualTo(4));

            // what is left of the strength is what was left before
            foreach (var uid in wholes)
            {
                var id = SComp<MetaDataComponent>(uid).EntityPrototype!.ID;
                var left = Strength(uid) - Damage(uid);
                Hurt(uid, left - 1, bug);
                Assert.That(SEntMan.IsQueuedForDeletion(uid), Is.False, id);
                Hurt(uid, 1, bug);
                Assert.That(SEntMan.IsQueuedForDeletion(uid), id);
            }
        });
    }

    /// <summary>
    /// A wall the multitool has turned into a blueprint and put up again is as broken as before
    /// </summary>
    [Test]
    public async Task MultitoolDoesNotMendTest()
    {
        await Server.WaitPost(() => MakeSector());
        await Server.WaitAssertion(() =>
        {
            var bug = Put(Warrior, 20.5f, 3.5f);
            var wall = Put(Wall, 10.5f, 10.5f);
            var built = SEntMan.AddComponent<ST14EngineerStructureComponent>(wall);
            built.Buildable = "HellWall";
            Hurt(wall, 1200, bug);

            var multitool = SEntMan.System<ST14MultitoolSystem>();
            var turn = typeof(ST14MultitoolSystem).GetMethod("TryTurnIntoBlueprint", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var args = new object?[] { new Entity<ST14EngineerStructureComponent>(wall, built), null };
            Assert.That(turn.Invoke(multitool, args), Is.True);
            var blueprint = (Entity<ST14BlueprintComponent>) args[1]!;
            Assert.That(blueprint.Comp.Damage?.GetTotal().Float(), Is.EqualTo(1200));

            var complete = typeof(ST14MultitoolSystem).GetMethod("Complete", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            complete.Invoke(multitool, new object[] { blueprint });
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var query = SEntMan.EntityQueryEnumerator<ST14BreakableWallComponent>();
            Assert.That(query.MoveNext(out var uid, out var wall));
            Assert.That(Damage(uid), Is.EqualTo(1200));
            Assert.That(wall!.Wear, Is.EqualTo(1200 / Strength(uid)).Within(0.01f));
            Assert.That(query.MoveNext(out _, out _), Is.False, "There are two walls now.");
        });
    }

    /// <summary>
    /// Where a player points and what the bug strikes: any spot of the picture counts while the wall is within reach, a wall
    /// in the way takes the blow, somebody before the wall goes first
    /// </summary>
    [Test]
    public async Task PointingTest()
    {
        EntityUid bug = default, near = default, behind = default, gate = default, stairs = default, trooper = default;
        await Server.WaitPost(() =>
        {
            MakeSector(40);
            for (var x = 4; x <= 8; x++)
            {
                var front = Put(Wall, x + 0.5f, 10.5f);
                var back = Put(Wall, x + 0.5f, 11.5f);
                if (x == 6)
                    (near, behind) = (front, back);
            }

            gate = Put(Gate, 15.5f, 10.5f);
            stairs = Put(Stairs, 22.5f, 12.5f);
            bug = Put(Warrior, 6.5f, 9.3f);
            Server.PlayerMan.SetAttachedEntity(ServerSession, bug);
        });
        await RunTicksSync(15);

        async Task Stand(float x, float y)
        {
            await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(bug, new EntityCoordinates(_grid, x, y)));
            await RunTicksSync(10);
        }

        // any piece of the wanted gate or stairs will do, a wanted piece has to be that very one
        async Task Point(float x, float y, EntityUid? wanted, string where, EntityUid? before = null)
        {
            await Client.WaitAssertion(() =>
            {
                CEntMan.System<ST14DepthSortSystem>().FrameUpdate(0.01f);
                CEntMan.System<Content.Client._ST14.HellWalls.ST14HellWallSystem>().FrameUpdate(0.01f);
                var attacker = CEntMan.GetEntity(SEntMan.GetNetEntity(bug));
                var mouse = new MapCoordinates(new Vector2(x, y), CEntMan.GetComponent<TransformComponent>(attacker).MapID);
                var clicked = before is { } somebody ? CEntMan.GetEntity(SEntMan.GetNetEntity(somebody)) : (EntityUid?) null;
                var struck = CEntMan.System<ST14WallStrikeSystem>().GetTarget(attacker, mouse, clicked, 1.5f);
                var net = struck is { } uid ? SEntMan.GetEntity(CEntMan.GetNetEntity(uid)) : (EntityUid?) null;
                var whole = net is { } hit ? SComp<ST14BreakableWallComponent>(hit).Whole : null;
                Assert.That(wanted, Is.EqualTo(net).Or.EqualTo(whole ?? net), $"{where}: {SEntMan.ToPrettyString(net)} instead of {SEntMan.ToPrettyString(wanted)}");
            });
        }

        // a wall two deep, from the south. The walkway of the front one is drawn over the tile behind it
        await Point(6.5f, 10.1f, near, "the foot of the wall");
        await Point(6.5f, 11.2f, near, "the top of its face");
        await Point(6.5f, 12.3f, near, "its walkway, too far for the claws");
        await Point(6.5f, 13.1f, near, "the walkway of the wall behind");
        await Point(6.5f, 14.5f, null, "over all of them");
        await Point(6.5f, 9.3f, null, "the ground");
        await Point(6.5f, 10.1f, near, "the wall behind its own claws", bug);

        // from the north the walkway hides the bug itself
        await Stand(6.5f, 12.7f);
        await Point(6.5f, 12.9f, behind, "the walkway from behind");

        await Stand(6.5f, 6f);
        await Point(6.5f, 10.1f, null, "a wall out of reach");

        // the gate: its leaves, its sides, the walkway over it
        var sides = PiecesOf(gate).ToDictionary(p => SComp<MetaDataComponent>(p).EntityPrototype!.ID);
        await Stand(15.7f, 9.3f);
        await Point(15f, 10.5f, gate, "the leaves of the gate");
        await Point(15.85f, 10.2f, sides["ST14HellGatePartNear"], "the near side of the gate");
        await Point(15.5f, 12f, sides["ST14HellGatePartNear"], "the walkway over the gate");
        await Stand(14.3f, 9.3f);
        await Point(14.15f, 10.2f, sides["ST14HellGatePartFar"], "the far side of the gate");

        // the stairs: from beside the steps, from their foot, from beside the landing
        await Stand(21.3f, 10.5f);
        await Point(22.5f, 11.5f, stairs, "the steps from the side");
        await Stand(22.5f, 8.3f);
        await Point(22.5f, 9.4f, stairs, "the foot of the stairs");
        await Stand(22.5f, 7.4f);
        await Point(22.5f, 9.4f, stairs, "the foot of the stairs from a step away, as far as a wall is struck from");
        await Stand(21.3f, 12.5f);
        await Point(22.5f, 13.9f, stairs, "the landing from the side");
        await Stand(22.5f, 9.6f);
        await Point(22.5f, 10.9f, stairs, "the stairs from their last step");
        await Stand(22.5f, 10.3f);
        await Point(22.5f, 11.6f, stairs, "the stairs from the middle of them");
        await Point(22.5f, 10.6f, stairs, "the step under its own claws");

        // a trooper before the wall is struck, not the wall
        await Stand(5.5f, 9.3f);
        await Server.WaitPost(() => trooper = Put(Trooper, 6.5f, 9.6f));
        await RunTicksSync(15);
        await Point(6.5f, 10f, null, "a trooper before the wall", trooper);
        await Point(6.5f, 11.6f, near, "the wall over the trooper", trooper);
    }

    /// <summary>
    /// The cracks get to the client and onto the picture, and nothing is drawn on a sound wall
    /// </summary>
    [Test]
    public async Task CracksShowTest()
    {
        EntityUid sound = default, wall = default, gate = default, stairs = default;
        await Server.WaitPost(() =>
        {
            MakeSector();
            var bug = Put(Warrior, 10.5f, 6.5f);
            sound = Put(Wall, 3.5f, 10.5f);
            wall = Put(Wall, 6.5f, 10.5f);
            gate = Put(Gate, 11.5f, 10.5f);
            stairs = Put(Stairs, 15.5f, 11.5f);
            Hurt(wall, 5, bug); // less than one blow
            Hurt(gate, 2000, bug);
            Hurt(stairs, 2000, bug);
            Server.PlayerMan.SetAttachedEntity(ServerSession, bug);
        });
        await RunTicksSync(15);

        var damaged = new List<EntityUid>();
        await Server.WaitPost(() => damaged.AddRange(new[] { wall, gate, stairs }.Concat(PiecesOf(gate)).Concat(PiecesOf(stairs))));

        await Client.WaitAssertion(() =>
        {
            CEntMan.System<ST14WallCracksSystem>().FrameUpdate(0.01f);
            SpriteComponent.Layer? Layer(EntityUid uid) =>
                CEntMan.TryGetComponent(CEntMan.GetEntity(SEntMan.GetNetEntity(uid)), out SpriteComponent? sprite) ? (SpriteComponent.Layer) sprite[0] : null;

            Assert.That(Layer(sound)!.Shader, Is.Null, "A sound wall has cracks.");
            foreach (var uid in damaged)
            {
                Assert.That(CEntMan.GetComponent<ST14BreakableWallComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(uid))).Wear, Is.GreaterThan(0f));
                // a plain step has no picture
                if (Layer(uid) is { } layer)
                    Assert.That(layer.ShaderPrototype?.Id, Is.EqualTo("ST14WallCracks"), $"No cracks on {SEntMan.ToPrettyString(uid)}.");
            }
        });

        // it is mended, by an admin
        await Server.WaitPost(() => SEntMan.System<DamageableSystem>().ClearAllDamage(wall));
        await RunTicksSync(15);
        await Client.WaitAssertion(() =>
            Assert.That(((SpriteComponent.Layer) CEntMan.GetComponent<SpriteComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(wall)))[0]).Shader, Is.Null));

        // the gate goes: bits fly on both of its tiles, and some debris stays on the ground
        int Flying() => CEntMan.EntityQuery<MetaDataComponent>().Count(meta => meta.EntityPrototype?.ID is "ST14WallChip" or "ST14WallDust");
        await Server.WaitPost(() => Hurt(gate, Strength(gate), Server.PlayerMan.Sessions.Single().AttachedEntity));
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(Flying(), Is.GreaterThan(25)));
        await Server.WaitAssertion(() =>
        {
            var debris = SEntMan.System<Content.Server.Decals.DecalSystem>().GetDecalsIntersecting(_grid, Box2.CenteredAround(new Vector2(11f, 10.5f), new Vector2(4f)));
            Assert.That(debris.Count(d => d.Decal.Id.StartsWith("ST14WallDebris")), Is.EqualTo(2));
        });
        await RunTicksSync(120);
        await Client.WaitAssertion(() => Assert.That(Flying(), Is.Zero));

        // the shader itself: the GPU compile only happens in a real client, but here the engine can parse it
        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceManager>();
            var code = resources.ContentFileReadAllText(new ResPath("/Textures/_ST14/Shaders/wall_cracks.swsl"));
            var parser = typeof(ShaderPrototype).Assembly.GetType("Robust.Client.Graphics.ShaderParser")!;
            var parse = parser.GetMethod("Parse", new[] { typeof(string), typeof(IResourceManager) })!;
            var parsed = parse.Invoke(null, new object[] { code, resources })!;
            var uniforms = (System.Collections.IDictionary) parsed.GetType().GetProperty("Uniforms")!.GetValue(parsed)!;
            Assert.That(uniforms.Keys.Cast<string>(), Is.EquivalentTo(new[] { "cracks", "wear", "frame", "middle", "cell", "mirror", "endless", "slide" }));
        });
    }
}
