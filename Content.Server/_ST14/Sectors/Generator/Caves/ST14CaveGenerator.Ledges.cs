using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Ledges: steps of rock leaning against the walls, a tile or two high, overgrown on top. Nobody gets up there, they are
/// something to fight from behind
/// </summary>
public sealed partial class ST14CaveGenerator
{
    internal const string LedgePiece = "ST14CaveLedge";
    private const string LedgeCorner = "_ST14CaveLedgeCorner";

    private sealed class Ledge(Hollow pit, HashSet<int> top, int height) : Block(height)
    {
        public readonly HashSet<int> Top = top;
        private readonly Rock _rock = new(pit);

        public override bool Holds(int x, int y)
        {
            return Top.Contains(Hollow.At(x, y)) || !pit.IsFloor(x, y);
        }

        public override bool Tops(int x, int y)
        {
            return Top.Contains(Hollow.At(x, y));
        }

        /// <summary>
        /// The foot of a slope leaves the corner of its tile free that the wall climbs away from: there the ledge ends in
        /// a corner of its own, and the two meet in a point
        /// </summary>
        public override bool Leans(int x, int y, int step)
        {
            var beside = x + step;
            if (Tops(beside, y) || Tops(beside, y - 1) || !pit.IsFoot(beside, y))
                return Holds(beside, y);

            return _rock.SideOf(beside, y + pit.Wall) != (step > 0 ? Side.SouthWest : Side.SouthEast);
        }

        /// <summary>
        /// One tile wide or one tile deep: the art has no piece with an edge on both sides
        /// </summary>
        public bool IsThin(int x, int y)
        {
            return !Leans(x, y, -1) && !Leans(x, y, 1) || !Holds(x, y - 1) && !Holds(x, y + 1);
        }

        public override int Row(int x, int y)
        {
            if (!pit.IsFloor(x, y) || Tops(x, y))
                return 0;

            for (var row = 1; row <= Height; row++)
            {
                if (Tops(x, y + row))
                    return row;
            }

            return 0;
        }
    }

    private void RaiseLedges(Hollow pit, ST14CavePlan plan)
    {
        foreach (var room in pit.Rooms)
        {
            var chance = room.Role switch
            {
                Role.Gate => 0f,
                Role.Nook => 0.45f,
                Role.Den => 0.8f,
                _ => 0.9f,
            };

            for (var left = room.Role == Role.Hall ? 2 : 1; left > 0; left--)
            {
                if (!Chance(chance))
                    continue;

                for (var tries = 0; tries < 40; tries++)
                {
                    if (DrawLedge(pit, room) is not { } ledge)
                        continue;

                    Raise(pit, plan, ledge, TopOf(pit, plan, ledge));
                    break;
                }
            }
        }
    }

    /// <summary>
    /// What grows on top of a ledge: not what the floor around it is covered with, or it would not stand out
    /// </summary>
    private string TopOf(Hollow pit, ST14CavePlan plan, Ledge ledge)
    {
        var floor = plan.Floor[pit.Tile(ledge.Top.First())].Tile;
        string[] tops = ["Red", "Red", "Red", "Moss", "Dark"];
        var top = Pick(tops);
        while (floor.EndsWith(top, StringComparison.Ordinal))
        {
            top = Pick(tops);
        }

        return top;
    }

    /// <summary>
    /// A ledge at the foot of a wall of a room, null when there is no room for one at the place it fell on
    /// </summary>
    private Ledge? DrawLedge(Hollow pit, Chamber room)
    {
        var x = (int) (room.Middle.X + Between(-1f, 1f) * room.Radius.X) - pit.Origin.X;
        var y = (int) room.Middle.Y - pit.Origin.Y;
        if (!pit.IsFloor(x, y))
            return null;

        // up to the wall
        while (pit.IsFloor(x, y + 1))
        {
            y++;
        }

        var height = Chance(0.35f) ? 2 : 1;
        var half = Between(2.2f, 5f);
        var deep = Between(2.6f, 4.4f);
        var lean = Between(-0.5f, 0.5f);
        var top = new HashSet<int>();
        for (var dy = 0; dy > -7; dy--)
        {
            for (var dx = -8; dx <= 8; dx++)
            {
                var across = (dx - lean * dy) / half;
                var down = -dy / deep;
                if (across * across + down * down <= 1f && Free(x + dx, y + dy))
                    top.Add(Hollow.At(x + dx, y + dy));
            }
        }

        var ledge = new Ledge(pit, top, height);
        CloseGaps();
        TrimLedge(ledge);
        FillPockets(pit, ledge);
        if (top.Count < 9 || !StandsFree(pit, ledge))
            return null;

        return ledge;

        bool Free(int i, int j)
        {
            return pit.IsFloor(i, j) && !pit.Lane[Hollow.At(i, j)] && !pit.Blocked[Hollow.At(i, j)];
        }

        // behind a ledge no crack is left nobody could walk through
        void CloseGaps()
        {
            foreach (var at in top.ToList())
            {
                var (i, j) = (at % Hollow.Width, at / Hollow.Width);
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1) })
                {
                    var gap = 1;
                    while (gap <= 2 && Free(i + dx * gap, j + dy * gap) && !top.Contains(Hollow.At(i + dx * gap, j + dy * gap)))
                    {
                        gap++;
                    }

                    if (gap is 1 or > 3 || pit.IsFloor(i + dx * gap, j + dy * gap))
                        continue;

                    for (var n = 1; n < gap; n++)
                    {
                        top.Add(Hollow.At(i + dx * n, j + dy * n));
                    }
                }
            }
        }
    }

    private static void TrimLedge(Ledge ledge)
    {
        while (true)
        {
            var thin = ledge.Top.Where(at => ledge.IsThin(at % Hollow.Width, at / Hollow.Width)).ToList();
            if (thin.Count == 0)
                return;

            ledge.Top.ExceptWith(thin);
        }
    }

    /// <summary>
    /// Floor shut in between the ledge and the wall belongs to the ledge: nobody gets there
    /// </summary>
    private static void FillPockets(Hollow pit, Ledge ledge)
    {
        bool filled;
        do
        {
            filled = false;
            foreach (var at in ledge.Top.ToList())
            {
                foreach (var (dx, dy) in Around)
                {
                    var (x, y) = (at % Hollow.Width + dx, at / Hollow.Width + dy);
                    if (!ledge.Holds(x, y) && ledge.Holds(x - 1, y) && ledge.Holds(x + 1, y) && ledge.Holds(x, y - 1) && ledge.Holds(x, y + 1))
                        filled |= ledge.Top.Add(Hollow.At(x, y));
                }
            }
        }
        while (filled);
    }

    /// <summary>
    /// The face of the ledge has room under it, and somebody can still walk past
    /// </summary>
    private static bool StandsFree(Hollow pit, Ledge ledge)
    {
        foreach (var at in ledge.Top)
        {
            var (x, y) = (at % Hollow.Width, at / Hollow.Width);
            for (var dy = -ledge.Height - 1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (ledge.Holds(x + dx, y + dy))
                        continue;

                    if (!pit.IsFloor(x + dx, y + dy) || pit.Lane[Hollow.At(x + dx, y + dy)] && dy >= -ledge.Height && dx == 0 || pit.Blocked[Hollow.At(x + dx, y + dy)])
                        return false;
                }
            }

            // open floor below it, not a gap to the next wall
            if (!ledge.Holds(x, y - 1) && (!pit.IsFloor(x, y - ledge.Height - 1) || !pit.IsFloor(x, y - ledge.Height - 2)))
                return false;
        }

        return true;
    }

    private void Raise(Hollow pit, ST14CavePlan plan, Ledge ledge, string top)
    {
        foreach (var at in ledge.Top.Order())
        {
            var (x, y) = (at % Hollow.Width, at / Hollow.Width);
            var side = ledge.SideOf(x, y);
            pit.Blocked[at] = true;

            // along the upper edge the floor around the ledge shows behind the stones
            if (side is not (Side.North or Side.NorthWest or Side.NorthEast))
                plan.Floor[pit.Tile(x, y)] = Overgrown();

            // it grows right up to the wall, under the ragged foot of it, and on to the edge of the rock below
            if (pit.IsFoot(x, y + 1))
                plan.Floor[pit.Tile(x, y + 1)] = Overgrown();
            if (pit.IsRock(x, y - 1))
                plan.Floor[pit.Tile(x, y - 1)] = Overgrown();

            ShowCorners(ledge, LedgeCorner, pit, plan.Decals, x, y);
            if (side == Side.None)
            {
                pit.Shelf[at] = true;
                continue;
            }

            var piece = side switch
            {
                Side.South => $"{side}{ledge.Height}{(Chance(0.5f) ? "A" : "B")}",
                Side.SouthWest or Side.SouthEast => $"{side}{ledge.Height}",
                _ => side.ToString(),
            };

            plan.Entities.Add(new ST14PlannedEntity(LedgePiece + top + piece, pit.Tile(x, y)));
            if (side is not (Side.South or Side.SouthWest or Side.SouthEast))
                continue;

            for (var row = 1; row <= ledge.Height; row++)
            {
                pit.Blocked[Hollow.At(x, y - row)] = true;
            }
        }

        for (var y = 1; y < Hollow.Height; y++)
        {
            for (var x = 1; x < Hollow.Width - 1; x++)
            {
                if ((pit.IsFloor(x, y) || pit.IsFoot(x, y)) && !ledge.Tops(x, y) && ledge.Row(x, y) == 0)
                    ShowSides(ledge, pit, plan.Decals, x, y);
            }
        }

        return;

        ST14PlannedFloor Overgrown()
        {
            return new ST14PlannedFloor(FloorTile + top, (byte) PickWeighted(PlainWeights));
        }
    }
}
