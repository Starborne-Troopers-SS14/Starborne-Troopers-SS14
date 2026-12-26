using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Where a tunnel from one cave to another goes. It leaves the cave through a wall with nothing in front of it, keeps off
/// the other caves and winds through the rock the way bugs would dig, not along a ruler
/// </summary>
public sealed partial class ST14TunnelGround
{
    /// <summary>
    /// The length of the stretches a tunnel is dug in, in tiles
    /// </summary>
    public const float Stretch = 1.5f;

    /// <summary>
    /// Rock left between a tunnel and what is open beside, over and under it. Over it the face of its own wall comes on top
    /// </summary>
    private const int Apart = 6;

    /// <summary>
    /// How far round its two caves a tunnel may go
    /// </summary>
    private const int Detour = 45;

    // what a step costs: over open floor, through a narrow place, through a rock lying there, through solid rock
    private const float FloorCost = 0.3f;
    private const float NarrowCost = 1.5f;
    private const float LooseCost = 3f;
    private const float RockCost = 1f;
    private const float WindingCost = 2.6f;
    private const float NearCost = 3f;
    private const float BrinkCost = 6f;

    /// <summary>
    /// The points a tunnel between two places goes through, the first and the last lie on open floor. Null when there is no
    /// way for one
    /// </summary>
    public List<Vector2>? Route(Vector2 from, Vector2 to)
    {
        const int tries = 5;
        var (start, end) = (ST14SectorLayout.Tile(from), ST14SectorLayout.Tile(to));
        if (CaveAt(start) == 0 || CaveAt(end) == 0 || CaveAt(start) == CaveAt(end))
            return null;

        var costs = Costs(CaveAt(start), CaveAt(end));
        var (here, there) = (Roomy(start), Roomy(end));
        foreach (var tile in here.Concat(there))
        {
            costs[tile] = FloorCost;
        }

        for (var i = 0; i < tries; i++)
        {
            if (Walk(costs, start, end) is not { } path || Points(costs, path, here, there, MathF.Max(0f, 1f - i * 0.4f)) is not { } way)
                return null;

            if (TryOut(way, start, end) is not { } stuck)
                return way;

            // something holds there: round it then
            const int around = 4;
            var (x, y) = ST14SectorLayout.Tile(stuck);
            for (var dy = -around; dy <= around; dy++)
            {
                for (var dx = -around; dx <= around; dx++)
                {
                    if (IsInside(x + dx, y + dy) && !IsFloor(x + dx, y + dy))
                        costs[At(x + dx, y + dy)] += 40f;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The tiles one gets to from a place with a tile to spare on every side, so the largest bug does too
    /// </summary>
    private HashSet<int> Roomy(Vector2i from)
    {
        var tiles = new HashSet<int>();
        if (!HasRoom(from.X, from.Y))
            return tiles;

        var queue = new Queue<Vector2i>();
        tiles.Add(At(from.X, from.Y));
        queue.Enqueue(from);
        while (queue.TryDequeue(out var at))
        {
            foreach (var (dx, dy) in ST14CaveGenerator.Around)
            {
                var (x, y) = (at.X + dx, at.Y + dy);
                if (HasRoom(x, y) && tiles.Add(At(x, y)))
                    queue.Enqueue(new Vector2i(x, y));
            }
        }

        return tiles;

        bool HasRoom(int x, int y)
        {
            if (!IsFloor(x, y) || _loose[At(x, y)] > 0)
                return false;

            foreach (var (dx, dy) in ST14CaveGenerator.Around)
            {
                // the corners of the rock are cut off, those of what stands on the floor are not
                if (dx * dy == 0 && !IsFloor(x + dx, y + dy) || _loose[At(x + dx, y + dy)] > 0)
                    return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Digs a tunnel on a copy of the level. The point where it gets stuck, null when it comes through
    /// </summary>
    private Vector2? TryOut(List<Vector2> way, Vector2i start, Vector2i end)
    {
        var copy = Clone();
        for (var i = 1; i < way.Count; i++)
        {
            if (copy.Dig(way[i - 1], way[i]) == null && copy.Refusal != ST14DigRefusal.Open)
                return way[i];
        }

        // the first point with too little room around it
        var roomy = copy.Roomy(start);
        return roomy.Contains(At(end.X, end.Y)) ? null : way.FirstOrDefault(p => !roomy.Contains(TileAt(p)), way[^1]);

    }

    /// <summary>
    /// What it costs to go through every tile
    /// </summary>
    private float[] Costs(int from, int to)
    {
        // how many tiles of a kind lie in any box, summed up from the corner
        var own = Sums(i => _open[i] && First(CaveBeside(i)) is var cave && (cave == from || cave == to));
        var other = Sums(i => _open[i] && First(CaveBeside(i)) is > 0 and var cave && cave != from && cave != to);
        var hard = Sums(i => _hard[i] != ST14DigRefusal.None);
        var brink = Sums(i => _void[i] || _firm[i]);
        var costs = new float[Size * Size];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                costs[At(x, y)] = Cost(x, y);
            }
        }

        return costs;

        float Cost(int x, int y)
        {
            if (Count(other, x - Apart, y - Apart, x + Apart, y + Apart + Wall) > 0)
                return float.PositiveInfinity;

            if (IsFloor(x, y))
            {
                // too narrow for the largest bug, or a rock lies there: off the edge of a chasm and off the ledges
                return (_loose[At(x, y)] > 0 ? LooseCost : NarrowCost) + (Count(brink, x - 2, y - 2, x + 2, y + 2) > 0 ? BrinkCost : 0f);
            }

            if (_void[At(x, y)] || _firm[At(x, y)] || Count(hard, x - 3, y - 3, x + 3, y + Wall + 4) > 0)
                return float.PositiveInfinity;

            var winding = MathF.Max(0f, Noise(new Vector2(x, y), 17f, 3) + 0.35f) + MathF.Max(0f, Noise(new Vector2(x, y), 7f, 4)) * 0.4f;
            return RockCost + winding * WindingCost + (Count(own, x - Apart, y - Apart, x + Apart, y + Apart + Wall) > 0 ? NearCost : 0f);
        }
    }

    /// <summary>
    /// The cave the face of a wall or a chasm belongs to: that of the nearest floor
    /// </summary>
    private int CaveBeside(int at)
    {
        if (_cave[at] != 0)
            return _cave[at];

        for (var reach = 1; reach <= Wall + 3; reach++)
        {
            foreach (var step in new[] { -Size, -1, 1, Size })
            {
                var there = at + step * reach;
                if ((uint) there < _cave.Length && _cave[there] != 0)
                    return _cave[there];
            }
        }

        return 0;
    }

    private static int TileAt(Vector2 point)
    {
        var (x, y) = ST14SectorLayout.Tile(point);
        return At(x, y);
    }

    private static int[] Sums(Func<int, bool> match)
    {
        const int width = Size + 1;
        var sums = new int[width * width];
        for (var y = 0; y < Size; y++)
        {
            var row = 0;
            for (var x = 0; x < Size; x++)
            {
                if (match(At(x, y)))
                    row++;

                sums[(y + 1) * width + x + 1] = sums[y * width + x + 1] + row;
            }
        }

        return sums;
    }

    private static int Count(int[] sums, int left, int bottom, int right, int top)
    {
        const int width = Size + 1;
        (left, bottom) = (Math.Clamp(left, 0, Size), Math.Clamp(bottom, 0, Size));
        (right, top) = (Math.Clamp(right + 1, 0, Size), Math.Clamp(top + 1, 0, Size));
        return sums[top * width + right] - sums[bottom * width + right] - sums[top * width + left] + sums[bottom * width + left];
    }

    /// <summary>
    /// The cheapest way from one tile to another
    /// </summary>
    private static List<Vector2i>? Walk(float[] costs, Vector2i start, Vector2i end)
    {
        var (left, right) = (Math.Max(0, Math.Min(start.X, end.X) - Detour), Math.Min(Size - 1, Math.Max(start.X, end.X) + Detour));
        var (bottom, top) = (Math.Max(0, Math.Min(start.Y, end.Y) - Detour), Math.Min(Size - 1, Math.Max(start.Y, end.Y) + Detour));
        var ways = new float[Size * Size];
        var last = new int[Size * Size];
        Array.Fill(ways, float.PositiveInfinity);
        ways[At(start.X, start.Y)] = 0f;
        var queue = new PriorityQueue<Vector2i, float>();
        queue.Enqueue(start, 0f);
        while (queue.TryDequeue(out var at, out var way))
        {
            if (at == end)
                break;

            var here = At(at.X, at.Y);
            if (way > ways[here])
                continue;

            foreach (var (dx, dy) in ST14CaveGenerator.Around)
            {
                var (x, y) = (at.X + dx, at.Y + dy);
                if (x < left || x > right || y < bottom || y > top)
                    continue;

                var there = At(x, y);
                var next = way + (costs[here] + costs[there]) / 2f * (dx != 0 && dy != 0 ? 1.41421f : 1f);
                if (next >= ways[there])
                    continue;

                ways[there] = next;
                last[there] = here;
                queue.Enqueue(new Vector2i(x, y), next);
            }
        }

        if (float.IsInfinity(ways[At(end.X, end.Y)]))
            return null;

        var path = new List<Vector2i> { end };
        while (path[^1] != start)
        {
            var before = last[At(path[^1].X, path[^1].Y)];
            path.Add(new Vector2i(before % Size, before / Size));
        }

        path.Reverse();
        return path;
    }

    /// <summary>
    /// The part of a way that has to be dug, as a smooth line with a point for every stretch. It swings to and fro by up to
    /// <paramref name="swing"/> times the most
    /// </summary>
    private List<Vector2>? Points(float[] costs, List<Vector2i> path, HashSet<int> from, HashSet<int> to, float swing)
    {
        // some steps on the open floor at either end, so the way in is as wide as the rest
        const int into = 2;
        const int knots = 6;
        const float most = 3.6f;
        var first = path.FindLastIndex(t => from.Contains(At(t.X, t.Y)));
        var last = first < 0 ? -1 : path.FindIndex(first, t => to.Contains(At(t.X, t.Y)));
        if (last < 0)
            return null;

        first = Math.Max(0, first - into);
        last = Math.Min(path.Count - 1, last + into);
        var line = new List<Vector2>();
        for (var i = first; i < last; i += knots)
        {
            line.Add((Vector2) path[i] + new Vector2(0.5f));
        }

        if (line.Count > 1 && last - (first + (line.Count - 1) * knots) < knots / 2)
            line.RemoveAt(line.Count - 1);

        line.Add((Vector2) path[last] + new Vector2(0.5f));
        var straight = line.ToArray();
        for (var i = 2; i < line.Count - 2; i++)
        {
            var along = Vector2.Normalize(straight[i + 1] - straight[i - 1]);
            var knot = straight[i] + new Vector2(-along.Y, along.X) * Noise(straight[i], 9f, 7) * most * swing;
            var tile = ST14SectorLayout.Tile(knot);
            if (IsInside(tile.X, tile.Y) && !IsFloor(tile) && float.IsFinite(costs[At(tile.X, tile.Y)]))
                line[i] = knot;
        }

        // through all of the knots, without a corner at any
        var fine = new List<Vector2> { line[0] };
        for (var i = 1; i < line.Count; i++)
        {
            var (a, b, c, d) = (line[Math.Max(0, i - 2)], line[i - 1], line[i], line[Math.Min(line.Count - 1, i + 1)]);
            const int parts = 10;
            for (var n = 1; n <= parts; n++)
            {
                var t = n / (float) parts;
                fine.Add(0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * t * t + (3f * b - a - 3f * c + d) * t * t * t));
            }
        }

        var way = new List<Vector2> { fine[0] };
        var walked = 0f;
        for (var i = 1; i < fine.Count; i++)
        {
            walked += (fine[i] - fine[i - 1]).Length();
            if (walked < Stretch)
                continue;

            way.Add(fine[i]);
            walked = 0f;
        }

        if ((way[^1] - fine[^1]).Length() > 0.1f)
            way.Add(fine[^1]);

        return way;
    }

    /// <summary>
    /// The network of the tunnels of a hive: between which places there is one, and where it goes. Every place can be
    /// reached from every other, and here and there one can go in a circle
    /// </summary>
    public List<ST14TunnelRoute> Network(IReadOnlyList<Vector2> places)
    {
        // how many tunnels there are more than it takes to join all the places, and how much of a detour each spares
        const int loops = 2;
        const float spares = 1.25f;
        var routes = new List<ST14TunnelRoute>();
        var pairs = Enumerable.Range(0, places.Count)
            .SelectMany(a => Enumerable.Range(a + 1, places.Count - a - 1).Select(b => (A: a, B: b)))
            .OrderBy(p => (places[p.A] - places[p.B]).Length())
            .ToList();

        // the shortest first, each if it joins what was not joined yet
        foreach (var (a, b) in pairs.ToList())
        {
            if (!float.IsInfinity(WayBetween(routes, places.Count, a, b)) || Route(places[a], places[b]) is not { } way)
                continue;

            routes.Add(new ST14TunnelRoute(a, b, way));
            pairs.Remove((a, b));
        }

        for (var i = 0; i < loops; i++)
        {
            var detours = pairs
                .Select(p => (Pair: p, Detour: WayBetween(routes, places.Count, p.A, p.B) / (places[p.A] - places[p.B]).Length()))
                .Where(p => p.Detour > spares && float.IsFinite(p.Detour))
                .OrderByDescending(p => p.Detour);

            foreach (var (pair, _) in detours)
            {
                pairs.Remove(pair);
                if (Route(places[pair.A], places[pair.B]) is not { } way)
                    continue;

                routes.Add(new ST14TunnelRoute(pair.A, pair.B, way));
                break;
            }
        }

        return routes;
    }

    /// <summary>
    /// How long the way through the tunnels from one place to another is, infinite when there is none
    /// </summary>
    private static float WayBetween(List<ST14TunnelRoute> routes, int places, int from, int to)
    {
        var ways = new float[places];
        Array.Fill(ways, float.PositiveInfinity);
        ways[from] = 0f;
        for (var round = 0; round < places; round++)
        {
            foreach (var route in routes)
            {
                ways[route.To] = MathF.Min(ways[route.To], ways[route.From] + route.Length);
                ways[route.From] = MathF.Min(ways[route.From], ways[route.To] + route.Length);
            }
        }

        return ways[to];
    }
}
