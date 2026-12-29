#nullable enable
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Content.Client._ST14.Sectors;
using Content.IntegrationTests.Fixtures;
using Content.Server._ST14.Sectors;
using Content.Server._ST14.Sectors.Generator;
using Content.Shared._ST14.Sectors;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The map of the ground: what stands on a sector is on it, every terrain looks different, and it says nothing it should not
/// </summary>
[TestFixture]
[TestOf(typeof(ST14SurfaceDraft))]
public sealed class ST14SurfaceMapTest : GameTest
{
    private const int Side = ST14SurfaceSheet.Side;
    private const int PerTile = ST14SurfaceSheet.PerTile;

    /// <summary>
    /// Bytes a sector may take on its way to a player. Before there were quarters of tiles it took 30625
    /// </summary>
    private const int MostBytes = 36000;

    /// <summary>
    /// A sector of every terrain of the war is laid out on a map and read off it again
    /// </summary>
    [Test]
    public async Task MapShowsWhatIsThereTest()
    {
        var server = Pair.Server;
        var styles = new List<ST14SectorStylePrototype>();
        await server.WaitPost(() => styles.AddRange(server.ProtoMan.EnumeratePrototypes<ST14SectorStylePrototype>().Where(s => s.Terrain >= 0)));
        var plans = await Task.WhenAll(styles.Select(style => Task.Run(() => ST14SectorGenerator.Generate(style, 1))));

        var colours = new List<(string Style, Vector3 Colour)>();
        foreach (var plan in plans)
        {
            var map = EntityUid.Invalid;
            await server.WaitPost(() =>
            {
                map = server.System<SharedMapSystem>().CreateMap(out _, runMapInit: false);
                server.System<ST14SectorGeneratorSystem>().Build(map, plan);
            });

            var (data, dark, sheet) = await Read(map);
            Assert.Multiple(() =>
            {
                Assert.That(data, Has.Length.LessThan(MostBytes), $"{plan.Style}: the map takes too long to send.");
                CheckGround(plan, sheet);
                CheckMountains(plan, sheet);
            });

            colours.Add((plan.Style, ColourOf(sheet, dark)));
            await CheckSecrets(map, plan, data);
            await CheckBuilding(map, plan, sheet);
            await server.WaitPost(() => server.EntMan.DeleteEntity(map));
        }

        // no two terrains are taken for each other, nor any of them for the cold floor of the caves
        Assert.Multiple(() =>
        {
            foreach (var (style, colour) in colours)
            {
                TestContext.Out.WriteLine($"{style}: {colour.X:0} {colour.Y:0} {colour.Z:0}");
                Assert.That(colour.X - colour.Z, Is.GreaterThan(20f), $"{style} is a cold colour.");
                foreach (var (other, another) in colours.Where(c => string.CompareOrdinal(c.Style, style) > 0))
                {
                    Assert.That((colour - another).Length(), Is.GreaterThan(12f), $"{style} and {other} look the same.");
                }
            }
        });
    }

    /// <summary>
    /// What can be walked on is open on the map, the storm is no wall, and the rocks are there
    /// </summary>
    private static void CheckGround(ST14SectorPlan plan, ST14SurfaceSheet sheet)
    {
        foreach (var point in plan.Points)
        {
            Assert.That(CellsOf(point).All(at => IsOpen(sheet[at])), $"{plan.Style}: there is something on the resource point {point}.");
        }

        for (var edge = 0; edge < 6; edge++)
        {
            foreach (var inset in new[] { -2f, 14f })
            {
                var tile = ST14SectorLayout.Tile(ST14SectorLayout.AlongEdge(edge, inset, 0f));
                Assert.That(CellsOf(tile).All(at => IsOpen(sheet[at])), $"{plan.Style}: the landing strip along edge {edge} is not open.");
            }
        }

        foreach (var (id, tile) in plan.Entities.Where(e => e.Id.StartsWith("ST14RockFormation")))
        {
            Assert.That(CellsOf(tile).Any(at => !IsOpen(sheet[at])), $"{plan.Style}: {id} at {tile} is not on the map.");
        }
    }

    /// <summary>
    /// Mountains are where their pieces are drawn, a face has its edge on top, and a hill nobody can climb is solid
    /// </summary>
    private static void CheckMountains(ST14SectorPlan plan, ST14SurfaceSheet sheet)
    {
        foreach (var (id, tile) in plan.Entities.Where(e => e.Id.StartsWith("ST14WallRock")))
        {
            var shape = ST14SectorShapes.Get(id).Solid;
            var cells = shape.Cells.Select(c => (X: c.X * PerTile / ST14SectorShapes.CellsPerTile, Y: c.Y * PerTile / ST14SectorShapes.CellsPerTile)).Distinct().ToList();
            var shown = cells.Count(c => IsCliff(sheet.Get(tile.X * PerTile + c.X, tile.Y * PerTile + c.Y)));
            Assert.That(shown, Is.GreaterThanOrEqualTo(cells.Count * 0.7f), $"{plan.Style}: {id} at {tile} is not on the map.");
        }

        for (var at = 0; at < Side * (Side - 1); at++)
        {
            if (sheet[at] == ST14SurfaceCell.Face)
                Assert.That(IsCliff(sheet[at + Side]), $"{plan.Style}: a face without an edge at {at % Side / PerTile}, {at / Side / PerTile}.");
        }

        Assert.That(ClosedTops(sheet), Is.GreaterThanOrEqualTo(plan.Hills * 0.6f), $"{plan.Style}: the tops of the steep hills are open ground.");
    }

    /// <summary>
    /// Nobody finds a cave or a hole on the map: with plain faces in the place of the arches, and without the holes, it is
    /// the same to the last byte
    /// </summary>
    private async Task CheckSecrets(EntityUid map, ST14SectorPlan plan, byte[] data)
    {
        var server = Pair.Server;
        await server.WaitPost(() =>
        {
            var (arches, holes) = (new List<EntityUid>(), new List<EntityUid>());
            var things = server.EntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (things.MoveNext(out var uid, out var meta, out var xform))
            {
                if (xform.MapUid != map)
                    continue;

                if (meta.EntityPrototype?.ID == ST14SectorGenerator.CaveEntrance)
                    arches.Add(uid);
                else if (meta.EntityPrototype?.ID.Contains("Pit") == true)
                    holes.Add(uid);
            }

            Assert.That(arches, Has.Count.EqualTo(plan.Caves.Sum(cave => cave.Entrances.Length)).And.Not.Empty, $"{plan.Style}: no cave to look for.");
            Assert.That(holes, Is.Not.Empty, $"{plan.Style}: no hole to look for.");
            foreach (var arch in arches)
            {
                for (var i = 0; i < 2; i++)
                {
                    server.EntMan.SpawnAttachedTo(ST14SurfaceDraft.Face, server.Transform(arch).Coordinates.Offset(new Vector2(2 * i, 0)));
                }
            }

            foreach (var uid in arches.Concat(holes))
            {
                server.EntMan.DeleteEntity(uid);
            }
        });
        Assert.That((await Read(map)).Data, Is.EqualTo(data), $"{plan.Style}: the map gives an arch or a hole away.");
    }

    /// <summary>
    /// A building is something solid like any rock, and nothing more
    /// </summary>
    private async Task CheckBuilding(EntityUid map, ST14SectorPlan plan, ST14SurfaceSheet before)
    {
        var server = Pair.Server;
        var tile = plan.Points[0] + new Vector2i(4, 0);
        Assert.That(CellsOf(tile).All(at => before[at] == ST14SurfaceCell.Ground), $"{plan.Style}: {tile} is not free to build on.");
        await server.WaitPost(() =>
        {
            var things = server.Transform(map).ChildEnumerator;
            Assert.That(things.MoveNext(out var grid));
            server.EntMan.SpawnAttachedTo("WallSolid", new EntityCoordinates(grid, tile + new Vector2(0.5f)));
        });
        var after = (await Read(map)).Sheet;
        var changed = Enumerable.Range(0, Side * Side).Where(at => before[at] != after[at]).ToList();
        Assert.That(changed, Is.EquivalentTo(CellsOf(tile)), $"{plan.Style}: more than the building has changed.");
        Assert.That(changed.All(at => after[at] == ST14SurfaceCell.Solid), $"{plan.Style}: the building is not simply solid.");
    }

    private async Task<(byte[] Data, float Dark, ST14SurfaceSheet Sheet)> Read(EntityUid map)
    {
        Task<(byte[] Ground, float Dark)> reading = default!;
        var clock = new Stopwatch();
        await Pair.Server.WaitPost(() =>
        {
            clock.Start();
            reading = Pair.Server.System<ST14BattleMapSystem>().ReadSurface(map);
            clock.Stop();
        });
        var beside = Stopwatch.StartNew();
        var (data, dark) = await reading;
        TestContext.Out.WriteLine($"read in {clock.Elapsed.TotalMilliseconds:0.0} ms, {beside.Elapsed.TotalMilliseconds:0.0} ms beside the game, {data.Length} bytes");
        var sheet = ST14SurfaceSheet.Unpack(data);
        Assert.That(sheet, Is.Not.Null);
        return (data, dark, sheet!);
    }

    /// <summary>
    /// A sheet comes out of the network as it went in, and nonsense does no harm
    /// </summary>
    [Test]
    public void SheetTravelsTest()
    {
        var random = new System.Random(7);
        var from = new ST14SurfaceSheet();
        for (var at = 0; at < Side * Side;)
        {
            // runs of every length there can be, with the odd whole sheet of nothing before them
            var cell = (ST14SurfaceCell) random.Next((int) ST14SurfaceCell.Solid + 1);
            for (var end = Math.Min(Side * Side, at + (int) MathF.Pow(2f, random.NextSingle() * 16f)); at < end; at++)
            {
                from[at] = cell;
            }
        }

        for (var i = 0; i < ST14SurfaceSheet.Squares * ST14SurfaceSheet.Squares * ST14SurfaceSheet.Covers; i++)
        {
            var (square, cover) = (i / ST14SurfaceSheet.Covers, (ST14SurfaceCover) (i % ST14SurfaceSheet.Covers));
            from.SetCover(square % ST14SurfaceSheet.Squares, square / ST14SurfaceSheet.Squares, cover, random.NextSingle() * 0.7f);
        }

        var data = from.Pack();
        var to = ST14SurfaceSheet.Unpack(data)!;
        Assert.That(Enumerable.Range(0, Side * Side).Where(at => from[at] != to[at]), Is.Empty);
        Assert.That(to.Pack(), Is.EqualTo(data));

        // the smaller a share the closer it is kept
        foreach (var share in new[] { 0f, 0.002f, 0.02f, 0.1f, 0.3f, 0.5f })
        {
            from.SetCover(3, 4, ST14SurfaceCover.Stone, share);
            Assert.That(from.GetCover(3, 4, ST14SurfaceCover.Stone), Is.EqualTo(share).Within(0.001f + share * 0.25f));
        }

        Assert.That(ST14SurfaceSheet.Unpack([]), Is.Null);
        Assert.That(ST14SurfaceSheet.Unpack(data[..^1]), Is.Null, "Half a sheet.");
        Assert.That(ST14SurfaceSheet.Unpack([.. data, 0]), Is.Null, "More than a sheet.");
        Assert.That(ST14SurfaceSheet.Unpack([(int) ST14SurfaceCell.Solid + 1, .. data]), Is.Null, "A cell of no kind.");
        Assert.That(ST14SurfaceSheet.Unpack([0xF1, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F]), Is.Null, "A run without an end.");
        for (var i = 0; i < 200; i++)
        {
            var noise = new byte[random.Next(4000)];
            random.NextBytes(noise);
            ST14SurfaceSheet.Unpack(noise);
        }
    }

    /// <summary>
    /// The colour a player sees the open ground of a sector in, in the middle of it
    /// </summary>
    private static Vector3 ColourOf(ST14SurfaceSheet sheet, float dark)
    {
        const int from = 70, across = 16, squares = 12;
        var painter = new ST14SurfacePainter(sheet, dark, 1);
        var pixels = new Rgba32[across * across * PerTile * PerTile];
        var (sum, count) = (Vector3.Zero, 0);
        for (var i = 0; i < squares * squares; i++)
        {
            var (left, bottom) = (from + i % squares * across, from + i / squares * across);
            painter.Paint(left, bottom, new Vector2i(across, across), pixels);
            for (var at = 0; at < pixels.Length; at++)
            {
                var (x, y) = (left * PerTile + at % (across * PerTile), (bottom + across) * PerTile - 1 - at / (across * PerTile));
                if (sheet.Get(x, y) != ST14SurfaceCell.Ground)
                    continue;

                sum += new Vector3(pixels[at].R, pixels[at].G, pixels[at].B);
                count++;
            }
        }

        return sum / count;
    }

    private static int ClosedTops(ST14SurfaceSheet sheet)
    {
        const int least = 12;
        var tops = 0;
        var seen = new HashSet<int>();
        for (var start = 0; start < Side * Side; start++)
        {
            if (sheet[start] != ST14SurfaceCell.Top || !seen.Add(start))
                continue;

            var top = new List<int> { start };
            for (var i = 0; i < top.Count; i++)
            {
                top.AddRange(new[] { top[i] - 1, top[i] + 1, top[i] - Side, top[i] + Side }.Where(at => sheet[at] == ST14SurfaceCell.Top && seen.Add(at)));
            }

            if (top.Count >= least)
                tops++;
        }

        return tops;
    }

    private static IEnumerable<int> CellsOf(Vector2i tile)
    {
        return Enumerable.Range(0, PerTile * PerTile).Select(i => (tile.Y * PerTile + i / PerTile) * Side + tile.X * PerTile + i % PerTile);
    }

    private static bool IsOpen(ST14SurfaceCell cell)
    {
        return cell is >= ST14SurfaceCell.Ground and <= ST14SurfaceCell.Height;
    }

    private static bool IsCliff(ST14SurfaceCell cell)
    {
        return cell is ST14SurfaceCell.Rim or ST14SurfaceCell.Face;
    }
}
