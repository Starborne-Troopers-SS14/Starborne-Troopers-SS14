using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Tiles;
using Content.Server.Decals;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sandstorm;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ST14Resources.Components;
using Content.Shared._ST14.Tiles;
using Content.Shared.CCVar;
using Content.Shared.Decals;
using Content.Shared.GameTicking;
using Content.Shared.Spawners.Components;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._ST14;

[TestFixture]
[TestOf(typeof(ST14SectorGenerator))]
public sealed class ST14SectorGeneratorTest : GameTest
{
    private const int PerTile = ST14SectorShapes.CellsPerTile;

    // a drawing of a pit: nobody falls into it, so the generator uses the real pits only
    private const string PitDecal = "FloorDecalHole";

    // whoever comes out of the storm at night has a few steps before the first pit
    private const float PitsFromStorm = 6f;

    private const string BloodTag = "ST14BloodSplatter";

    private static readonly ResPath Template = new("/Maps/_ST14/Sectors/template.yml");

    /// <summary>
    /// Every style makes ground that can be fought on: all of it can be walked to, the ways to the points are about as
    /// long from both of two opposite sides, there is cover everywhere, the same seed gives the same ground and nothing
    /// on it is unknown to the game
    /// </summary>
    [Test]
    public async Task EveryStyleIsPlayableTest()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var styles = new List<ST14SectorStylePrototype>();
        await server.WaitPost(() => styles.AddRange(protoMan.EnumeratePrototypes<ST14SectorStylePrototype>()));

        for (var terrain = 0; terrain < ST14PlanetWar.TerrainKinds; terrain++)
        {
            Assert.That(styles.Any(s => s.Terrain == terrain), $"No style of the generator is for terrain {terrain}.");
        }

        // laying ground out does not touch the game, so the styles run side by side
        var plans = await Task.WhenAll(styles.SelectMany(style => new[] { 1, 2 }.Select(seed => Task.Run(() => ST14SectorGenerator.Generate(style, seed)))));
        var again = await Task.Run(() => ST14SectorGenerator.Generate(styles[0], 1));

        Assert.Multiple(() =>
        {
            Assert.That(again.Entities, Is.EqualTo(plans[0].Entities), "The same seed put other things on the ground.");
            Assert.That(again.Decals, Is.EqualTo(plans[0].Decals), "The same seed laid other decals.");
            Assert.That(plans[1].Entities, Is.Not.EqualTo(plans[0].Entities), "Two seeds made the same ground.");

            foreach (var plan in plans)
            {
                var name = $"{plan.Style}, seed {plan.Seed}";
                Assert.That(plan.CutOff, Is.Zero, $"{name}: a part of the ground cannot be walked to.");
                Assert.That(plan.ToNearest.Max(), Is.LessThan(150f), $"{name}: a side cannot get to a resource point.");
                Assert.That(plan.Unevenness, Is.LessThan(0.15f), $"{name}: one of two opposite sides has a much longer way.");
                Assert.That(plan.Exposed, Is.LessThan(16f), $"{name}: there is no cover on a part of the ground.");
                Assert.That(plan.Points, Has.Count.InRange(3, 5), $"{name}: resource points.");
                Assert.That(plan.Entities, Has.Count.LessThan(4000), $"{name}: too many entities for a sector.");
                Assert.That(plan.Decals.Any(d => d.Id.Contains(PitDecal)), Is.False, $"{name}: a drawing of a pit instead of a pit.");
                Assert.That(plan.Entities.Where(e => !plan.Points.Contains(e.Tile) && Inset(e) < ST14SectorGenerator.CalmStrip), Is.Empty,
                    $"{name}: something stands in the storm, or where whoever crosses it comes out.");
                Assert.That(plan.Entities.Where(e => e.Id.StartsWith("ST14Pit") && Inset(e) < PitsFromStorm), Is.Empty, $"{name}: a pit lies by the storm.");
            }

            foreach (var id in plans.SelectMany(p => p.Entities).Select(e => e.Id).Distinct())
            {
                Assert.That(protoMan.HasIndex<EntityPrototype>(id), $"The generator places an unknown entity {id}.");
            }

            foreach (var id in plans.SelectMany(p => p.Decals).Select(d => d.Id).Distinct())
            {
                Assert.That(protoMan.HasIndex<DecalPrototype>(id), $"The generator lays an unknown decal {id}.");
            }
        });
    }

    /// <summary>
    /// Tiles from the storm to the nearest part of a thing, negative for one in the storm
    /// </summary>
    private static float Inset(ST14PlannedEntity thing)
    {
        return ST14SectorShapes.Get(thing.Id).Drawn.Cells.Min(cell => ST14SectorLayout.EdgeDepth(
            thing.Tile.X + (int) MathF.Floor(cell.X / (float) PerTile),
            thing.Tile.Y + (int) MathF.Floor(cell.Y / (float) PerTile))) - ST14SectorLayout.StormDepth;
    }

    /// <summary>
    /// Decals lie side by side: none covers another one or lies under a rock. Ferns grow out of the grass and the thin
    /// ends of two cracks run into each other, only they may cover a part of what they belong to
    /// </summary>
    [Test]
    public async Task DecalsDoNotCoverEachOtherTest()
    {
        var server = Pair.Server;
        ST14SectorStylePrototype style = default!;
        await server.WaitPost(() => style = server.ProtoMan.EnumeratePrototypes<ST14SectorStylePrototype>().First());
        var plan = await Task.Run(() => ST14SectorGenerator.Generate(style, 7));

        var taken = new Dictionary<(int, int), string>();
        foreach (var (id, tile) in plan.Entities)
        {
            if (plan.Points.Contains(tile))
                continue;

            foreach (var (x, y) in ST14SectorShapes.Get(id).Drawn.Cells)
            {
                taken[(tile.X * PerTile + x, tile.Y * PerTile + y)] = id;
            }
        }

        var covered = new List<string>();
        foreach (var decal in plan.Decals)
        {
            foreach (var (x, y) in ST14SectorShapes.Get(decal.Id, decal.Turn).Drawn.Cells)
            {
                var cell = ((int) MathF.Round(decal.Position.X * PerTile) + x, (int) MathF.Round(decal.Position.Y * PerTile) + y);
                if (taken.TryGetValue(cell, out var other) &&
                    !(decal.Id.Contains("Fern") && other.Contains("GrassPatch")) &&
                    !(decal.Id.Contains("Crack") && other.Contains("Crack")))
                {
                    covered.Add($"{decal.Id} on {other} at {decal.Position}");
                    break;
                }

                taken[cell] = decal.Id;
            }
        }

        Assert.That(covered, Is.Empty);
    }

    /// <summary>
    /// What tells ground made by a machine from ground laid by hand: the same drawing twice side by side, bare spots and
    /// the same mixture of everything from one storm to the other. And nobody dries up a river to put a rock in its bed
    /// </summary>
    [Test]
    public async Task GroundLooksLaidByHandTest()
    {
        // on the map the generator learned from nothing is further than about 2.3 tiles from the next thing
        const float barest = 3.5f;
        const float bare = 2f;
        const float bareShare = 0.002f;
        const float bed = 1.2f;

        // somebody passed here once: footprints wherever one looks are what a player is tired of first
        const int footprints = 60;

        var server = Pair.Server;
        var styles = new List<ST14SectorStylePrototype>();
        await server.WaitPost(() => styles.AddRange(server.ProtoMan.EnumeratePrototypes<ST14SectorStylePrototype>()));

        var kinds = new[]
        {
            ST14SectorLooks.Dunes, ST14SectorLooks.Cracks, ST14SectorLooks.Tracks, ST14SectorLooks.Slabs, ST14SectorLooks.Flats,
            ST14SectorLooks.Stones, ST14SectorLooks.Patches, ST14SectorLooks.Mounds, ST14SectorLooks.Tufts, ST14SectorLooks.Reeds,
            ST14SectorLooks.Ferns, ST14SectorLooks.SmallFerns, ST14SectorLooks.Bushes,
        };
        var apart = kinds.SelectMany(kind => kind.Looks.Select(look => (look.Id, kind.Apart))).Distinct().ToDictionary(k => k.Id, k => k.Apart);

        var grounds = await Task.WhenAll(styles.Select(style => Task.Run(() =>
        {
            var plan = ST14SectorGenerator.Generate(style, 5);
            return (Plan: plan, Twins: Twins(plan, apart), Bare: BareGround(plan));
        })));

        Assert.Multiple(() =>
        {
            Assert.That(grounds.Sum(g => g.Plan.Rivers.Count), Is.GreaterThan(0), "No sector has a dried up river.");

            foreach (var (plan, twins, spots) in grounds)
            {
                Assert.That(twins, Is.Empty, $"{plan.Style}: the same drawing lies too near to itself.");
                Assert.That(spots.Max(), Is.LessThan(barest), $"{plan.Style}: a large spot is bare.");
                Assert.That(spots.Count(d => d > bare) / (float) spots.Count, Is.LessThan(bareShare), $"{plan.Style}: too much of the ground is bare.");
                Assert.That(plan.Decals.Count(d => d.Id.Contains("Footprint")), Is.LessThan(footprints), $"{plan.Style}: too many footprints.");
                Assert.That(plan.Stretches.Select(s => s.Kind).Distinct().Count(), Is.GreaterThanOrEqualTo(4), $"{plan.Style}: the sector looks the same everywhere.");

                var solid = Cells(plan, true).Select(c => new Vector2(c.X + 0.5f, c.Y + 0.5f) / PerTile).ToLookup(c => ST14SectorLayout.Tile(c));
                var blocked = plan.Rivers.SelectMany(r => r).Where(at => Around(ST14SectorLayout.Tile(at)).Any(t => solid[t].Any(c => (c - at).Length() < bed)));
                Assert.That(blocked, Is.Empty, $"{plan.Style}: something stands in the bed of a river.");
            }
        });
    }

    private static IEnumerable<Vector2i> Around(Vector2i tile)
    {
        for (var x = -2; x <= 2; x++)
        {
            for (var y = -2; y <= 2; y++)
            {
                yield return tile + new Vector2i(x, y);
            }
        }
    }

    /// <summary>
    /// Pairs of the same drawing, turned the same way, that lie nearer to each other than their kind allows
    /// </summary>
    private static List<string> Twins(ST14SectorPlan plan, Dictionary<string, float> apart)
    {
        var twins = new List<string>();
        foreach (var same in plan.Decals.GroupBy(d => (d.Id, d.Turn)))
        {
            var least = apart[same.Key.Id] - 0.05f;
            var at = same.Select(d => d.Position).OrderBy(p => p.X).ToList();
            for (var i = 0; i < at.Count; i++)
            {
                for (var j = i + 1; j < at.Count && at[j].X - at[i].X < least; j++)
                {
                    if ((at[j] - at[i]).Length() < least)
                        twins.Add($"{same.Key.Id} at {at[i]} and {at[j]}");
                }
            }
        }

        return twins;
    }

    /// <summary>
    /// The way from every cell of open ground to the nearest thing on it, in tiles
    /// </summary>
    private static List<float> BareGround(ST14SectorPlan plan)
    {
        const int side = ST14SectorGeometry.Size * PerTile;
        const float straight = 1f / PerTile;
        const float slant = 1.41421f / PerTile;

        var ways = new float[side * side];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                ways[y * side + x] = ST14SectorLayout.EdgeDepth(x / PerTile, y / PerTile) < ST14SectorLayout.StormDepth ? 0f : float.MaxValue;
            }
        }

        // the points are kept bare, whoever takes one builds there
        var taken = Cells(plan, false).Concat(plan.Points.SelectMany(p => Around(p)).SelectMany(t =>
            Enumerable.Range(0, PerTile * PerTile).Select(i => new Vector2i(t.X * PerTile + i % PerTile, t.Y * PerTile + i / PerTile))));
        foreach (var cell in taken)
        {
            if ((uint) cell.X < side && (uint) cell.Y < side)
                ways[cell.Y * side + cell.X] = 0f;
        }

        // two sweeps carry the distance over the ground
        foreach (var way in new[] { 1, -1 })
        {
            for (var i = 0; i < side; i++)
            {
                for (var j = 0; j < side; j++)
                {
                    var (x, y) = way > 0 ? (j, i) : (side - 1 - j, side - 1 - i);
                    foreach (var (dx, dy, step) in new[] { (-1, 0, straight), (0, -1, straight), (-1, -1, slant), (1, -1, slant) })
                    {
                        var (nx, ny) = (x + dx * way, y + dy * way);
                        if ((uint) nx < side && (uint) ny < side)
                            ways[y * side + x] = MathF.Min(ways[y * side + x], ways[ny * side + nx] + step);
                    }
                }
            }
        }

        return ways.Where(w => w > 0f).ToList();
    }

    /// <summary>
    /// The cells everything of a plan covers with its sprite, or only what stops a walker with its hitbox
    /// </summary>
    private static IEnumerable<Vector2i> Cells(ST14SectorPlan plan, bool solid)
    {
        foreach (var (id, tile) in plan.Entities)
        {
            if (plan.Points.Contains(tile))
                continue;

            var shape = ST14SectorShapes.Get(id);
            foreach (var (x, y) in (solid ? shape.Solid : shape.Drawn).Cells)
            {
                yield return new Vector2i(tile.X * PerTile + x, tile.Y * PerTile + y);
            }
        }

        if (solid)
            yield break;

        foreach (var decal in plan.Decals)
        {
            foreach (var (x, y) in ST14SectorShapes.Get(decal.Id, decal.Turn).Drawn.Cells)
            {
                yield return new Vector2i((int) MathF.Round(decal.Position.X * PerTile) + x, (int) MathF.Round(decal.Position.Y * PerTile) + y);
            }
        }
    }

    /// <summary>
    /// The table of shapes is written by a tool from the sprites and hitboxes; when a hitbox changes the generator would
    /// go on with the old one and leave gaps nobody fits through
    /// </summary>
    [Test]
    public async Task ShapesFollowTheHitboxesTest()
    {
        var server = Pair.Server;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() => Assert.Multiple(() =>
        {
            foreach (var shape in ST14SectorShapes.All)
            {
                if (!server.ProtoMan.TryIndex<EntityPrototype>(shape.Id, out var proto))
                {
                    Assert.That(server.ProtoMan.HasIndex<DecalPrototype>(shape.Id), $"{shape.Id} is no entity and no decal any more.");
                    continue;
                }

                var cells = new HashSet<(int, int)>();
                if (proto.TryGetComponent<FixturesComponent>(out var fixtures, factory))
                {
                    foreach (var fixture in fixtures.Fixtures.Values)
                    {
                        var corners = fixture.Shape switch
                        {
                            PhysShapeAabb box => new[] { box.LocalBounds.BottomLeft, box.LocalBounds.BottomRight, box.LocalBounds.TopRight, box.LocalBounds.TopLeft },
                            PolygonShape polygon => polygon.Vertices.Take(polygon.VertexCount).ToArray(),
                            _ => Array.Empty<Vector2>(),
                        };
                        AddCells(cells, corners);
                    }
                }

                // the engine may round a corner, a cell more or less at the rim is no difference
                var table = shape.Solid.Cells.ToHashSet();
                var differ = table.Except(cells).Count() + cells.Except(table).Count();
                Assert.That(differ, Is.LessThanOrEqualTo(Math.Max(2, cells.Count / 12)),
                    $"The hitbox of {shape.Id} changed: run py Tools/_ST14/gen_sector_shapes.py .");
            }
        }));
    }

    /// <summary>
    /// The cells of an outline given in tiles from the middle of the tile the thing stands on
    /// </summary>
    private static void AddCells(HashSet<(int, int)> cells, Vector2[] corners)
    {
        if (corners.Length < 3)
            return;

        var outline = corners.Select(c => (c + new Vector2(0.5f)) * PerTile).ToArray();
        for (var x = (int) outline.Min(c => c.X) - 1; x <= outline.Max(c => c.X) + 1; x++)
        {
            for (var y = (int) outline.Min(c => c.Y) - 1; y <= outline.Max(c => c.Y) + 1; y++)
            {
                if (Inside(outline, x + 0.25f, y + 0.25f) || Inside(outline, x + 0.75f, y + 0.25f) ||
                    Inside(outline, x + 0.25f, y + 0.75f) || Inside(outline, x + 0.75f, y + 0.75f))
                {
                    cells.Add((x, y));
                }
            }
        }
    }

    private static bool Inside(Vector2[] outline, float x, float y)
    {
        var inside = false;
        for (var i = 0; i < outline.Length; i++)
        {
            var a = outline[(i + outline.Length - 1) % outline.Length];
            var b = outline[i];
            if (a.Y > y != b.Y > y && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }

        return inside;
    }

    /// <summary>
    /// A generated sector stands on a paused map with everything of its plan, the storm and the places of both sides, its
    /// floor put together into the big picture, and comes back whole from a file
    /// </summary>
    [Test]
    public async Task BuiltSectorSavesAndLoadsTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var path = new ResPath("/st14_generated_sector_test.yml");
        ST14SectorStylePrototype style = default!;
        await server.WaitPost(() => style = server.ProtoMan.EnumeratePrototypes<ST14SectorStylePrototype>().First());
        var plan = await Task.Run(() => ST14SectorGenerator.Generate(style, 3));

        await server.WaitAssertion(() =>
        {
            var id = new MapId(500);
            var map = server.System<SharedMapSystem>().CreateMap(id, runMapInit: false);
            server.System<ST14SectorGeneratorSystem>().Build(map, plan);
            var loader = server.System<MapLoaderSystem>();

            Assert.That(server.System<SharedMapSystem>().IsInitialized(id), Is.False, "The map is initialized, a mapper could not save it.");
            Check(server, map, plan, "built");

            Assert.That(loader.TrySaveMap(map, path), "The generated sector does not save.");
            entMan.DeleteEntity(map);

            Assert.That(loader.TryLoadMap(path, out var loaded, out _), "The saved sector does not load.");
            Check(server, loaded!.Value, plan, "loaded");
            entMan.DeleteEntity(loaded.Value);
        });
    }

    /// <summary>
    /// A map file opened for mapping shows the big floor put together like in a round, whatever variants it was saved with
    /// </summary>
    [Test]
    public async Task MappedFloorIsPutTogetherTest()
    {
        var server = Pair.Server;
        var ground = EntityUid.Invalid;
        var map = EntityUid.Invalid;
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<MapLoaderSystem>().TryLoadMap(Template, out var loaded, out var grids),
                "The sector template does not load.");
            map = loaded!.Value;
            ground = grids!.First();
        });

        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            CheckFloor(server, ground, "opened for mapping");
            server.EntMan.DeleteEntity(map);
        });
    }

    /// <summary>
    /// A sector nobody has fought over gets ground of its own in the style of its terrain: with its z-levels, the sides on
    /// free ground whatever pair of edges they got, and a nest on every resource point. It comes back from its save as it
    /// was, every decal of it, only the blood is gone. Another new sector beside it may take a map a mapper drew
    /// </summary>
    [Test]
    public async Task NewSectorsGetTheirGroundTest()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false, Connected = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var ticker = server.System<GameTicker>();
        var sectors = server.System<ST14SectorSystem>();
        var war = server.System<ST14GalaxyWarSystem>();

        var planet = string.Empty;
        var first = -1;
        ST14SectorPlan plan = default!;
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

        await server.WaitAssertion(() =>
        {
            Assert.That(war.TryGetWar(planet, out var state, out first));
            var ground = sectors.GroundOf(planet, first, state.Cells[first].Terrain);
            Assert.That(ground.Map, Is.Null, "The sector got a map, but no mapper has drawn one.");
            Assert.That(ground.Style?.Terrain, Is.EqualTo(state.Cells[first].Terrain), "The sector got the ground of another terrain.");
            Assert.That(ground.Seed, Is.EqualTo(war.GroundSeed(planet, first)));
            plan = ST14SectorGenerator.Generate(ground.Style!, ground.Seed);

            Assert.That(sectors.LoadedMaps.Keys, Does.Contain(first), "The new sector did not load.");
            var map = sectors.LoadedMaps[first];
            Assert.That(sectors.LevelsOf(map).Count(), Is.EqualTo(4), "The new sector has no z-levels.");
            Assert.That(entMan.GetComponent<TransformComponent>(pair.Player!.AttachedEntity!.Value).MapUid, Is.EqualTo(map), "The player did not land on it.");
            Check(server, map, plan, "new");
            CheckPlaces(entMan, map, plan);

            // blood is laid beside the decals of the ground, and is the only one of them that goes with the round
            var blood = server.ProtoMan.EnumeratePrototypes<DecalPrototype>().First(d => d.Tags.Contains(BloodTag));
            var middle = new EntityCoordinates(Ground(entMan, map), ST14SectorGeometry.Center);
            Assert.That(server.System<DecalSystem>().TryAddDecal(blood.ID, middle, out _), "The blood was not laid.");

            Assert.That(war.ApplyResult(planet, ST14GalaxyFaction.Federation));
            ticker.EndRound();
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            foreach (var terrain in server.ProtoMan.EnumeratePrototypes<ST14SectorTerrainPrototype>())
            {
                terrain.Maps.Add(Template);
                terrain.MapChance = 1f;
            }

            ticker.RestartRound();
        });

        await pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            Check(server, sectors.LoadedMaps[first], plan, "saved and loaded");

            var beside = sectors.LoadedMaps.Where(m => m.Key != first).Select(m => m.Value).ToList();
            Assert.That(beside, Has.Count.EqualTo(1), "The attacker has no sector to gather in.");
            Assert.That(Count(entMan, beside[0]).Keys.Where(id => id.StartsWith("ST14Rock")), Is.Empty, "The sector did not take the map drawn for its terrain.");

            foreach (var terrain in server.ProtoMan.EnumeratePrototypes<ST14SectorTerrainPrototype>())
            {
                terrain.Maps.Clear();
                terrain.MapChance = 0.5f;
            }

            war.Reset(planet);
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, false);
            server.CfgMan.SetCVar(CCVars.GameMap, "Empty");
            ticker.RestartRound();
        });

        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A round goes on when the generator fails: the sector is the blank hexagon, with the two points of a map that has none
    /// </summary>
    [Test]
    public async Task FailedGroundLeavesTheSectorBlankTest()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, DummyTicker = false });
        var server = pair.Server;
        var entMan = server.EntMan;
        var ticker = server.System<GameTicker>();
        var war = server.System<ST14GalaxyWarSystem>();
        var planet = string.Empty;
        var points = new Dictionary<ST14SectorStylePrototype, List<EntProtoId>>();

        // the error is what an admin finds in the log
        var failed = 0;
        pair.ServerLogHandler.JudgeLog += (_, message) => message.RenderMessage().Contains("The generator failed") && ++failed > 0;

        await server.WaitAssertion(() =>
        {
            foreach (var style in server.ProtoMan.EnumeratePrototypes<ST14SectorStylePrototype>())
            {
                points[style] = style.Points;
                style.Points = new();
            }

            server.CfgMan.SetCVar(ST14CVars.SectorRounds, true);
            server.CfgMan.SetCVar(CCVars.GameMap, string.Empty);
            planet = war.CurrentPlanet()!;
            Assert.That(war.Reset(planet));
            ticker.RestartRound();
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound), "The round did not start.");
            Assert.That(failed, Is.GreaterThan(0), "The generator did not fail, nothing was tested.");
            var map = server.System<ST14SectorSystem>().LoadedMaps.Values.Single();
            var things = Count(entMan, map);
            Assert.Multiple(() =>
            {
                Assert.That(things.Keys.Where(id => id.StartsWith("ST14Rock") || id.StartsWith("ST14Wall")), Is.Empty, "The sector is not blank.");
                Assert.That(things.GetValueOrDefault("ST14SandstormWall"), Is.GreaterThan(1000), "The sector has no storm along its edges.");
                Assert.That(Tiles<ST14ResourceFieldComponent>(entMan, map), Has.Count.EqualTo(2), "The sector cannot be taken.");
            });

            foreach (var (style, had) in points)
            {
                style.Points = had;
            }

            war.Reset(planet);
            server.CfgMan.SetCVar(ST14CVars.SectorRounds, false);
            server.CfgMan.SetCVar(CCVars.GameMap, "Empty");
            ticker.RestartRound();
        });

        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The points are where the generator put them with a nest on each, and nobody appears in a rock
    /// </summary>
    private static void CheckPlaces(IEntityManager entMan, EntityUid map, ST14SectorPlan plan)
    {
        var solid = new HashSet<Vector2i>();
        foreach (var (id, tile) in plan.Entities)
        {
            if (plan.Points.Contains(tile))
                continue;

            foreach (var (x, y) in ST14SectorShapes.Get(id).Solid.Cells)
            {
                solid.Add(new Vector2i(tile.X + (int) MathF.Floor(x / (float) PerTile), tile.Y + (int) MathF.Floor(y / (float) PerTile)));
            }
        }

        var nests = Tiles<ST14ResourcePointHolderComponent>(entMan, map);
        var points = Tiles<ST14ResourceFieldComponent>(entMan, map);
        var places = Tiles<SpawnPointComponent>(entMan, map).Concat(Tiles<ST14SectorQueenSlotComponent>(entMan, map)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(points, Is.EquivalentTo(plan.Points), "The resource points are not where the generator put them.");
            Assert.That(nests, Is.EquivalentTo(points), "Not every resource point has its nest.");

            // the hive has its own down in the caves, see ST14CaveTest
            Assert.That(places, Has.Count.GreaterThan(20), "The troopers have no places to appear at.");
            Assert.That(places.Where(solid.Contains), Is.Empty, "A trooper appears inside of a rock.");
        });
    }

    /// <summary>
    /// Every sector of a war has ground of its own that stays the same however often it is asked for, and another war has
    /// other ground. The maps mappers drew come as often as their terrain says
    /// </summary>
    [Test]
    public async Task GroundFollowsTheWarTest()
    {
        var server = Pair.Server;
        var sectors = server.System<ST14SectorSystem>();
        var war = server.System<ST14GalaxyWarSystem>();

        await server.WaitAssertion(() =>
        {
            var planet = war.CurrentPlanet()!;
            Assert.That(war.TryGetWar(planet, out var state, out _));

            List<(ResPath? Map, int? Terrain, int Seed)> Ground()
            {
                return state.Cells.Select((cell, i) => sectors.GroundOf(planet, i, cell.Terrain)).Select(g => (g.Map, g.Style?.Terrain, g.Seed)).ToList();
            }

            var ground = Ground();
            Assert.Multiple(() =>
            {
                Assert.That(ground.Where((g, i) => g.Map != null || g.Terrain != state.Cells[i].Terrain), Is.Empty, "A sector gets the ground of another terrain.");
                Assert.That(ground.Select(g => g.Seed).Distinct().Count(), Is.GreaterThan(state.Cells.Length * 9 / 10), "The sectors share their ground.");
                Assert.That(Ground(), Is.EqualTo(ground), "The ground of a sector changes from one time to the next.");
            });

            var terrains = server.ProtoMan.EnumeratePrototypes<ST14SectorTerrainPrototype>().ToList();
            foreach (var (chance, least, most) in new[] { (0f, 0f, 0f), (0.5f, 0.35f, 0.65f), (1f, 1f, 1f) })
            {
                foreach (var terrain in terrains)
                {
                    terrain.Maps = new() { Template };
                    terrain.MapChance = chance;
                }

                Assert.That(Ground().Count(g => g.Map == Template) / (float) state.Cells.Length, Is.InRange(least, most), $"Maps drawn by hand with the chance {chance}.");
            }

            foreach (var terrain in terrains)
            {
                terrain.Maps = new();
                terrain.MapChance = 0.5f;
            }

            Assert.That(war.Reset(planet));
            Assert.That(Ground().Zip(ground).Count(g => g.First.Seed == g.Second.Seed), Is.LessThan(5), "The next war is fought on the ground of the last one.");
        });
    }

    private static List<Vector2i> Tiles<T>(IEntityManager entMan, EntityUid map) where T : IComponent
    {
        var tiles = new List<Vector2i>();
        var query = entMan.EntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapUid == map)
                tiles.Add(ST14SectorLayout.Tile(xform.LocalPosition));
        }

        return tiles;
    }

    private static EntityUid Ground(IEntityManager entMan, EntityUid map)
    {
        var grids = entMan.AllEntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (grids.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid == map)
                return uid;
        }

        return EntityUid.Invalid;
    }

    private static Dictionary<string, int> Count(IEntityManager entMan, EntityUid map)
    {
        var counts = new Dictionary<string, int>();
        var all = entMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (all.MoveNext(out _, out var meta, out var xform))
        {
            if (xform.MapUid == map && meta.EntityPrototype is { } proto)
                counts[proto.ID] = counts.GetValueOrDefault(proto.ID) + 1;
        }

        return counts;
    }

    private static void CheckFloor(Robust.UnitTesting.RobustIntegrationTest.ServerIntegrationInstance server, EntityUid ground, string when)
    {
        var maps = server.System<SharedMapSystem>();
        var grid = server.EntMan.GetComponent<MapGridComponent>(ground);
        var big = server.ProtoMan.Index<ST14MultiTilePrototype>(ST14SectorGeneratorSystem.DefaultTile);
        Assert.Multiple(() =>
        {
            foreach (var at in new[] { new Vector2i(175, 175), new Vector2i(176, 178), new Vector2i(181, 177) })
            {
                Assert.That(maps.GetTileRef(ground, grid, at).Tile.Variant, Is.EqualTo(ST14MultiTileSystem.GetVariant(big, at)),
                    $"{when}: the big floor is not put together at {at}.");
            }
        });
    }

    /// <summary>
    /// Quarter turns counter-clockwise
    /// </summary>
    private static int Turn(Angle angle)
    {
        return ((int) Math.Round(angle.Degrees / 90) % 4 + 4) % 4;
    }

    private static void Check(Robust.UnitTesting.RobustIntegrationTest.ServerIntegrationInstance server, EntityUid map, ST14SectorPlan plan, string when)
    {
        var entMan = server.EntMan;
        var mapId = entMan.GetComponent<TransformComponent>(map).MapID;
        var counts = Count(entMan, map);

        var ground = Ground(entMan, map);
        var decals = server.System<DecalSystem>().GetDecalsIntersecting(ground, new Box2(0f, 0f, ST14SectorGeometry.Size, ST14SectorGeometry.Size));

        var storm = entMan.EntityQuery<ST14SandstormWallComponent, TransformComponent>(true).Count(x => x.Item2.MapID == mapId);
        var spawns = entMan.EntityQuery<SpawnPointComponent, TransformComponent>(true).Count(x => x.Item2.MapID == mapId);
        var queens = entMan.EntityQuery<ST14SectorQueenSlotComponent, TransformComponent>(true).Count(x => x.Item2.MapID == mapId);

        Assert.Multiple(() =>
        {
            foreach (var group in plan.Entities.GroupBy(e => e.Id))
            {
                Assert.That(counts.GetValueOrDefault(group.Key), Is.EqualTo(group.Count()), $"{when}: {group.Key}.");
            }

            Assert.That(decals, Has.Count.EqualTo(plan.Decals.Count), $"{when}: decals.");
            Assert.That(decals.Select(d => (d.Decal.Id, d.Decal.Coordinates, Turn(d.Decal.Angle))).Except(plan.Decals.Select(d => (d.Id, d.Position, d.Turn))), Is.Empty,
                $"{when}: decals that lie elsewhere or are turned another way than the generator laid them.");
            Assert.That(storm, Is.GreaterThan(1000), $"{when}: the storm does not run along the edges.");
            Assert.That(spawns, Is.GreaterThan(20), $"{when}: spawn points.");
            Assert.That(queens, Is.GreaterThanOrEqualTo(2), $"{when}: queen places.");
        });

        CheckFloor(server, ground, when);
    }
}
