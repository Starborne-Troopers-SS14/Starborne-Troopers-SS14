using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// The place of the queen and of those who wake up around her. They are chosen before anything is put into the cave, so
/// nothing comes to stand on them, nor on the way there
/// </summary>
public sealed partial class ST14CaveGenerator
{
    /// <summary>
    /// How many larvae find a place of their own beside the queen
    /// </summary>
    private const int LarvaPlaces = 10;

    /// <summary>
    /// Half the width of the way kept free through the middle of every passage, in tiles
    /// </summary>
    private const float LaneHalf = 1.35f;

    private bool Settle(Hollow pit)
    {
        KeepLanes(pit);

        var den = pit.Rooms[^1];
        var best = -1f;
        var queen = (X: 0, Y: 0);
        for (var y = 3; y < Hollow.Height - 3; y++)
        {
            for (var x = 3; x < Hollow.Width - 4; x++)
            {
                var tile = pit.Tile(x, y);
                var depth = Depth(den, new Vector2(tile.X + 0.5f, tile.Y + 0.5f));
                if (depth <= best || !QueenFits(pit, x, y))
                    continue;

                best = depth;
                queen = (x, y);
            }
        }

        if (best < 0f)
            return false;

        var seat = pit.Tile(queen.X, queen.Y);
        pit.Queen = new Vector2(seat.X + 0.5f, seat.Y + 0.5f);
        for (var dy = -3; dy <= 2; dy++)
        {
            for (var dx = -3; dx <= 4; dx++)
            {
                pit.Lane[Hollow.At(queen.X + dx, queen.Y + dy)] = true;
            }
        }

        var ways = WaysFrom(pit, queen);
        pit.WayToQueen = pit.Entrances.Min(e => ways[pit.Index(e + new Vector2i(1, 0))]);
        foreach (var start in pit.Entrances.Select(e => e + new Vector2i(1, 0)).Concat(pit.Rooms.Select(r => ST14SectorLayout.Tile(r.Middle))))
        {
            KeepWay(pit, ways, start, 1);
        }

        if (Place(pit, ways, 5f, 13f, 2, new List<Vector2i>()) is not { } brain)
            return false;

        pit.Brain = brain;
        var places = new List<Vector2i> { brain };
        for (var i = 0; i < LarvaPlaces; i++)
        {
            if (Place(pit, ways, 3.5f, 14f, 1, places) is not { } larva)
                break;

            places.Add(larva);
            pit.Larvae.Add(larva);
        }

        foreach (var place in places)
        {
            KeepWay(pit, ways, place, 0);
        }

        return pit.Larvae.Count >= LarvaPlaces / 2;
    }

    /// <summary>
    /// Floor under all of her, and beside her where a larva comes to lie when it is born
    /// </summary>
    private static bool QueenFits(Hollow pit, int x, int y)
    {
        for (var dy = -2; dy <= 1; dy++)
        {
            for (var dx = -2; dx <= 3; dx++)
            {
                if (!pit.IsFloor(x + dx, y + dy))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The middle of every passage from room to room stays free of anything solid, and so does the way round a chasm
    /// </summary>
    private static void KeepLanes(Hollow pit)
    {
        for (var y = 0; y < Hollow.Height; y++)
        {
            for (var x = 0; x < Hollow.Width; x++)
            {
                if (!pit.IsFloor(x, y))
                    continue;

                var tile = pit.Tile(x, y);
                var at = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
                pit.Lane[Hollow.At(x, y)] = pit.Mouths[Hollow.At(x, y)] == Mouth.Way || IsOnBank(pit, x, y, FreeBank) || pit.Ways.Any(way => Distance(way, at) < LaneHalf);
            }
        }
    }

    /// <summary>
    /// The passages were thought out before the walls stood, and here and there a wall came to stand in one of them. So
    /// the way somebody really walks from a place to the queen stays free too
    /// </summary>
    private static void KeepWay(Hollow pit, float[] ways, Vector2i from, int half)
    {
        var at = pit.Index(from);
        if (!float.IsFinite(ways[at]))
            return;

        while (ways[at] > 0f)
        {
            var (x, y) = (at % Hollow.Width, at / Hollow.Width);
            for (var dy = -half; dy <= half; dy++)
            {
                for (var dx = -half; dx <= half; dx++)
                {
                    pit.Lane[Hollow.At(x + dx, y + dy)] = true;
                }
            }

            var next = new[] { at + 1, at - 1, at + Hollow.Width, at - Hollow.Width };
            at = next.MinBy(i => ways[i]);
        }
    }

    /// <summary>
    /// Steps from a tile to every other one, straight ones only
    /// </summary>
    private static float[] WaysFrom(Hollow pit, (int X, int Y) start)
    {
        var ways = new float[Hollow.Width * Hollow.Height];
        Array.Fill(ways, float.PositiveInfinity);
        ways[Hollow.At(start.X, start.Y)] = 0f;
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue(start);
        while (queue.TryDequeue(out var at))
        {
            foreach (var (dx, dy) in Around)
            {
                var (x, y) = (at.X + dx, at.Y + dy);
                if (dx != 0 && dy != 0 || !pit.IsFloor(x, y) || ways[Hollow.At(x, y)] < float.PositiveInfinity)
                    continue;

                ways[Hollow.At(x, y)] = ways[Hollow.At(at.X, at.Y)] + 1f;
                queue.Enqueue((x, y));
            }
        }

        return ways;
    }

    /// <summary>
    /// A free tile some way from the queen with open floor around it, off the other places. It is kept free from now on
    /// </summary>
    private Vector2i? Place(Hollow pit, float[] ways, float from, float to, int room, List<Vector2i> places)
    {
        const float apart = 1.9f;
        for (var tries = 0; tries < 400; tries++)
        {
            var at = _random.Next(ways.Length);
            if (ways[at] < from || ways[at] > to)
                continue;

            var (x, y) = (at % Hollow.Width, at / Hollow.Width);
            var tile = pit.Tile(at);
            if (places.Any(p => ((Vector2) p - (Vector2) tile).Length() < apart) ||
                InTheWayOfTheQueen(pit, ways, x, y) || IsOnBank(pit, x, y, SafeBank) || !Clear(x, y))
            {
                continue;
            }

            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    pit.Lane[Hollow.At(x + dx, y + dy)] = true;
                }
            }

            return tile;
        }

        return null;

        bool Clear(int x, int y)
        {
            for (var dy = -room; dy <= room; dy++)
            {
                for (var dx = -room; dx <= room; dx++)
                {
                    if (!pit.IsFloor(x + dx, y + dy))
                        return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Under the queen herself, or where her larvae come out
    /// </summary>
    private static bool InTheWayOfTheQueen(Hollow pit, float[] ways, int x, int y)
    {
        var queen = Array.IndexOf(ways, 0f);
        var dx = x - queen % Hollow.Width;
        var dy = y - queen / Hollow.Width;
        return dx is >= -3 and <= 4 && dy is >= -3 and <= 2;
    }
}
