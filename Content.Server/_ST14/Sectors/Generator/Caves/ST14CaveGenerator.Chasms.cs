using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Chasms: the floor of a hall has broken away in the middle, too deep to see the bottom. They are real pits, whoever
/// steps over the edge is gone, but bullets fly across. There is always a way round
/// </summary>
public sealed partial class ST14CaveGenerator
{
    internal const string ChasmPiece = "ST14CaveChasm";
    private const string ChasmCorner = "_ST14CaveChasmCorner";

    /// <summary>
    /// How often a cave is meant to have one. It takes a large hall, so a few of them do not get theirs
    /// </summary>
    private const float ChasmChance = 0.65f;

    /// <summary>
    /// Rows of the far face, the last one fades into the dark
    /// </summary>
    private const int ChasmFace = 4;

    /// <summary>
    /// Tiles of floor left around it. How many of them, from the edge on, stay free of anything solid, and how far off it
    /// somebody of the hive wakes up at least
    /// </summary>
    private const int Bank = 3;
    private const int FreeBank = 2;
    private const int SafeBank = 3;

    /// <summary>
    /// With fewer tiles, columns or rows it is just a hole
    /// </summary>
    private const int LeastTiles = 14;
    private const int LeastColumns = 4;
    private const int LeastRows = 3;

    private static readonly Mouth[] NoMouths = new Mouth[Hollow.Width * Hollow.Height];

    /// <summary>
    /// The floor around a chasm: its far edge is where the face hangs down from
    /// </summary>
    private sealed class Brink(Hollow pit) : Block(ChasmFace)
    {
        public override bool Holds(int x, int y)
        {
            return !pit.IsVoid(x, y);
        }

        public override bool Tops(int x, int y)
        {
            return Holds(x, y);
        }

        public override int Row(int x, int y)
        {
            if (Holds(x, y))
                return 0;

            for (var row = 1; row <= Height; row++)
            {
                if (Holds(x, y + row))
                    return row;
            }

            return 0;
        }

        /// <summary>
        /// Rows of the face that hang from a tile at the far edge before the near edge covers them
        /// </summary>
        public int Hangs(int x, int y)
        {
            var rows = 0;
            while (rows < Height && !Holds(x, y - rows - 1))
            {
                rows++;
            }

            return rows;
        }
    }

    /// <summary>
    /// Breaks the floor of the hall chosen for it away. When there is no room for a chasm the cave does without
    /// </summary>
    private void Sink(Hollow pit, bool[] walk)
    {
        if (pit.Broken is not { } hall)
            return;

        for (var tries = 0; tries < 16; tries++)
        {
            if (DrawChasm(pit, hall) is not { } missing)
                continue;

            pit.Void = missing;
            if (Flood(pit, walk))
                return;

            pit.Void = new bool[missing.Length];
        }

        pit.Broken = null;
        Flood(pit, walk);
    }

    private bool[]? DrawChasm(Hollow pit, Chamber hall)
    {
        var middle = hall.Middle + hall.Radius * new Vector2(Between(-0.35f, 0.35f), Between(-0.25f, 0.25f));
        var radius = new Vector2(Between(4.5f, 8.5f), Between(2.8f, 5f));
        var missing = new bool[Hollow.Width * Hollow.Height];
        for (var y = pit.Bottom; y <= pit.Top; y++)
        {
            for (var x = pit.Left; x <= pit.Right; x++)
            {
                var tile = pit.Tile(x, y);
                var at = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
                var depth = 1f - ((at - middle) / radius).Length() + Noise(at.X, at.Y, 5f, 6) * 0.35f;
                missing[Hollow.At(x, y)] = depth > 0f && HasBank(pit, x, y);
            }
        }

        missing = Largest(Smooth(pit, missing, NoMouths));
        var (left, right, bottom, top, tiles) = (Hollow.Width, 0, Hollow.Height, 0, 0);
        for (var i = 0; i < missing.Length; i++)
        {
            if (!missing[i])
                continue;

            var (x, y) = (i % Hollow.Width, i / Hollow.Width);
            if (!HasBank(pit, x, y))
                return null;

            tiles++;
            (left, right, bottom, top) = (Math.Min(left, x), Math.Max(right, x), Math.Min(bottom, y), Math.Max(top, y));
        }

        return tiles >= LeastTiles && right - left + 1 >= LeastColumns && top - bottom + 1 >= LeastRows ? missing : null;
    }

    private static bool HasBank(Hollow pit, int x, int y)
    {
        for (var dy = -Bank; dy <= Bank; dy++)
        {
            for (var dx = -Bank; dx <= Bank; dx++)
            {
                if (!pit.IsFloor(x + dx, y + dy))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The largest piece of what is marked, without the others
    /// </summary>
    private static bool[] Largest(bool[] marked)
    {
        var best = new List<int>();
        var left = (bool[]) marked.Clone();
        for (var i = 0; i < left.Length; i++)
        {
            if (!left[i])
                continue;

            var piece = new List<int> { i };
            left[i] = false;
            for (var next = 0; next < piece.Count; next++)
            {
                foreach (var step in new[] { 1, -1, Hollow.Width, -Hollow.Width })
                {
                    var at = piece[next] + step;
                    if ((uint) at >= left.Length || !left[at])
                        continue;

                    left[at] = false;
                    piece.Add(at);
                }
            }

            if (piece.Count > best.Count)
                best = piece;
        }

        var largest = new bool[marked.Length];
        foreach (var at in best)
        {
            largest[at] = true;
        }

        return largest;
    }

    /// <summary>
    /// Whether the chasm begins within some tiles of a tile
    /// </summary>
    private static bool IsOnBank(Hollow pit, int x, int y, int reach)
    {
        if (pit.Broken == null)
            return false;

        for (var dy = -reach; dy <= reach; dy++)
        {
            for (var dx = -reach; dx <= reach; dx++)
            {
                if (pit.IsVoid(x + dx, y + dy))
                    return true;
            }
        }

        return false;
    }

    private void LayChasm(Hollow pit, ST14CavePlan plan)
    {
        if (pit.Broken == null)
            return;

        var brink = new Brink(pit);
        var last = -1;
        for (var y = pit.Bottom; y <= pit.Top; y++)
        {
            for (var x = pit.Left; x <= pit.Right; x++)
            {
                if (pit.IsVoid(x, y))
                {
                    Lay("Dark", x, y);
                    if (brink.Row(x, y) > 0)
                        continue;

                    // beside a slope of the face the edge of its stones shows
                    if (brink.Strip(x + 1, y, Side.SouthWest) is > 0 and var left)
                        Lay($"SideWest{left}", x, y);
                    if (brink.Strip(x - 1, y, Side.SouthEast) is > 0 and var right)
                        Lay($"SideEast{right}", x, y);
                    continue;
                }

                if (!pit.IsFloor(x, y))
                    continue;

                ShowCorners(brink, ChasmCorner, pit, plan.Decals, x, y);
                var side = brink.SideOf(x, y);
                switch (side)
                {
                    case Side.None:
                        break;
                    case Side.North or Side.NorthWest or Side.NorthEast:
                        Lay(side + (brink.Row(x, y + 1) is > 0 and < ChasmFace ? "Face" : ""), x, y);
                        break;
                    case Side.SouthWest:
                        Lay($"{side}{brink.Hangs(x, y)}", x, y);
                        break;
                    case Side.SouthEast:
                        Lay($"{side}{brink.Hangs(x, y)}{(Chance(0.5f) ? "A" : "B")}", x, y);
                        break;
                    case Side.South:
                        var rows = brink.Hangs(x, y);
                        int next;
                        do
                        {
                            next = _random.Next(rows == ChasmFace ? 6 : 3);
                        }
                        while (next == last);

                        last = next;
                        Lay($"{side}{rows}{(char) ('A' + next)}", x, y);
                        break;
                    default:
                        Lay(side.ToString(), x, y);
                        break;
                }
            }
        }

        return;

        void Lay(string piece, int x, int y)
        {
            plan.Entities.Add(new ST14PlannedEntity(ChasmPiece + piece, pit.Tile(x, y)));
        }
    }
}
