using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// The tunnels a sector has from the beginning. The hive has lived in them for long: they have widened here and there,
/// something glows and grows in them, webs hang on the walls and the floor is scratched by claws. What is dug later is bare
/// </summary>
public sealed partial class ST14CaveGenerator
{
    /// <summary>
    /// A tunnel is wider every so many stretches, by so much on either side at the most
    /// </summary>
    private const int LeastBetweenRooms = 13;
    private const int MostBetweenRooms = 21;
    private const float RoomWider = 2.1f;

    /// <summary>
    /// Thinks out where tunnels between the caves can go. None of them is dug yet
    /// </summary>
    public static ST14TunnelNetwork Connect(IReadOnlyList<ST14CavePlan> caves, int seed)
    {
        return caves.Count < 2
            ? new ST14TunnelNetwork(seed, new List<ST14TunnelRoute>())
            : new ST14TunnelNetwork(seed, new ST14UndergroundPlan(caves).Read(seed).Network(caves.Select(c => c.Queen).ToList()));
    }

    /// <summary>
    /// The level under a sector with its caves, and with some of the tunnels between them dug and furnished
    /// </summary>
    public static ST14UndergroundPlan LayUnderground(IReadOnlyList<ST14CavePlan> caves, ST14TunnelNetwork network, IReadOnlyCollection<ST14TunnelRoute> dug)
    {
        var under = new ST14UndergroundPlan(caves);
        if (dug.Count > 0)
            DigTunnels(under, under.Read(network.Seed), dug, network.Seed);

        return under;
    }

    /// <summary>
    /// Digs tunnels into a level that is not built yet, and furnishes them
    /// </summary>
    private static void DigTunnels(ST14UndergroundPlan under, ST14TunnelGround ground, IEnumerable<ST14TunnelRoute> routes, int seed)
    {
        var generator = new ST14CaveGenerator(seed);
        var opened = new HashSet<Vector2i>();
        var ways = new List<List<Vector2>>();
        foreach (var route in routes)
        {
            var room = generator._random.Next(LeastBetweenRooms / 2, MostBetweenRooms);
            for (var i = 1; i < route.Way.Count; i++)
            {
                if (i > room + 2)
                    room = i + generator._random.Next(LeastBetweenRooms, MostBetweenRooms);

                // not at the ends, and where something holds the tunnel goes on without a room
                var wider = i < 5 || i > route.Way.Count - 5 ? 0f : RoomWider * MathF.Max(0f, 1f - MathF.Abs(i - room) / 2.6f);
                if ((ground.Dig(route.Way[i - 1], route.Way[i], wider) ?? ground.Dig(route.Way[i - 1], route.Way[i])) is not { } dug)
                    continue;

                under.Take(dug);
                opened.UnionWith(dug.Opened);
            }

            ways.Add(route.Way);
        }

        generator.FurnishTunnels(under, ground, opened, ways);
    }

    private void FurnishTunnels(ST14UndergroundPlan under, ST14TunnelGround ground, HashSet<Vector2i> opened, List<List<Vector2>> ways)
    {
        if (opened.Count == 0)
            return;

        PaintTunnels(under, ground, opened, ways);
        var floors = SurveyTunnels(under, ground, opened);
        var walls = floors.Foot.Concat(floors.Side).Concat(floors.Brink).ToList();
        var plan = new ST14CavePlan { Entrances = [], Wall = under.Wall };
        var size = floors.All.Count;

        // rocks only where they leave the way free, that is in the wider parts
        Lean(plan, Rocks, walls, Some(size / 260f), 0.6f, 0.9f);
        Lean(plan, SmallRocks, walls, Some(size / 130f), 0.5f, 0.5f);
        Lean(plan, SmallStalagmites, walls, Some(size / 100f), 0f, 0.5f);
        for (var i = Some(size / 75f); i > 0; i--)
        {
            Put(plan, Rubble, Pick(walls) + new Vector2(Between(-0.4f, 0.4f), Between(-0.3f, 0.3f)), 1);
        }

        for (var i = 1 + Some(size / 62f); i > 0; i--)
        {
            Mushrooms(plan, Chance(0.6f) ? floors.Foot : floors.Side, 0.4f);
        }

        HangInTunnels(plan, floors, Some(size / 62f), Some(size / 170f));
        for (var i = Some(size / 120f); i > 0; i--)
        {
            Bunch(plan, Chance(0.7f) ? Reeds : Tufts, Pick(walls), _random.Next(2, 5), 0.9f, 1.5f);
        }

        // everybody who goes through leaves some scratches
        for (var i = size / 24; i > 0; i--)
        {
            var at = Pick(floors.All);
            for (var j = _random.Next(1, 4); j > 0; j--)
            {
                Put(plan, BrownMarks, at);
                at += new Vector2(Between(-1.6f, 1.6f), Between(-1.4f, 1.4f));
            }
        }

        for (var i = size / 20; i > 0; i--)
        {
            Put(plan, Chance(0.35f) ? Stones : Crumbs, Pick(floors.All), 2);
        }

        under.Entities.AddRange(plan.Entities);
        under.Decals.AddRange(plan.Decals);
    }

    /// <summary>
    /// Paints the tunnels and what is around them. Nothing is put on the floor of the caves, they are furnished already
    /// </summary>
    private void PaintTunnels(ST14UndergroundPlan under, ST14TunnelGround ground, HashSet<Vector2i> opened, List<List<Vector2>> ways)
    {
        const int around = 6;
        const float lane = 1.15f;
        var near = new HashSet<Vector2i>();
        foreach (var tile in opened)
        {
            for (var dy = -around; dy <= around; dy++)
            {
                for (var dx = -around; dx <= around; dx++)
                {
                    near.Add(tile + new Vector2i(dx, dy));
                }
            }
        }

        foreach (var tile in near)
        {
            var (x, y) = tile;
            _canvas.PaintTile(x, y, ground.IsRock(tile) ? ground.IsRock(tile - new Vector2i(0, 1)) ? RockCell : RimCell
                : !ground.IsFloor(tile) ? FaceCell
                : opened.Contains(tile) ? ST14Ground.None
                : Taken);
        }

        foreach (var way in ways)
        {
            for (var i = 1; i < way.Count; i++)
            {
                _canvas.PaintDisc(way[i].X, way[i].Y, lane, LaneCell);
                _canvas.PaintDisc((way[i].X + way[i - 1].X) / 2f, (way[i].Y + way[i - 1].Y) / 2f, lane, LaneCell);
            }
        }

        foreach (var thing in under.Entities.Where(e => near.Contains(e.Tile) && ST14TunnelGround.IsLoose(e.Id)))
        {
            _canvas.Paint(ST14SectorShapes.Get(thing.Id).Drawn, (int) MathF.Round((thing.Tile.X + thing.Shift.X) * PerTile), (int) MathF.Round((thing.Tile.Y + thing.Shift.Y) * PerTile), ST14Ground.Thing);
        }
    }

    private static Floors SurveyTunnels(ST14UndergroundPlan under, ST14TunnelGround ground, HashSet<Vector2i> opened)
    {
        var floors = new Floors();
        foreach (var tile in opened.OrderBy(t => t.Y).ThenBy(t => t.X))
        {
            var at = (Vector2) tile + new Vector2(0.5f);
            floors.All.Add(at);
            if (!ground.IsFloor(tile + Vector2i.Up))
                floors.Foot.Add(at);
            if (!ground.IsFloor(tile + Vector2i.Down))
                floors.Brink.Add(at);
            if (!ground.IsFloor(tile + Vector2i.Left) || !ground.IsFloor(tile + Vector2i.Right))
                floors.Side.Add(at);
        }

        // straight stretches of the walls over them
        var straight = WallPiece + nameof(Side.South);
        var rims = under.Entities
            .Where(e => e.Id.StartsWith(straight, StringComparison.Ordinal) && char.IsDigit(e.Id[straight.Length]) && opened.Contains(e.Tile - new Vector2i(0, under.Wall + 1)))
            .Select(e => e.Tile)
            .ToHashSet();

        foreach (var rim in rims.Where(r => !rims.Contains(r + Vector2i.Left)).OrderBy(r => r.Y).ThenBy(r => r.X))
        {
            var right = rim.X;
            while (rims.Contains(new Vector2i(right + 1, rim.Y)))
            {
                right++;
            }

            floors.Fronts.Add((rim.X, right, rim.Y));
        }

        return floors;
    }

    private void HangInTunnels(ST14CavePlan plan, Floors floors, int webs, int fungi)
    {
        if (floors.Fronts.Count == 0)
            return;

        for (var i = 0; i < webs; i++)
        {
            var (left, right, rim) = Pick(floors.Fronts);
            if (right > left && Chance(0.6f))
                Put(plan, HangingWebs, new Vector2(Between(left + 1f, right), rim - 0.75f), 0, 2);
            else
                Put(plan, StandingWebs, new Vector2(Between(left, right + 1f), rim - plan.Wall + 0.1f), 0);
        }

        for (var i = 0; i < fungi; i++)
        {
            var (left, right, rim) = Pick(floors.Fronts);
            var kind = Chance(0.6f) ? BlueShelves : RedShelves;
            for (var j = 2 + (right - left) * 2; j > 0; j--)
            {
                Put(plan, kind, new Vector2(Between(left - 0.4f, right + 1.4f), Between(rim - plan.Wall + 1.1f, rim - 0.3f)), 2, 2);
            }
        }
    }
}
