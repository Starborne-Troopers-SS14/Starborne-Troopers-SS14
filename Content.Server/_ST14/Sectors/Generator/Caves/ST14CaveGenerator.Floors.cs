using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// The ground of a cave: earth lying over moss in ragged patches. Every tile of earth is drawn for the way its neighbours
/// are, and only earth on moss is: two kinds of earth never touch and neither do two kinds of moss
/// </summary>
public sealed partial class ST14CaveGenerator
{
    internal const string FloorTile = "ST14FloorCave";

    /// <summary>
    /// The variants of a tile of earth: the edges first, then the plain ones
    /// </summary>
    internal const int Edges = 46;

    /// <summary>
    /// How often each of the sixteen plain variants is used: the artist hardly ever took those with a dent in the middle
    /// of the tile, or two of them would lie side by side all over the floor
    /// </summary>
    private static readonly float[] PlainWeights =
    [
        4f, 7f, 0.4f, 0.2f,
        7f, 3f, 0.4f, 0.2f,
        0.4f, 0.4f, 0.3f, 0.3f,
        0.4f, 0.4f, 0.3f, 0.3f,
    ];

    private static readonly float[] StonyWeights =
    [
        1f, 1f, 0.2f, 0.1f,
        1f, 1f, 0.2f, 0.1f,
        3f, 3f, 2f, 2f,
        3f, 3f, 2f, 2f,
    ];

    // the neighbours an edge is drawn for: a bit for each one that is of the same earth
    private const int North = 1;
    private const int East = 2;
    private const int South = 4;
    private const int West = 8;
    private const int NorthEast = 16;
    private const int SouthEast = 32;
    private const int SouthWest = 64;
    private const int NorthWest = 128;

    /// <summary>
    /// The neighbours of every variant with an edge, in the order they are cut from the sheet (Tools/_ST14/gen_cave_art.py)
    /// </summary>
    private static readonly int[] EdgeOrder =
    [
        South, East | South, East | South | West, South | West,
        North | East | South | West | NorthWest, East | South | West | SouthEast, East | South | West | SouthWest, North | East | South | West | NorthEast,
        East | South | SouthEast, North | East | South | West | SouthEast | SouthWest, East | South | West | SouthEast | SouthWest, South | West | SouthWest,

        North | South, North | East | South, North | East | South | West, North | South | West,
        North | East | South | SouthEast, North | East | South | West | NorthEast | SouthEast | SouthWest, North | East | South | West | SouthEast | SouthWest | NorthWest, North | South | West | SouthWest,
        North | East | South | NorthEast | SouthEast, North | East | South | West | NorthEast | SouthWest, North | East | South | West | SouthWest | NorthWest,

        North, North | East, North | East | West, North | West,
        North | East | South | NorthEast, North | East | South | West | NorthEast | SouthEast | NorthWest, North | East | South | West | NorthEast | SouthWest | NorthWest, North | South | West | NorthWest,
        North | East | South | West | NorthEast | SouthEast, North | East | South | West | SouthEast | NorthWest, North | South | West | SouthWest | NorthWest,

        0, East, East | West, West,
        North | East | South | West | SouthWest, North | East | West | NorthEast, North | East | West | NorthWest, North | East | South | West | SouthEast,
        North | East | NorthEast, North | East | West | NorthEast | NorthWest, North | East | South | West | NorthEast | NorthWest, North | West | NorthWest,
    ];

    private static readonly Dictionary<int, byte> EdgeByNeighbours = EdgeOrder.Select((mask, i) => (mask, i)).ToDictionary(p => p.mask, p => (byte) p.i);

    /// <summary>
    /// What a tile is covered with: moss alone when the earth is null
    /// </summary>
    internal readonly record struct Ground(string Moss, string? Earth);

    private void LayFloors(Hollow pit, ST14CavePlan plan)
    {
        var ground = new Ground?[Hollow.Width * Hollow.Height];
        var themes = Themes(pit);
        for (var i = 0; i < ground.Length; i++)
        {
            if (!pit.Open[i])
                continue;

            // the ground of one room runs over into the next along a ragged line
            var tile = pit.Tile(i);
            var at = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
            var (moss, earth, share) = themes[RoomAt(pit, at + new Vector2(Noise(at.X, at.Y, 7f, 7), Noise(at.X, at.Y, 7f, 8)) * 3.5f)];

            // patches some tiles across, with streaks running out of them
            var patch = Noise(at.X, at.Y, 13f, 3) + Noise(at.X, at.Y, 5f, 4) * 0.55f;
            ground[i] = new Ground(moss, patch < share ? earth : null);
        }

        for (var pass = 0; pass < 2; pass++)
        {
            Even(ground);
        }

        var seam = Seam(pit, ground);
        foreach (var i in seam)
        {
            ground[i] = ground[i]!.Value with { Earth = themes[pit.Rooms[^1]].Earth };
        }

        PartEarths(ground, seam);
        for (var i = 0; i < ground.Length; i++)
        {
            if (Covered(pit, ground, i) is not { } covered)
                continue;

            plan.Floor[pit.Tile(i)] = Floor(pit, ground, i, covered);
        }
    }

    /// <summary>
    /// What each room is covered with, and how much of it with earth: from -1 for none to 1 for all of it
    /// </summary>
    private Dictionary<Chamber, (string Moss, string Earth, float Share)> Themes(Hollow pit)
    {
        // brown ground near the light of day, moss further in. The den lies in red
        var moss = Chance(0.7f) ? "Dark" : "Moss";
        var deep = Chance(0.65f) ? "Grey" : "Blue";
        var ways = Distances(pit);
        var furthest = MathF.Max(1f, ways.Values.Where(float.IsFinite).DefaultIfEmpty(1f).Max());
        var themes = new Dictionary<Chamber, (string, string, float)>();
        foreach (var room in pit.Rooms)
        {
            var share = ways[room] / furthest;
            themes[room] = room.Role == Role.Den
                ? ("Red", deep, -0.45f)
                : share < 0.55f
                    ? (moss, "Brown", 0.5f - share * 0.5f)
                    : (moss, deep, Between(-0.35f, 0.05f));
        }

        return themes;
    }

    private static Chamber RoomAt(Hollow pit, Vector2 at)
    {
        return pit.Rooms.MaxBy(r => Depth(r, at))!;
    }

    /// <summary>
    /// Single tiles of the one ground in the other go: every tile becomes what most of those around it are
    /// </summary>
    private static void Even(Ground?[] ground)
    {
        var before = (Ground?[]) ground.Clone();
        for (var y = 1; y < Hollow.Height - 1; y++)
        {
            for (var x = 1; x < Hollow.Width - 1; x++)
            {
                if (before[Hollow.At(x, y)] is not { } here)
                    continue;

                var same = 0;
                var other = 0;
                Ground? next = null;
                foreach (var (dx, dy) in Around)
                {
                    if (before[Hollow.At(x + dx, y + dy)] is not { } there)
                        continue;

                    if (there.Earth == null == (here.Earth == null))
                    {
                        same++;
                    }
                    else
                    {
                        other++;
                        next = there;
                    }
                }

                if (other > same + 1 && next is { } change)
                    ground[Hollow.At(x, y)] = here with { Earth = change.Earth };
            }
        }
    }

    internal static readonly (int X, int Y)[] Around = [(0, 1), (1, 0), (0, -1), (-1, 0), (1, 1), (1, -1), (-1, -1), (-1, 1)];

    /// <summary>
    /// The tiles along the line where one moss ends and another begins. They get a strip of earth, the same on both sides:
    /// the art has no edge between two kinds of moss
    /// </summary>
    private HashSet<int> Seam(Hollow pit, Ground?[] ground)
    {
        const int wide = 3;
        var seam = new HashSet<int>();
        for (var y = wide; y < Hollow.Height - wide; y++)
        {
            for (var x = wide; x < Hollow.Width - wide; x++)
            {
                if (ground[Hollow.At(x, y)] is not { } here)
                    continue;

                var tile = pit.Tile(x, y);
                var reach = Noise(tile.X, tile.Y, 4f, 9) > 0.1f ? wide : wide - 1;
                if (Near(ground, x, y, reach, there => there.Moss != here.Moss))
                    seam.Add(Hollow.At(x, y));
            }
        }

        return seam;
    }

    /// <summary>
    /// Between two kinds of earth there is always some moss, the art has no edge between them either. The seams stay whole
    /// </summary>
    private static void PartEarths(Ground?[] ground, HashSet<int> seam)
    {
        var before = (Ground?[]) ground.Clone();
        for (var y = 1; y < Hollow.Height - 1; y++)
        {
            for (var x = 1; x < Hollow.Width - 1; x++)
            {
                var at = Hollow.At(x, y);
                if (before[at] is { Earth: { } earth } here && !seam.Contains(at) && Near(before, x, y, 1, there => there.Earth != null && there.Earth != earth))
                    ground[at] = here with { Earth = null };
            }
        }
    }

    private static bool Near(Ground?[] ground, int x, int y, int reach, Func<Ground, bool> match)
    {
        for (var dy = -reach; dy <= reach; dy++)
        {
            for (var dx = -reach; dx <= reach; dx++)
            {
                if (ground[Hollow.At(x + dx, y + dy)] is { } there && match(there))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The ground of an open tile, and of the rock along the upper edge of a block: half of that tile is floor
    /// </summary>
    internal static Ground? Covered(Hollow pit, Ground?[] ground, int index)
    {
        if (ground[index] is { } here)
            return here;

        var x = index % Hollow.Width;
        var y = index / Hollow.Width;
        return pit.IsOpen(x, y + 1) ? ground[Hollow.At(x, y + 1)] : null;
    }

    private ST14PlannedFloor Floor(Hollow pit, Ground?[] ground, int index, Ground here)
    {
        var tile = pit.Tile(index);
        var stony = Noise(tile.X, tile.Y, 6f, 5) > 0.45f;
        var plain = PickWeighted(stony ? StonyWeights : PlainWeights);
        if (here.Earth == null)
            return new ST14PlannedFloor(FloorTile + here.Moss, (byte) plain);

        var name = $"{FloorTile}{here.Earth}On{here.Moss}";
        return new ST14PlannedFloor(name, Edge(pit, ground, index, here) is { } edge ? edge : (byte) (Edges + plain));
    }

    /// <summary>
    /// The variant of a tile of earth with the edge its neighbours call for, null when it lies in the middle of its earth
    /// </summary>
    internal static byte? Edge(Hollow pit, Ground?[] ground, int index, Ground here)
    {
        var x = index % Hollow.Width;
        var y = index / Hollow.Width;
        var mask = 0;
        for (var i = 0; i < Around.Length; i++)
        {
            var (dx, dy) = Around[i];
            var there = (uint) (x + dx) < Hollow.Width && (uint) (y + dy) < Hollow.Height ? Covered(pit, ground, Hollow.At(x + dx, y + dy)) : null;

            // under the rock the ground goes on as it is
            if (there == null || there.Value.Earth == here.Earth)
                mask |= 1 << i;
        }

        // a corner only shows when the ground is the same on both sides of it
        if ((mask & (North | East)) != (North | East))
            mask &= ~NorthEast;
        if ((mask & (South | East)) != (South | East))
            mask &= ~SouthEast;
        if ((mask & (South | West)) != (South | West))
            mask &= ~SouthWest;
        if ((mask & (North | West)) != (North | West))
            mask &= ~NorthWest;

        return EdgeByNeighbours.TryGetValue(mask, out var edge) ? edge : null;
    }

    private int PickWeighted(IReadOnlyList<float> weights)
    {
        var at = _random.NextSingle() * weights.Sum();
        for (var i = 0; i < weights.Count; i++)
        {
            at -= weights[i];
            if (at < 0f)
                return i;
        }

        return weights.Count - 1;
    }
}
