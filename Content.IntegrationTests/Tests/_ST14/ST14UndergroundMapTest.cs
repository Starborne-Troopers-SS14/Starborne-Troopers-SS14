#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ST14.Sectors;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._ST14.Caves;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Content.Shared.CCVar;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The map of the caves: the hive knows all of it, the troopers only what one of them has seen, and nobody is ever sent
/// more than that
/// </summary>
[TestFixture]
[TestOf(typeof(ST14BattleMapSystem))]
public sealed class ST14UndergroundMapTest : GameTest
{
    private const int Size = ST14UndergroundSheet.Size;

    /// <summary>
    /// A battle with one player and the map on their screen, as a trooper at first and as a bug in the end
    /// </summary>
    [Test]
    public async Task EveryoneSeesWhatTheirSideKnowsTest()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false, Connected = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var ticker = server.System<GameTicker>();
        var sectors = server.System<ST14SectorSystem>();
        var tunnelSystem = server.System<ST14TunnelSystem>();
        var war = server.System<ST14GalaxyWarSystem>();
        var minds = server.System<MindSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var map = pair.Client.System<ST14BattleMapClientSystem>();
        var planet = string.Empty;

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

        var cell = -1;
        EntityUid below = default, trooper = default;
        ST14TunnelsComponent tunnels = default!;
        ST14TunnelGround ground = default!;
        var exits = new List<Vector2i>();
        await server.WaitAssertion(() =>
        {
            Assert.That(war.TryGetWar(planet, out _, out cell));
            below = sectors.LevelsOfCell(cell)![ST14CaveSystem.Depth];
            tunnels = entMan.GetComponent<ST14TunnelsComponent>(below);
            ground = tunnelSystem.GroundOn(below)!;

            // the hive digs when it is told to
            tunnels.Next = timing.CurTime + TimeSpan.FromHours(1);
            var passages = entMan.AllEntityQueryEnumerator<ST14CavePassageComponent, TransformComponent>();
            while (passages.MoveNext(out _, out var passage, out var xform))
            {
                if (passage.Levels > 0 && xform.MapUid == below)
                    exits.Add(xform.LocalPosition.Floored());
            }

            // an admin could ask for the map of either side
            server.ResolveDependency<IAdminManager>().DeAdmin(pair.Player!);
            trooper = pair.Player!.AttachedEntity!.Value;
            server.System<SharedGodmodeSystem>().EnableGodmode(trooper);
        });

        Assert.That(exits, Has.Count.GreaterThan(1), "The caves have no ways out.");

        // on the surface the map is what it was, and says nothing of what lies below
        var landed = entMan.GetComponent<TransformComponent>(trooper).Coordinates;
        await pair.Client.WaitPost(Toggle);
        await pair.RunTicksSync(20);
        object? terrain = null;
        for (var i = 0; i < 200 && terrain == null; i++)
        {
            // it is drawn up beside the game, that takes a moment of real time
            await Task.Delay(10);
            await pair.RunTicksSync(2);
            await pair.Client.WaitPost(() => terrain = map.SurfacePicture(cell, 2f));
        }

        await pair.RunTicksSync(40);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(terrain, Is.Not.Null, "The ground of the sector does not arrive.");
            Assert.That(map.Underground, Is.False);
            Assert.That(map.Chart(cell), Is.Null, "Somebody on the surface is told about the caves.");
            Assert.That(map.Live!.Queens, Is.Empty, "Somebody on the surface hears of the queens.");
            Assert.That(Title(), Is.EqualTo(Text("st14-battle-map-title")));
        });

        // a sector saved before there were caves is rock all through: nothing to scout, and the hive sees just that
        var body = trooper;
        await server.WaitPost(() => entMan.RemoveComponent<ST14TunnelsComponent>(below));
        await Go(new Vector2i(80, 175));
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(map.Underground, "The map does not change over in the rock.");
            Assert.That(map.Chart(cell)?.Blank, Is.True, "There is something to see in solid rock.");
        });
        await Become("ST14MobBugWarrior", new Vector2i(80, 175));
        await pair.Client.WaitAssertion(() =>
        {
            var chart = map.Chart(cell)!;
            Assert.That(Enumerable.Range(0, Size * Size).Count(at => chart.Sheet[at] != ST14UndergroundTile.Rock), Is.Zero, "There is more than rock in solid rock.");
            Assert.That(chart.Exits, Is.Empty);
            Assert.That(chart.Caves, Is.Empty);
        });
        await server.WaitPost(() =>
        {
            var again = entMan.AddComponent<ST14TunnelsComponent>(below);
            (again.Seed, again.Wall, again.Caves, again.Tunnels) = (tunnels.Seed, tunnels.Wall, tunnels.Caves, tunnels.Tunnels);
            again.Next = timing.CurTime + TimeSpan.FromHours(1);
            tunnels = again;
            ground = tunnelSystem.GroundOn(below)!;
            minds.TransferTo(minds.GetMind(pair.Player!.UserId)!.Value, body);
        });
        await pair.RunTicksSync(40);
        Assert.That(Known(), Is.Zero, "The troopers keep the map of the hive.");

        // into a cave with the map open: it changes over by itself, and shows what is on the screen
        var gate = exits[0] + new Vector2i(2, 3);
        await Go(gate);
        var known = Known();
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(map.Underground, "The map does not change over in the cave.");
            Assert.That(Title(), Is.EqualTo(Text("st14-battle-map-title-below")));
            Assert.That(known, Is.GreaterThan(60), "The trooper sees nothing of the cave.");
            Assert.That(map.Chart(cell)!.Exits, Does.Contain(exits[0] + new Vector2(2f, 1f)), "The way they came in by.");
            Assert.That(map.Chart(cell)!.Exits, Has.Count.LessThan(exits.Count), "All the ways out at once.");
            Assert.That(map.Chart(cell)!.Caves, Is.Empty, "The names of the caves are for the hive.");
            Assert.That(map.Live!.Queens, Is.Empty, "The troopers hear where the queens sit.");
            CheckKnown(at => Math.Abs(at.X - gate.X) <= ST14UndergroundSight.Aside + ST14UndergroundSight.IntoRock &&
                             Math.Abs(at.Y - gate.Y) <= ST14UndergroundSight.Up + ST14UndergroundSight.IntoRock);
            CheckPicture();
        });

        // on foot to the queen: the more of the way is behind them, the more is on the map
        var way = WayTo(gate, tunnels.Caves[CaveAt(gate)].Floored());
        for (var i = 8; i < way.Count; i += 8)
        {
            await Go(way[i]);
            Assert.That(Known(), Is.GreaterThanOrEqualTo(known), "The map forgets.");
            known = Known();
        }

        Assert.That(known, Is.GreaterThan(400), "The map does not grow on the way.");
        await pair.Client.WaitAssertion(() =>
        {
            CheckKnown(at => way.Any(w => Math.Abs(at.X - w.X) <= ST14UndergroundSight.Aside + ST14UndergroundSight.IntoRock &&
                                          Math.Abs(at.Y - w.Y) <= ST14UndergroundSight.Up + ST14UndergroundSight.IntoRock));
        });

        // with the map closed nothing arrives, what was missed comes when it is opened again
        var elsewhere = await Unseen();
        await pair.Client.WaitPost(Toggle);
        await pair.RunTicksSync(5);
        await Go(elsewhere);
        Assert.That(Known(), Is.EqualTo(known), "The map is sent to somebody who has closed it.");
        await pair.Client.WaitPost(Toggle);
        await pair.RunTicksSync(20);
        Assert.That(Known(), Is.GreaterThan(known), "What was scouted with the map closed is lost.");

        // the hive digs where they have been, but by now they are somewhere else: the old rock stays on the map
        ST14Tunnel start = default!;
        await server.WaitPost(() => start = FindSite());
        var site = start.Way[0].Floored();
        await Go(site);
        var far = exits.OrderByDescending(e => (e - site).LengthSquared).First() + new Vector2i(2, 3);
        await Go(far);
        var opened = await Dig(start, 6);
        Assert.That(opened, Has.Count.GreaterThan(20), "The hive does not dig.");
        await pair.RunTicksSync(20);
        await pair.Client.WaitAssertion(() =>
        {
            var chart = map.Chart(cell)!.Sheet;
            Assert.That(opened.Where(at => chart[at] is not (ST14UndergroundTile.Unknown or ST14UndergroundTile.Rock or ST14UndergroundTile.Wall)), Is.Empty,
                "The troopers see a tunnel nobody has been to.");
            Assert.That(map.Live!.Digs, Is.Empty, "The troopers hear where the hive digs.");
        });

        await Go(site);
        await pair.Client.WaitAssertion(() =>
        {
            var chart = map.Chart(cell)!.Sheet;
            Assert.That(opened.Count(at => chart[at] == ST14UndergroundTile.Floor), Is.GreaterThan(10), "Whoever comes back does not see the new tunnel.");
        });
        known = Known();

        // who asks for the map of the hive gets their own
        await pair.Client.WaitPost(() => map.Request(ST14GalaxyFaction.Arachnid));
        await pair.RunTicksSync(40);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(map.State!.Side, Is.EqualTo(ST14GalaxyFaction.Federation));
            Assert.That(Known(), Is.EqualTo(known), "A trooper gets the map of the hive by asking for it.");
            Assert.That(map.Live!.Queens, Is.Empty, "A trooper hears of the queens by asking for the map of the hive.");
        });

        // the dead see nothing, but what they had seen stays with the others: the next body goes on with it
        var unseen = await Unseen();
        await server.WaitPost(() => server.System<MobStateSystem>().ChangeMobState(trooper, MobState.Dead));
        await Go(unseen);
        Assert.That(Known(), Is.EqualTo(known), "The dead go on scouting.");
        await Become("MobHuman", far);
        Assert.That(Known(), Is.EqualTo(known), "What the dead had scouted is gone.");
        await Go(unseen);
        Assert.That(Known(), Is.GreaterThan(known), "The new body does not scout.");

        // a bug knows every way of the hive at once, and sees a new one while it is being dug
        await Become("ST14MobBugWarrior", far);
        await pair.Client.WaitPost(map.CreateSquad);
        await pair.RunTicksSync(40);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(map.State!.Side, Is.EqualTo(ST14GalaxyFaction.Arachnid));
            CheckAll();
            CheckPicture();
            var chart = map.Chart(cell)!;
            Assert.That(chart.Exits, Is.EquivalentTo(exits.Select(e => e + new Vector2(2f, 1f))), "The ways out of the caves.");
            Assert.That(chart.Caves.Select(c => c.Position), Is.EqualTo(tunnels.Caves), "The caves of the hive.");
            Assert.That(map.Live!.Mates.Single().Below, "Somebody in a cave is shown above it.");
            foreach (var cave in chart.Caves)
            {
                Assert.That(pair.Client.ResolveDependency<ILocalizationManager>().HasString($"st14-tunnel-cave-{cave.Side}"), "A cave without a name.");
            }
        });

        // the queens are marked where they sit, in every sector of the battle
        var queens = new List<(EntityUid Uid, ST14UndergroundQueen Place)>();
        await server.WaitPost(() =>
        {
            var query = entMan.AllEntityQueryEnumerator<ST14HiveQueenComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var xform))
            {
                queens.Add((uid, new ST14UndergroundQueen(sectors.CellOf(xform.MapUid!.Value), xform.LocalPosition)));
            }
        });
        Assert.That(queens.Count(q => q.Place.Cell == cell), Is.GreaterThan(1), "There are no queens to mark.");
        await pair.Client.WaitAssertion(() => Assert.That(map.Live!.Queens, Is.EquivalentTo(queens.Select(q => q.Place)), "The queens on the map."));

        // a dead one stays lying where she was, but her mark goes. So does the one of a queen that is no more
        await server.WaitPost(() => server.System<MobStateSystem>().ChangeMobState(queens[0].Uid, MobState.Dead));
        await pair.RunTicksSync(40);
        await pair.Client.WaitAssertion(() => Assert.That(map.Live!.Queens, Is.EquivalentTo(queens.Skip(1).Select(q => q.Place)), "A dead queen is still marked."));
        Assert.That(entMan.EntityExists(queens[0].Uid), "The body of the queen is gone, the test shows nothing.");
        await server.WaitPost(() => entMan.DeleteEntity(queens[1].Uid));
        await pair.RunTicksSync(40);
        await pair.Client.WaitAssertion(() => Assert.That(map.Live!.Queens, Is.EquivalentTo(queens.Skip(2).Select(q => q.Place)), "A queen that is no more is still marked."));
        await server.WaitPost(() => entMan.SpawnAttachedTo("ST14MobBugQueen", Place(queens[1].Place.Position.Floored())));

        opened = await Dig(start, start.Dug + 1);
        await server.WaitPost(() => tunnels.Current = start);
        await pair.RunTicksSync(40);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(opened, Is.Not.Empty, "The hive does not dig on.");
            CheckAll();
            Assert.That(map.Live!.Digs.Single().Way, Has.Length.GreaterThan(1), "The hive does not see where it is going to dig.");
        });

        // back in the light everything is as it was
        await server.WaitPost(() => server.System<SharedTransformSystem>().SetCoordinates(pair.Player!.AttachedEntity!.Value, landed));
        await pair.RunTicksSync(40);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(map.Underground, Is.False, "The map does not change back on the surface.");
            Assert.That(map.SurfacePicture(cell, 2f), Is.SameAs(terrain), "The ground of the sector is another one now.");
            Assert.That(map.Live!.Mates.Single().Below, Is.False, "Somebody on the surface is shown in the caves.");
            Assert.That(map.State!.Side, Is.EqualTo(ST14GalaxyFaction.Arachnid));
            Assert.That(map.Live!.Queens, Is.Empty, "A bug on the surface hears of the queens.");
            Assert.That(Title(), Is.EqualTo(Text("st14-battle-map-title")));
            Toggle();
        });

        await server.WaitPost(() =>
        {
            war.Reset(planet);
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, false);
            server.CfgMan.SetCVar(CCVars.GameMap, "Empty");
            ticker.RestartRound();
        });
        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
        return;

        void Toggle()
        {
            pair.Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ST14BattleMapUIController>().Toggle();
        }

        string Text(string key)
        {
            return pair.Client.ResolveDependency<ILocalizationManager>().GetString(key).ToUpperInvariant();
        }

        // the large words in the corner of the screen
        string? Title()
        {
            var screen = pair.Client.ResolveDependency<IUserInterfaceManager>().PopupRoot.Children.OfType<ST14BattleMapScreen>().Single();
            var titles = new[] { Text("st14-battle-map-title"), Text("st14-battle-map-title-below") };
            return Below(screen).OfType<Label>().Select(l => l.Text).Single(titles.Contains);
        }

        EntityCoordinates Place(Vector2i tile)
        {
            return new EntityCoordinates(below, tile + new Vector2(0.5f));
        }

        // puts whoever the player is on a tile of the caves, long enough to look around and for the news to arrive
        async Task Go(Vector2i tile)
        {
            await server.WaitPost(() => server.System<SharedTransformSystem>().SetCoordinates(pair.Player!.AttachedEntity!.Value, Place(tile)));
            await pair.RunTicksSync(20);
        }

        // another body for the player, with everything the new one is sent
        async Task Become(string prototype, Vector2i tile)
        {
            await server.WaitPost(() =>
            {
                var next = entMan.SpawnAttachedTo(prototype, Place(tile));
                server.System<SharedGodmodeSystem>().EnableGodmode(next);
                minds.TransferTo(minds.GetMind(pair.Player!.UserId)!.Value, next);
            });
            await pair.RunTicksSync(40);
        }

        // a tunnel from the foot of a wall straight into the rock, where all of it gives way
        ST14Tunnel FindSite()
        {
            const int stretches = 12;
            foreach (var foot in Enumerable.Range(0, Size * Size).Select(TileOf).Where(at => ground.IsFloor(at) && ground.IsFloor(at - new Vector2i(2, 0)) && ground.IsRock(at + new Vector2i(2, 0))))
            {
                if (!Enumerable.Range(0, 20 * 14).All(i => ground.IsRock(foot + new Vector2i(2 + i % 20, i / 20 - 5))))
                    continue;

                var line = Enumerable.Range(0, stretches + 1).Select(i => foot + new Vector2(0.5f + i * 1.5f, 0.5f)).ToList();
                var copy = ground.Clone();
                if (Enumerable.Range(0, stretches).All(i => copy.Dig(line[i], line[i + 1]) != null || copy.Refusal == ST14DigRefusal.Open))
                    return new ST14Tunnel { Way = line };
            }

            throw new AssertionException("There is no wall to dig into.");
        }

        // digs until the tunnel has got that far. Where it is wide one dig opens more than its own stretch
        async Task<List<int>> Dig(ST14Tunnel tunnel, int stretch)
        {
            var opened = new List<int>();
            await server.WaitPost(() =>
            {
                var rock = Enumerable.Range(0, Size * Size).Where(at => ground.IsRock(TileOf(at))).ToList();
                while (tunnel.Dug < stretch)
                {
                    tunnelSystem.DigOn((below, tunnels), tunnel);
                }

                opened.AddRange(rock.Where(at => ground.IsFloor(TileOf(at))));
            });
            return opened;
        }

        int Known()
        {
            return map.Chart(cell) is { } chart ? Enumerable.Range(0, Size * Size).Count(at => chart.Sheet[at] != ST14UndergroundTile.Unknown) : 0;
        }

        // what is on the map is true, and near enough to somewhere the trooper has been
        void CheckKnown(Func<Vector2i, bool> isNear)
        {
            var chart = map.Chart(cell)!.Sheet;
            var on = Enumerable.Range(0, Size * Size).Where(at => chart[at] != ST14UndergroundTile.Unknown).ToList();
            Assert.That(on.Where(at => chart[at] != ground.TileAt(at % Size, at / Size)), Is.Empty, "The map is wrong.");
            Assert.That(on.Select(TileOf).Where(at => !isNear(at)), Is.Empty, "The map shows more than the trooper could see.");
            Assert.That(on.Count(at => ground.TileAt(at % Size, at / Size) != ST14UndergroundTile.Rock),
                Is.LessThan(Enumerable.Range(0, Size * Size).Count(at => ground.TileAt(at % Size, at / Size) != ST14UndergroundTile.Rock)), "The map shows everything.");
        }

        void CheckAll()
        {
            var chart = map.Chart(cell)!.Sheet;
            Assert.That(Enumerable.Range(0, Size * Size).Where(at => chart[at] != ground.TileAt(at % Size, at / Size)).Select(TileOf), Is.Empty, "The hive does not know its ways.");
        }

        // there is no window here, nobody paints
        void CheckPicture()
        {
            for (var frame = 0; frame < 60; frame++)
            {
                map.FrameUpdate(0.016f);
            }

            // close up the full picture, from afar a small one
            Assert.That(map.UndergroundPicture(cell, 4f)?.Size, Is.EqualTo(new Vector2i(Size, Size) * ST14MapBrush.Scale));
            Assert.That(map.UndergroundPicture(cell, 0.4f)?.Size, Is.EqualTo(new Vector2i(Size, Size) * ST14MapBrush.Scale / 4));
            Assert.That(map.Chart(cell)!.Picture!.Finished, "The picture is never finished.");
        }

        int CaveAt(Vector2i tile)
        {
            var number = ground.CaveAt(tile);
            return tunnels.Caves.FindIndex(c => ground.CaveAt(c.Floored()) == number);
        }

        // floor nobody has seen, with some more of it around
        async Task<Vector2i> Unseen()
        {
            var tile = Vector2i.Zero;
            await pair.Client.WaitPost(() =>
            {
                var chart = map.Chart(cell)!.Sheet;
                tile = Enumerable.Range(0, Size * Size).Select(TileOf).First(at => Enumerable.Range(0, 25).All(i =>
                    ground.IsFloor(at + new Vector2i(i % 5, i / 5)) && chart.Get(at.X + i % 5, at.Y + i / 5) == ST14UndergroundTile.Unknown));
            });
            return tile + new Vector2i(2, 2);
        }

        List<Vector2i> WayTo(Vector2i from, Vector2i to)
        {
            var before = new Dictionary<Vector2i, Vector2i> { [from] = from };
            var next = new Queue<Vector2i>();
            next.Enqueue(from);
            while (next.TryDequeue(out var at) && !before.ContainsKey(to))
            {
                foreach (var step in new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right })
                {
                    if (ground.IsFloor(at + step) && before.TryAdd(at + step, at))
                        next.Enqueue(at + step);
                }
            }

            var found = new List<Vector2i> { to };
            while (found[^1] != from)
            {
                found.Add(before[found[^1]]);
            }

            found.Reverse();
            return found;
        }
    }

    /// <summary>
    /// A trooper sees what an open way leads to on their screen: not the tunnel behind the rock beside them, not what lies
    /// further off, but the far side of a chasm
    /// </summary>
    [Test]
    public void NobodySeesThroughRockTest()
    {
        // two tunnels side by side, joined far away on the right, and a chasm across the lower one
        var level = new ST14UndergroundSheet();
        for (var at = 0; at < Size * Size; at++)
        {
            var (x, y) = (at % Size, at / Size);
            var tile = x is >= 100 and <= 160 && y is >= 50 and <= 53 or >= 57 and <= 60 ? ST14UndergroundTile.Floor
                : x is >= 157 and <= 160 && y is >= 50 and <= 60 ? ST14UndergroundTile.Floor
                : ST14UndergroundTile.Rock;
            level.Set(at, x is >= 108 and <= 110 && tile == ST14UndergroundTile.Floor && y < 55 ? ST14UndergroundTile.Chasm : tile);
        }

        var sight = new ST14UndergroundSight();
        sight.Look(level, 115, 51);
        var seen = sight.Seen.Distinct().Select(TileOf).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(seen, Does.Contain(new Vector2i(115, 53)).And.Contain(new Vector2i(120, 50)), "What is right beside them.");
            Assert.That(seen, Does.Contain(new Vector2i(109, 52)).And.Contain(new Vector2i(102, 51)), "Beyond the chasm.");
            Assert.That(seen, Does.Contain(new Vector2i(115, 54)).And.Contain(new Vector2i(115, 55)).And.Contain(new Vector2i(115, 48)), "The rock around.");
            Assert.That(seen.Where(at => at.Y >= 57), Is.Empty, "The tunnel behind the rock.");
            Assert.That(seen.Where(at => at.X > 115 + ST14UndergroundSight.Aside + ST14UndergroundSight.IntoRock), Is.Empty, "Further than the screen.");
        });

        // where the two meet both are seen
        sight.Look(level, 158, 55);
        Assert.That(sight.Seen.Select(TileOf), Does.Contain(new Vector2i(150, 51)).And.Contain(new Vector2i(150, 59)));

        // with a shoulder in the wall one still sees, in the middle of the rock there is nothing to see
        sight.Look(level, 120, 54);
        Assert.That(sight.Seen.Select(TileOf), Does.Contain(new Vector2i(120, 51)));
        sight.Look(level, 120, 200);
        Assert.That(sight.Seen, Is.Empty);
    }

    /// <summary>
    /// A sheet comes out of the network as it went in, whole and in pieces, and nonsense does no harm
    /// </summary>
    [Test]
    public void SheetTravelsInPiecesTest()
    {
        var random = new System.Random(7);
        var from = new ST14UndergroundSheet();
        var to = new ST14UndergroundSheet();
        var changed = new List<int>();
        for (var at = 0; at < Size * Size; at++)
        {
            from.Set(at, (ST14UndergroundTile) (at / 37 * 7919 % 6));
        }

        to.Unpack(from.Pack(), changed);
        Assert.That(changed, Has.Count.EqualTo(Enumerable.Range(0, Size * Size).Count(at => from[at] != ST14UndergroundTile.Unknown)));
        CheckSame();

        for (var round = 0; round < 20; round++)
        {
            var news = new List<int>();
            for (var i = 0; i < 300; i++)
            {
                // some of them twice, and some back to what they were
                var at = i % 3 == 0 ? random.Next(Size * Size) : Math.Min(Size * Size - 1, 5000 * round + i);
                from.Set(at, (ST14UndergroundTile) random.Next(1, 6));
                news.Add(at);
            }

            to.Unpack(from.Pack(news.OrderBy(_ => random.Next()).ToList()), changed);
            CheckSame();
        }

        Assert.That(from.Pack([]), Is.Empty);
        foreach (var run in new[] { new ST14UndergroundRun(-1, 5, ST14UndergroundTile.Floor), new ST14UndergroundRun(0, Size * Size + 1, ST14UndergroundTile.Floor), new ST14UndergroundRun(int.MaxValue, int.MaxValue, ST14UndergroundTile.Floor) })
        {
            to.Unpack([run], changed);
            CheckSame();
        }

        return;

        void CheckSame()
        {
            Assert.That(Enumerable.Range(0, Size * Size).Where(at => from[at] != to[at]), Is.Empty);
        }
    }

    private static Vector2i TileOf(int at)
    {
        return new Vector2i(at % Size, at / Size);
    }

    private static IEnumerable<Control> Below(Control root)
    {
        return root.Children.SelectMany(child => Below(child).Prepend(child));
    }
}
