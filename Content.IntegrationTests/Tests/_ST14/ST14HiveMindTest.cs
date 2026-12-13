#nullable enable
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Hive.AI;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors;
using Content.Server.GameTicking.Events;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Station.Events;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ST14Resources.Components;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.EntityEffects;
using Content.Shared.EntityEffects.Effects;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Server.Gravity;
using Content.Shared.Gravity;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The hive led by the server: its strategy, its packs, the ways it walks and that no player gets into it.
/// The Explicit one measures what a hundred bugs and more cost
/// </summary>
[TestOf(typeof(ST14HiveMindSystem))]
public sealed class ST14HiveMindTest : GameTest
{
    // a turret that does not shoot: what the hive makes of it is the question here
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: ST14HiveTestTurret
  components:
  - type: TurretTargetSettings
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.4,-0.4,0.4,0.4""
        mask: [ FullTileMask ]
        layer: [ WallLayer ]
  - type: Damageable
  - type: Injurable
    damageContainer: StructuralInorganic
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 300
      behaviors:
      - !type:DoActsBehavior
        acts: [ Destruction ]
";

    private const string Warrior = "ST14MobBugWarrior";
    private const string Wall = "WallSolid";
    private const string Solid = "WallPlastitaniumIndestructible";
    private const string Turret = "ST14HiveTestTurret";
    private static readonly ProtoId<JobPrototype> BugJob = "ST14Bug";
    private static readonly ProtoId<JobPrototype> BrainJob = "ST14BrainBug";
    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, Fresh = true };

    private ST14HiveMindSystem Hive => SEntMan.System<ST14HiveMindSystem>();

    /// <summary>
    /// A floor of its own with a fresh hive that knows nothing
    /// </summary>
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
        // a sector has it too, and without it the bugs float past everything they walk to
        var gravity = SEntMan.EnsureComponent<GravityComponent>(uid);
        SEntMan.System<GravitySystem>().EnableGravity(uid, gravity);
        gravity.Inherent = true;
        Hive.Forget();
        return uid;
    }

    private EntityUid Put(string proto, EntityUid grid, float x, float y)
    {
        return SEntMan.SpawnEntity(proto, new EntityCoordinates(grid, new Vector2(x, y)));
    }

    private Vector2 Where(EntityUid uid)
    {
        return SEntMan.GetComponent<TransformComponent>(uid).LocalPosition;
    }

    private void Hurt(EntityUid uid, float amount)
    {
        SEntMan.System<DamageableSystem>().TryChangeDamage(uid, new DamageSpecifier(Server.ProtoMan.Index(Slash), FixedPoint2.New(amount)), ignoreResistances: true);
    }

    /// <summary>
    /// Every caste, action, pack, ability and phase the settings name exists
    /// </summary>
    [Test]
    public async Task SettingsHoldTogetherTest()
    {
        await Server.WaitAssertion(() =>
        {
            foreach (var mind in Server.ProtoMan.EnumeratePrototypes<ST14HiveMindPrototype>())
            {
                Assert.That(mind.Phases, Is.Not.Empty);
                var packs = mind.Actions.SelectMany(a => a.Packs).ToHashSet();
                Assert.That(packs.Where(p => !mind.Packs.ContainsKey(p)), Is.Empty, "An action sends an unknown pack.");
                Assert.That(mind.Packs.Keys.Where(p => !packs.Contains(p)), Is.Empty, "Nothing sends a pack.");
                var actions = mind.Actions.Select(a => a.Id).ToHashSet();
                Assert.That(mind.Phases.SelectMany(p => p.ActionWeights.Keys).Where(a => !actions.Contains(a)), Is.Empty, "A phase weighs an unknown action.");
                foreach (var structure in mind.Structures)
                {
                    Assert.That(SEntMan.ComponentFactory.TryGetRegistration(structure.Component, out _), $"There is no component {structure.Component}.");
                }
            }
        });
    }

    /// <summary>
    /// The field leads round a wall through the only gap, never through a tile a bug does not fit in, and changes when the
    /// gap is closed
    /// </summary>
    [Test]
    public async Task FlowFieldGoesRoundTest()
    {
        var ground = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            ground = MakeGround(40, 24);
            for (var y = 0; y < 24; y++)
            {
                if (y is < 18 or > 20)
                    Put(Solid, ground, 20.5f, y + 0.5f);
            }
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var nav = SEntMan.System<ST14HiveNavSystem>().GetNav(ground)!;
            var goal = nav.NearestFree(new Vector2(35, 5), 3);
            var field = ST14HiveFlowField.Build(nav, new List<int> { goal }, -1);
            var at = new Vector2(5, 5);
            Assert.That(field.DistanceFrom(at), Is.GreaterThan(38f).And.LessThan(60f), "The way does not go through the gap.");

            var crossed = false;
            for (var i = 0; i < 400 && (at - new Vector2(35, 5)).Length() > 1f; i++)
            {
                Assert.That(field.TryNext(at, out var next), $"The field ends at {at}.");
                var step = next - at;
                at += step.Length() > 0.3f ? Vector2.Normalize(step) * 0.3f : step;
                Assert.That(nav.LineClear(at, at, 0.5f), $"The way leads into a wall at {at}.");
                crossed |= MathF.Abs(at.X - 20.5f) < 0.5f && at.Y is > 18f and < 21f;
            }

            Assert.That((at - new Vector2(35, 5)).Length(), Is.LessThan(1f), "The way does not lead to the goal.");
            Assert.That(crossed, "The way did not go through the gap.");

            for (var y = 18; y <= 20; y++)
            {
                Put(Solid, ground, 20.5f, y + 0.5f);
            }
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var nav = SEntMan.System<ST14HiveNavSystem>().GetNav(ground)!;
            var field = ST14HiveFlowField.Build(nav, new List<int> { nav.NearestFree(new Vector2(35, 5), 3) }, -1);
            Assert.That(float.IsPositiveInfinity(field.DistanceFrom(new Vector2(5, 5))), "The closed gap still lets the bugs through.");
        });
    }

    /// <summary>
    /// A live warrior finds its way round a wall to a trooper, kills it, and does it on its own
    /// </summary>
    [Test]
    public async Task WarriorHuntsRoundWallTest()
    {
        EntityUid ground = default, bug = default, human = default;
        await Server.WaitPost(() =>
        {
            ground = MakeGround(24, 16);
            for (var y = 0; y < 16; y++)
            {
                if (y is < 10 or > 12)
                    Put(Solid, ground, 12.5f, y + 0.5f);
            }

            bug = Put(Warrior, ground, 8, 9);
            human = Put("MobHuman", ground, 16, 12);
        });

        var mobs = SEntMan.System<MobStateSystem>();
        var dead = false;
        for (var i = 0; i < 60 && !dead; i++)
        {
            await RunTicksSync(30);
            await Server.WaitPost(() => dead = mobs.IsDead(human));
        }

        Assert.That(dead, $"The warrior at {Where(bug)} did not kill the trooper: {SEntMan.GetComponent<ST14HiveBugMindComponent>(bug).Behaviour}, {SEntMan.GetComponent<ST14HiveBugMindComponent>(bug).Facts}.");
    }

    /// <summary>
    /// The hive goes for a squad in the open with a wave. Once it knows of turrets it wants to break them or to dig under
    /// them instead, and the castes good against walls rise in its wishes
    /// </summary>
    [Test]
    public async Task StrategyAdaptsToFortificationTest()
    {
        var ground = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            ground = MakeGround(60, 40);
            for (var i = 0; i < 10; i++)
            {
                var bug = Put(Warrior, ground, 4 + i * 1.5f, 5);
                // they only look on, the test asks what the hive wants
                SEntMan.System<Content.Server.NPC.Systems.NPCSystem>().SleepNPC(bug);
            }

            for (var i = 0; i < 4; i++)
            {
                Put("MobHuman", ground, 8 + i * 1.5f, 15);
            }
        });
        await RunTicksSync(60);

        var open = new Dictionary<string, float>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Hive.KnownSquads(), Is.Not.Empty, "The bugs do not see the squad in front of them.");
            // the sleeping ones are not free, the hive is asked as if it had them
            Wake(ground);
        });
        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            open = Hive.WeighActions().ToDictionary(a => a.Id, a => a.Score);
            Assert.That(open.GetValueOrDefault("WarriorWave"), Is.GreaterThan(open.GetValueOrDefault("Siege")), "With no walls about the hive does not want a wave.");
            for (var i = 0; i < 6; i++)
            {
                Put(Turret, ground, 6 + i * 2, 12);
            }
        });
        await RunTicksSync(35);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Hive.Blackboard.Structures, Is.Not.Empty, "The hive does not see the turrets.");
            Hive.Blackboard.Phase = 2;
            var scores = Hive.WeighActions().ToDictionary(a => a.Id, a => a.Score);
            Assert.That(scores.GetValueOrDefault("WarriorWave"), Is.LessThan(scores.GetValueOrDefault("Siege")), "Turrets did not change the mind of the hive.");
            Assert.That(scores.GetValueOrDefault("Siege"), Is.GreaterThan(open.GetValueOrDefault("Siege")));
        });
    }

    private void Wake(EntityUid ground)
    {
        var bugs = SEntMan.EntityQueryEnumerator<ST14HiveBugMindComponent, TransformComponent>();
        while (bugs.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.ParentUid == ground)
                SEntMan.System<Content.Server.NPC.Systems.NPCSystem>().WakeNPC(uid);
        }
    }

    /// <summary>
    /// A pack gathers, marches and storms on its own, does not run when half of it is gone, and breaks up when nobody is left
    /// to fight
    /// </summary>
    [Test]
    public async Task PackLivesItsLifeTest()
    {
        EntityUid ground = default;
        var humans = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            ground = MakeGround(90, 24);
            for (var i = 0; i < 12; i++)
            {
                Put(Warrior, ground, 4 + i % 4 * 2, 6 + i / 4 * 2);
            }

            for (var i = 0; i < 5; i++)
            {
                humans.Add(Put("MobHuman", ground, 60 + i * 1.5f, 12));
            }

            // a scout told of them
            var area = Area(ground);
            Hive.Blackboard.Rumours.Add(new ST14HiveRumour(area, new Vector2(62, 12), 5, TimeSpan.FromHours(1)));
        });

        var seen = new List<ST14HivePackState>();
        ST14HivePack? pack = null;
        var killed = false;
        for (var i = 0; i < 1500; i++)
        {
            await RunTicksSync(3);
            var over = false;
            await Server.WaitPost(() =>
            {
                Hive.Blackboard.LastOperation = TimeSpan.FromHours(-1);
                if (pack == null && Hive.Blackboard.Rumours.Count == 0)
                    Hive.Blackboard.Rumours.Add(new ST14HiveRumour(Area(ground), new Vector2(62, 12), 5, TimeSpan.FromHours(1)));

                pack ??= Hive.Blackboard.Packs.FirstOrDefault();
                if (pack == null)
                    return;

                if (pack.Members.Count > 0 && (seen.Count == 0 || seen[^1] != pack.State))
                    seen.Add(pack.State);

                // half of the pack falls in the middle of the assault
                if (pack.State == ST14HivePackState.Assault && !killed)
                {
                    killed = true;
                    foreach (var member in pack.Members.Take(pack.Members.Count / 2).ToList())
                    {
                        Hurt(member, 1000);
                    }

                    Assert.That(pack.State, Is.EqualTo(ST14HivePackState.Assault), "The pack lost its nerve.");
                    Assert.That(pack.Members.All(m => SEntMan.GetComponent<ST14HiveBugMindComponent>(m).Behaviour != ST14HiveBugBehaviour.Retreat), "A warrior runs.");
                }

                if (humans.All(h => SEntMan.System<MobStateSystem>().IsDead(h)))
                    over = pack.Members.Count == 0;
            });

            if (over)
                break;
        }

        Assert.That(seen, Is.EqualTo(new[] { ST14HivePackState.Gathering, ST14HivePackState.Advancing, ST14HivePackState.Assault, ST14HivePackState.Scatter })
            .Or.EqualTo(new[] { ST14HivePackState.Gathering, ST14HivePackState.Advancing, ST14HivePackState.Assault }), "The pack did not live its life.");
        Assert.That(seen, Does.Contain(ST14HivePackState.Scatter), "The pack did not look for other targets when the troopers were dead.");
        Assert.That(pack!.Members, Is.Empty, "The pack did not break up.");
        await Server.WaitAssertion(() => Assert.That(humans.All(h => SEntMan.System<MobStateSystem>().IsDead(h)), "The troopers live."));
    }

    private ST14HiveArea Area(EntityUid ground)
    {
        Assert.That(Hive.TryGetArea(ground, ground, out var area, out _), "The hive does not know the ground.");
        return area!;
    }

    /// <summary>
    /// Whoever hurts the queen has the free bugs on them at once, not at the next turn of the strategy
    /// </summary>
    [Test]
    public async Task HiveDefendsQueenTest()
    {
        var queen = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var ground = MakeGround(40, 40);
            queen = Put("ST14MobBugQueen", ground, 20, 20);
            for (var i = 0; i < 6; i++)
            {
                Put(Warrior, ground, 8 + i * 2, 8);
            }
        });
        await RunTicksSync(40);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Hive.Blackboard.Operations, Is.Empty, "The hive defends itself against nobody.");
            Hurt(queen, 60);
        });
        // one tick for the strategy, its usual turn is seconds away
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var defence = Hive.Blackboard.Operations.FirstOrDefault(o => o.Action.Objective == ST14HiveObjective.Hive);
            Assert.That(defence, Is.Not.Null, "Nobody comes to the queen.");
            Assert.That(defence!.Packs.Sum(p => p.Members.Count), Is.EqualTo(6), "Not everybody near comes to the queen.");
        });
    }

    /// <summary>
    /// With nobody at the controls a queen lays, the larvae grow into warriors, and a warrior takes a resource point
    /// </summary>
    [Test]
    public async Task HiveGrowsAndTakesPointTest()
    {
        var field = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var ground = MakeGround(50, 40);
            Put("ST14MobBugQueen", ground, 12, 20);
            Put(Warrior, ground, 18, 20);
            Put(Warrior, ground, 18, 24);
            field = Put("ST14NeftField", ground, 38.5f, 20.5f);
        });

        var grown = 0;
        var held = false;
        for (var i = 0; i < 150 && (grown < 4 || !held); i++)
        {
            await RunTicksSync(30);
            await Server.WaitPost(() =>
            {
                grown = Count("ST14CasteWarrior");
                held = Hive.Blackboard.Points.Any(p => p.Field == field && p.Holder == ST14GalaxyFaction.Arachnid);
            });
        }

        Assert.That(held, "Nobody planted a nest on the resource point.");
        Assert.That(grown, Is.GreaterThanOrEqualTo(4), $"No larva became a warrior: {Count("ST14CasteLarva")} larvae, {Hive.Blackboard.Population} bugs, {Hive.Blackboard.Gathered} biomass.");
    }

    private int Count(string caste)
    {
        var count = 0;
        var bugs = SEntMan.EntityQueryEnumerator<ST14HiveBugMindComponent, ST14HiveMemberComponent>();
        while (bugs.MoveNext(out var uid, out _, out var member))
        {
            if (member.Caste?.Id == caste && !SEntMan.System<MobStateSystem>().IsDead(uid))
                count++;
        }

        return count;
    }

    /// <summary>
    /// The exit opens after the warning, the pack comes out of it behind the turrets
    /// </summary>
    [Test]
    public async Task TunnelCarriesPackTest()
    {
        var bugs = new List<EntityUid>();
        EntityUid ground = default, entrance = default;
        await Server.WaitPost(() =>
        {
            ground = MakeGround(90, 20);
            // no way on foot
            for (var y = 0; y < 20; y++)
            {
                Put(Solid, ground, 40.5f, y + 0.5f);
            }

            Put("ST14MobBugQueen", ground, 10, 10);
            for (var i = 0; i < 8; i++)
            {
                bugs.Add(Put(Warrior, ground, 16 + i % 4 * 2, 6 + i / 4 * 4));
            }

            for (var i = 0; i < 6; i++)
            {
                Put(Turret, ground, 70, 4 + i * 2);
            }
        });
        await RunTicksSync(40);

        await Server.WaitPost(() =>
        {
            var area = Area(ground);
            var data = Hive.Mind.Structures.First(s => s.Component == "TurretTargetSettings");
            var turrets = SEntMan.EntityQueryEnumerator<Content.Shared.Turrets.TurretTargetSettingsComponent, TransformComponent>();
            while (turrets.MoveNext(out var uid, out _, out var xform))
            {
                if (xform.ParentUid == ground)
                    Hive.Blackboard.Structures[uid] = new ST14HiveKnownStructure(uid, area, data) { Position = xform.LocalPosition };
            }

            Hive.Blackboard.Phase = 2;
            Hive.Blackboard.Biomass[ST14HiveBudget.Expansion] = 500;
            Hive.Blackboard.LastOperation = TimeSpan.FromHours(-1);
        });

        var through = 0;
        var late = new List<string>();
        for (var i = 0; i < 120 && through < 4; i++)
        {
            await RunTicksSync(30);
            await Server.WaitPost(() =>
            {
                if (SEntMan.EntityQuery<ST14HiveTunnelComponent>().FirstOrDefault() is { } tunnel)
                    entrance = tunnel.Owner;

                through = bugs.Count(b => Where(b).X > 42);

                // the tunnel opens in twenty seconds, ten are enough to walk to its mouth from anywhere here
                if (i == 10)
                    late = bugs.Where(b => SEntMan.GetComponent<ST14HiveBugMindComponent>(b).Pack is { } pack && (Where(b) - pack.Rally).Length() > 5f).Select(b => $"{Where(b)}").ToList();
            });
        }

        Assert.That(entrance, Is.Not.EqualTo(EntityUid.Invalid), $"The hive did not dig: {string.Join(", ", Hive.Scores.Select(s => $"{s.Key} {s.Value:0.00}"))}.");
        Assert.That(late, Is.Empty, "Some of the pack stood about instead of walking to the tunnel.");
        Assert.That(through, Is.GreaterThanOrEqualTo(4), $"The pack did not come through the tunnel: {string.Join("; ", bugs.Select(b => { var c = SEntMan.GetComponent<ST14HiveBugMindComponent>(b); return $"{Where(b)} {c.Pack?.Id} {c.Pack?.State} {c.Behaviour} led {c.Led} to {c.MoveTo} passed {c.Tunnelled != null} rally {c.Pack?.Rally}"; }))}.");
    }

    /// <summary>
    /// No job, no species, no ghost role, no sentience and no command: nobody gets to play the hive
    /// </summary>
    [Test]
    public async Task NobodyPlaysBugsTest()
    {
        await Server.WaitAssertion(() =>
        {
            var proto = Server.ProtoMan;
            var session = Pair.Player!;
            foreach (var job in new[] { BugJob, BrainJob })
            {
                Assert.That(proto.Index(job).SetPreference, Is.False, $"{job} can be wished for.");

                var allowed = new IsRoleAllowedEvent(session, new List<ProtoId<JobPrototype>> { job }, null);
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref allowed);
                Assert.That(allowed.Cancelled, $"The server lets a player take {job}.");

                var disallowed = new GetDisallowedJobsEvent(session, new HashSet<ProtoId<JobPrototype>>());
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref disallowed);
                Assert.That(disallowed.Jobs, Does.Contain(job));

                var candidates = new StationJobsGetCandidatesEvent(session.UserId, new List<ProtoId<JobPrototype>> { job });
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref candidates);
                Assert.That(candidates.Jobs, Is.Empty);
            }

            Assert.That(proto.Index(ST14CharacterSide.BugSpecies).RoundStart, Is.False, "The bug is still a species to pick.");

            // a character from before becomes a trooper
            var old = HumanoidCharacterProfile.RandomWithSpecies(HumanoidCharacterProfile.DefaultSpecies)
                .WithSpecies(ST14CharacterSide.BugSpecies)
                .WithName("Bug-123")
                .WithJobPriorities(new[] { new KeyValuePair<ProtoId<JobPrototype>, JobPriority>(BugJob, JobPriority.High) });
            old.EnsureValid(session, Server.InstanceDependencyCollection);
            Assert.That(old.Species, Is.EqualTo(HumanoidCharacterProfile.DefaultSpecies));
            Assert.That(old.JobPriorities.Keys, Does.Not.Contain(BugJob));
            Assert.That(old.Name, Is.Not.EqualTo("Bug-123"));

            var ground = MakeGround(20, 20);
            foreach (var caste in new[] { "ST14MobBugLarva", Warrior, "ST14MobBugTiger", "ST14MobBrainBug", "ST14MobBugQueen" })
            {
                var bug = Put(caste, ground, 10, 10);
                Assert.That(SEntMan.HasComponent<GhostRoleComponent>(bug), Is.False, $"{caste} is open to ghosts.");
                SEntMan.System<SharedEntityEffectsSystem>().ApplyEffect(bug, new MakeSentient());
                Assert.That(SEntMan.HasComponent<GhostRoleComponent>(bug), Is.False, $"Cognizine opens {caste} to ghosts.");
                Assert.That(SEntMan.GetComponentOrNull<ST14HiveMemberComponent>(bug)?.CanEvolve ?? false, Is.False, $"{caste} has the evolution menu.");
                SEntMan.DeleteEntity(bug);
            }
        });
    }

    /// <summary>
    /// When the initiative passes to the Arachnids, the next battle is picked with no player in command
    /// </summary>
    [Test]
    public async Task HivePicksBattleTest()
    {
        await Server.WaitAssertion(() =>
        {
            var war = SEntMan.System<ST14GalaxyWarSystem>();
            var planet = war.Planets.First();
            war.Reset(planet);
            for (var i = 0; i < 6; i++)
            {
                Assert.That(war.TryGetWar(planet, out var state, out var target));
                if (state.Turn == ST14GalaxyFaction.Arachnid)
                {
                    Assert.That(state.TargetOptions(ST14GalaxyFaction.Arachnid), Does.Contain(target), "The hive picked no fit sector.");
                    if (state.StagingOptions(target).Any())
                        Assert.That(state.StagingOptions(target), Does.Contain(war.StagingOf(planet)));
                }

                Assert.That(war.ApplyResult(planet, ST14GalaxyFaction.Federation), "The war stopped.");
            }

            war.Reset(planet);
        });
    }

    /// <summary>
    /// The hive in a real war of two rounds: it gets its queen, its brain bug and its swarm by itself, takes points of the
    /// sector, and when its turn comes walks over the edge into the sector of the battle. The bugs are saved with the sectors
    /// </summary>
    [Test]
    public async Task HiveFightsSectorWarTest()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false, Connected = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var ticker = server.System<GameTicker>();
        var sectors = server.System<ST14SectorSystem>();
        var war = server.System<ST14GalaxyWarSystem>();
        var hive = server.System<ST14HiveMindSystem>();
        var mobs = server.System<MobStateSystem>();
        var planet = string.Empty;

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, true);
            server.CfgMan.SetCVar(CCVars.GameMap, string.Empty);
            planet = war.CurrentPlanet()!;
            war.Reset(planet);
            ticker.RestartRound();
        });
        await pair.RunTicksSync(90);

        await server.WaitAssertion(() =>
        {
            var area = hive.Areas.Single(a => a.Queens.Count > 0);
            Assert.That(area.Cell, Is.EqualTo(sectors.Target), "The hive did not start in its sector.");
            Assert.That(entMan.EntityQuery<ST14BrainBugComponent>().Count(), Is.EqualTo(1), "The hive has no brain bug.");
            Assert.That(hive.Blackboard.Population, Is.GreaterThanOrEqualTo(6), "The hive has no swarm.");
            Assert.That(hive.Blackboard.Points, Is.Not.Empty, "The hive does not know the points of the sector.");
        });

        // ten minutes are enough for the nearest point
        var nests = 0;
        for (var i = 0; i < 300 && nests < 2; i++)
        {
            await pair.RunTicksSync(60);
            nests = hive.Blackboard.Points.Count(p => p.Holder == ST14GalaxyFaction.Arachnid);
        }

        await TestContext.Out.WriteLineAsync($"round one: {nests} nests of {hive.Blackboard.Points.Count}, {hive.Blackboard.Population} bugs, phase {hive.Blackboard.Phase}");
        Assert.That(nests, Is.GreaterThanOrEqualTo(2), "The hive took no points of its sector.");

        // the troopers win all the same; the hive strikes back
        await server.WaitPost(() =>
        {
            war.ApplyResult(planet, ST14GalaxyFaction.Federation);
            ticker.EndRound();
        });
        await pair.RunTicksSync(5);
        await server.WaitPost(() => ticker.RestartRound());
        await pair.RunTicksSync(90);

        var target = sectors.Target;
        await server.WaitAssertion(() =>
        {
            Assert.That(sectors.StartOf(ST14GalaxyFaction.Arachnid), Is.Not.EqualTo(target));
            Assert.That(hive.Areas.Any(a => a.Cell == sectors.Staging && a.Queens.Count > 0), "The hive has no queen where it gathers.");

            // the swarm starts behind the edge, whatever the save brought back into the target goes
            var saved = hive.Areas.Single(a => a.Cell == target);
            Assert.That(saved.Bugs, Is.Not.Empty, "The bugs were not saved with the sector.");
            Assert.That(saved.Bugs.All(b => b.Comp.Led), "The bugs that came back with the save have no mind.");

            foreach (var area in hive.Areas.Where(a => a.Cell == target).ToList())
            {
                foreach (var (uid, _) in area.Bugs.ToList())
                {
                    entMan.DeleteEntity(uid);
                }

                foreach (var (uid, _) in area.Queens.ToList())
                {
                    entMan.DeleteEntity(uid);
                }

                // and the nests with them, or there is nothing left to take
                var holders = entMan.EntityQueryEnumerator<ST14ResourcePointHolderComponent>();
                while (holders.MoveNext(out var uid, out _))
                {
                    if (hive.TryLocate(uid, out var on, out _) && on == area)
                        entMan.QueueDeleteEntity(uid);
                }
            }
        });

        var crossed = 0;
        for (var i = 0; i < 300 && crossed < 3; i++)
        {
            await pair.RunTicksSync(60);
            await server.WaitPost(() => crossed = hive.Areas.Where(a => a.Cell == target).Sum(a => a.Bugs.Count(b => !mobs.IsDead(b))));
        }

        Assert.That(crossed, Is.GreaterThanOrEqualTo(3), $"The hive does not cross into the sector of the battle: {hive.Blackboard.Population} bugs, " +
            $"{string.Join(", ", hive.Blackboard.Packs.Select(p => $"{p.Id} {p.State} {p.Members.Count}"))}; {string.Join(", ", hive.Scores.Select(s => $"{s.Key} {s.Value:0.00}"))}.");

        await server.WaitPost(() =>
        {
            war.Reset(planet);
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, false);
            server.CfgMan.SetCVar(CCVars.GameMap, "Empty");
            ticker.RestartRound();
        });
        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// What the mind costs with 150 bugs fighting 30 troopers among walls: the time of a server tick with the hive on and off
    /// </summary>
    [Test, Explicit]
    public async Task LoadTest()
    {
        await Server.WaitPost(() =>
        {
            var ground = MakeGround(160, 160);
            var random = new System.Random(14);
            for (var i = 0; i < 1200; i++)
            {
                Put(Wall, ground, random.Next(160) + 0.5f, random.Next(160) + 0.5f);
            }

            for (var i = 0; i < 3; i++)
            {
                Put("ST14MobBugQueen", ground, 20 + i * 12, 20);
            }

            Put("ST14MobBrainBug", ground, 26, 28);
            for (var i = 0; i < 150; i++)
            {
                Put(i % 5 == 0 ? "ST14MobBugTiger" : Warrior, ground, 10 + random.Next(50), 10 + random.Next(50));
            }

            for (var i = 0; i < 30; i++)
            {
                var human = Put("MobHuman", ground, 90 + random.Next(50), 90 + random.Next(50));
                // they have to last
                SEntMan.EnsureComponent<Content.Shared.Damage.Components.GodmodeComponent>(human);
            }

            for (var i = 0; i < 5; i++)
            {
                Put("ST14NeftField", ground, 30.5f + i * 22, 60.5f);
            }

            Hive.Blackboard.Rumours.Add(new ST14HiveRumour(Area(ground), new Vector2(110, 110), 30, TimeSpan.FromHours(1)));
        });

        await RunTicksSync(60);
        foreach (var on in new[] { true, true, false })
        {
            Server.CfgMan.SetCVar(ST14CVars.HiveAi, on);
            var built = Hive.FieldsBuilt;
            var times = new List<double>();
            var mind = new List<double>();
            for (var i = 0; i < 1800; i++)
            {
                await Server.WaitPost(() =>
                {
                    // the worst of it: everybody goes somewhere
                    Hive.Blackboard.LastOperation = TimeSpan.FromHours(-1);
                    Hive.Blackboard.Phase = 2;
                    Hive.Blackboard.WantedPopulation = 150;
                });
                var watch = Stopwatch.StartNew();
                await Server.WaitRunTicks(1);
                times.Add(watch.Elapsed.TotalMilliseconds);
                mind.Add(Hive.LastUpdate.TotalMilliseconds);
            }

            times.Sort();
            mind.Sort();
            await TestContext.Out.WriteLineAsync($"hive {(on ? "on" : "off")}: {Hive.Blackboard.Population} bugs, {Hive.Blackboard.Packs.Count} packs of {Hive.Blackboard.Packs.Sum(p => p.Members.Count)}, {Hive.FieldsBuilt - built} fields; " +
                $"tick avg {times.Average():0.00} ms, p50 {times[900]:0.00}, p99 {times[1780]:0.00}, max {times[^1]:0.00}; mind avg {mind.Average():0.00} ms, p50 {mind[900]:0.00}, p99 {mind[1780]:0.00}, max {mind[^1]:0.00}");
        }
    }
}
