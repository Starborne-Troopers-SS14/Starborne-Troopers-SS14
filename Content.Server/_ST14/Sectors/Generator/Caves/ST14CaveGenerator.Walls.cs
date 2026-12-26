using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Which piece of wall stands on which tile. It follows from the eight neighbours of a tile of rock alone, the way the
/// artist lays the same pieces: the corners are cut off, faces hang from the lower edge, and where two walls meet in a
/// corner a stone or two of their rims shows
/// </summary>
public sealed partial class ST14CaveGenerator
{
    internal const string WallPiece = "ST14CaveWall";
    internal const string RockCorner = "_ST14CaveRockCorner";
    private const string FaceSide = "_ST14CaveSide";
    internal const string Cut = "Cut";

    /// <summary>
    /// Decals of the walls lie over everything on the floor
    /// </summary>
    internal const int WallLayer = 20;

    /// <summary>
    /// The strips a straight face is made of, small stones and big ones
    /// </summary>
    internal static readonly string[] Fronts = ["A", "B", "C", "D", "E", "F", "BigA", "BigB", "BigC"];

    internal enum Side
    {
        None,
        North,
        NorthWest,
        NorthEast,
        West,
        East,
        South,
        SouthWest,
        SouthEast,
    }

    /// <summary>
    /// Something raised above the floor: which tiles are its top, and how high its face is
    /// </summary>
    internal abstract class Block(int height)
    {
        public readonly int Height = height;

        /// <summary>
        /// Whether a tile is part of it, or of something it leans against
        /// </summary>
        public abstract bool Holds(int x, int y);

        /// <summary>
        /// The row of its face on a tile, counted down from the rim, 0 when there is none
        /// </summary>
        public abstract int Row(int x, int y);

        /// <summary>
        /// Whether it goes on, or leans against something, a step to the side of a tile of its top
        /// </summary>
        public virtual bool Leans(int x, int y, int step)
        {
            return Holds(x + step, y);
        }

        /// <summary>
        /// The side of the block a tile of its top is at
        /// </summary>
        public Side SideOf(int x, int y)
        {
            var left = !Leans(x, y, -1);
            var right = !Leans(x, y, 1);
            if (!Holds(x, y + 1))
                return left ? Side.NorthWest : right ? Side.NorthEast : Side.North;

            if (!Holds(x, y - 1))
                return left ? Side.SouthWest : right ? Side.SouthEast : Side.South;

            return left ? Side.West : right ? Side.East : Side.None;
        }

        /// <summary>
        /// Which strip of the side of its face shows on the floor beside column <paramref name="x"/>, 0 for none. A slope
        /// ends a tile higher on its upper side, so there the strip begins beside the rim already and does without the foot
        /// </summary>
        public int Strip(int x, int y, Side slope)
        {
            var row = Row(x, y);
            if (row == 0 && !(Tops(x, y) && SideOf(x, y) == slope))
                return 0;

            if (SideOf(x, y + row) == slope)
                row++;

            // the last one stands on the ground, however high the face is
            return row > Height ? 0 : row == Height ? 4 : row;
        }

        public abstract bool Tops(int x, int y);
    }

    /// <summary>
    /// The solid rock the cave is cut out of
    /// </summary>
    internal sealed class Rock(Hollow pit) : Block(pit.Wall)
    {
        public override bool Holds(int x, int y)
        {
            return pit.IsRock(x, y);
        }

        public override bool Tops(int x, int y)
        {
            return pit.IsRock(x, y);
        }

        public override int Row(int x, int y)
        {
            return pit.IsOpen(x, y) ? pit.Face[Hollow.At(x, y)] : 0;
        }
    }

    private void RaiseWalls(Hollow pit, ST14CavePlan plan)
    {
        var rock = new Rock(pit);
        var last = -1;
        var before = -1;
        for (var y = 0; y < Hollow.Height; y++)
        {
            for (var x = 0; x < Hollow.Width; x++)
            {
                if (pit.IsOpen(x, y))
                {
                    if (pit.IsFloor(x, y))
                        ShowSides(rock, pit, plan.Decals, x, y);

                    continue;
                }

                ShowCorners(rock, RockCorner, pit, plan.Decals, x, y);
                var (side, height) = PieceAt(rock, pit, x, y);
                if (side == Side.None)
                    continue;

                var piece = side switch
                {
                    Side.North => side + (Chance(0.5f) ? "A" : "B"),
                    Side.SouthWest => $"{side}{height}",
                    Side.SouthEast => $"{side}{height}{(Chance(0.5f) ? "A" : "B")}",
                    Side.South when height.StartsWith(Cut, StringComparison.Ordinal) => $"{side}{height}{Fronts[_random.Next(3)]}",
                    Side.South => $"{side}{height}{Fronts[NextFront(ref last, ref before)]}",
                    _ => side.ToString(),
                };

                plan.Entities.Add(new ST14PlannedEntity(WallPiece + piece, pit.Tile(x, y)));
            }
        }
    }

    /// <summary>
    /// The piece a tile of rock needs, without which of its drawings: the side it is at, and how high the face under it
    /// shows, empty for a side without a face
    /// </summary>
    internal static (Side Side, string Height) PieceAt(Rock rock, Hollow pit, int x, int y)
    {
        var side = rock.SideOf(x, y);
        if (side is not (Side.South or Side.SouthWest or Side.SouthEast))
            return (side, "");

        // the rock in front may stand higher than the foot of the wall: the face shows on the open tiles and, past the
        // ragged edge of that rock, on one more
        var rows = 1;
        while (rows < pit.Wall && pit.IsOpen(x, y - rows))
        {
            rows++;
        }

        return (side, rows < pit.Wall ? $"{Cut}{rows}" : pit.Wall.ToString());
    }

    /// <summary>
    /// The next strip of a straight face, not one of the last two
    /// </summary>
    private int NextFront(ref int last, ref int before)
    {
        int next;
        do
        {
            next = _random.Next(Fronts.Length);
        }
        while (next == last || next == before);

        before = last;
        last = next;
        return next;
    }

    /// <summary>
    /// Where a tile of a block touches open ground with a corner only, stones of the rim show in that corner
    /// </summary>
    internal static void ShowCorners(Block block, string decal, Hollow pit, List<ST14PlannedDecal> decals, int x, int y)
    {
        var up = block.Holds(x, y + 1);
        var down = block.Holds(x, y - 1);
        var left = block.Holds(x - 1, y);
        var right = block.Holds(x + 1, y);
        if (up && left && !block.Holds(x - 1, y + 1))
            LayPart(pit, decals, decal + "Nw", x, y);
        if (up && right && !block.Holds(x + 1, y + 1))
            LayPart(pit, decals, decal + "Ne", x, y);
        if (down && left && !block.Holds(x - 1, y - 1))
            LayPart(pit, decals, decal + "Sw", x, y);
        if (down && right && !block.Holds(x + 1, y - 1))
            LayPart(pit, decals, decal + "Se", x, y);
    }

    /// <summary>
    /// Floor beside a face shows the side of it: the edge of the stones, a few pixels wide
    /// </summary>
    internal static void ShowSides(Block block, Hollow pit, List<ST14PlannedDecal> decals, int x, int y)
    {
        if (block.Strip(x + 1, y, Side.SouthWest) is > 0 and var left)
            LayPart(pit, decals, $"{FaceSide}West{left}", x, y);
        if (block.Strip(x - 1, y, Side.SouthEast) is > 0 and var right)
            LayPart(pit, decals, $"{FaceSide}East{right}", x, y);
    }

    private static void LayPart(Hollow pit, List<ST14PlannedDecal> decals, string decal, int x, int y)
    {
        decals.Add(new ST14PlannedDecal(decal, (Vector2) pit.Tile(x, y), WallLayer));
    }
}
