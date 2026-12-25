using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Cliffs out of the pieces of wall.rsi. The art knows one kind of cliff: high ground in the north, a face four tiles
/// high falling to the south. So a bluff is drawn as a line from west to east, its rim going down (angle_l), level
/// (face_front) or up (angle_r) two tiles at a time, with a side at either end. Seen from the north only the rim shows,
/// that is the ridge (top_*).
///
/// Levels: a stretch of face with its foot on row L has its rim on rows L+4 and up. Two pieces join when the rim of the
/// one ends on the level the other begins on. How the pieces fit together is taken from a map laid by hand and checked
/// against the pixels of the sprites
/// </summary>
public sealed partial class ST14SectorGenerator
{
    private const string Wall = "ST14WallRock";

    /// <summary>
    /// From the foot of a face to the row its rim lies on
    /// </summary>
    private const int FaceHeight = 4;

    /// <summary>
    /// The strip of rock at the side of a bluff is made of pieces of three tiles
    /// </summary>
    private const int SidePiece = 3;

    /// <summary>
    /// A cliff being drawn
    /// </summary>
    private sealed class Cliff
    {
        public readonly List<ST14PlannedEntity> Pieces = new();

        /// <summary>
        /// The highest row of the face and the lowest row of the ridge in every column: between them lies the top
        /// </summary>
        public readonly Dictionary<int, int> Rim = new();
        public readonly Dictionary<int, int> Ridge = new();

        /// <summary>
        /// Where a ridge breaks off: a rock goes there
        /// </summary>
        public readonly List<Vector2i> Ends = new();

        /// <summary>
        /// The column of the east side
        /// </summary>
        public int Right;

        /// <summary>
        /// The middle of the top of a hill closed all round
        /// </summary>
        public Vector2i? Top;

        public void Add(string piece, int x, int y)
        {
            Pieces.Add(new ST14PlannedEntity(Wall + piece, new Vector2i(x, y)));
        }

        public void AddFace(string piece, int x, int y, int width, int top)
        {
            Add(piece, x, y);
            for (var i = x; i < x + width; i++)
            {
                Rim[i] = Math.Max(Rim.GetValueOrDefault(i, int.MinValue), top);
            }
        }

        public void AddRidge(string piece, int x, int y, int width)
        {
            Add(piece, x, y);
            for (var i = x; i < x + width; i++)
            {
                Ridge[i] = Math.Min(Ridge.GetValueOrDefault(i, int.MaxValue), y);
            }
        }
    }

    /// <summary>
    /// Tiles too near to a cliff that stands already
    /// </summary>
    private readonly bool[] _nearCliff = new bool[Size * Size];

    private readonly List<Vector2i> _ridgeEnds = new();
    private readonly List<Vector2> _hillTops = new();

    private void PlaceCliffs()
    {
        // long escarpments first, they give the ground its shape; the small ones find a place between them
        var order = Enumerable.Range(0, _style.Belts).ToList();
        Shuffle(order);
        foreach (var belt in order)
        {
            PlaceBelt((belt + 0.5f + Between(-0.22f, 0.22f)) / _style.Belts, belt);
        }

        for (var i = 0; i < _style.Bluffs; i++)
        {
            var width = _random.Next(_style.BluffMinWidth, Math.Max(_style.BluffMinWidth, _style.BluffMaxWidth / 2) + 1);
            var tilt = Between(-0.3f, 0.3f);
            if (TryPlace(300, () => DrawBluff(width, x => x * tilt)))
                _plan.Bluffs++;
        }

        for (var i = 0; i < _style.Hills; i++)
        {
            if (TryPlace(300, DrawHill))
                _plan.Hills++;
        }

        for (var i = 0; i < _style.Ridges; i++)
        {
            if (TryPlace(300, DrawRidge))
                _plan.Ridges++;
        }
    }

    /// <summary>
    /// An escarpment across the whole sector: bluff after bluff along a slowly winding line, each as wide as the room
    /// between two roads lets it be. The gaps between them are the passes
    /// </summary>
    private void PlaceBelt(float height, int belt)
    {
        const float sway = 26f;
        var middle = Size / 2f + (height - 0.5f) * 2f * (ST14SectorGeometry.Radius - 26f);

        float Line(float x)
        {
            return middle + (Field(x, belt * 40f, 95f, 3) - 0.5f) * 2f * sway;
        }

        var column = 12;
        while (column < Size - 20)
        {
            if (Field(column, middle, 60f, 0) < _style.Flats || PlaceAlong(column, Line) is not { } right)
            {
                column += 3;
                continue;
            }

            _plan.Bluffs++;
            column = right + 2;
        }
    }

    /// <summary>
    /// The widest bluff that fits with its west side at a column of the line, returns the column of its east side
    /// </summary>
    private int? PlaceAlong(int column, Func<float, float> line)
    {
        ReadOnlySpan<int> offsets = [0, 3, -3, 6, -6, 10, -10];
        for (var width = _style.BluffMaxWidth; width >= _style.BluffMinWidth; width -= Math.Max(3, width / 9))
        {
            foreach (var offset in offsets)
            {
                var row = (int) line(column) + offset;
                if (!IsFree(column, row) || !IsFree(column + width / 2, (int) line(column + width / 2f) + offset) ||
                    !IsFree(column + width, (int) line(column + width) + offset))
                {
                    continue;
                }

                for (var i = 0; i < 2; i++)
                {
                    var cliff = DrawBluff(width, x => line(column + x) - line(column));
                    var at = new Vector2i(column, row);
                    if (cliff == null || !HasRoom(cliff, at))
                        continue;

                    Build(cliff, at);
                    if (Chance(_style.Terraces))
                        PlaceTerrace(cliff, at);

                    return column + cliff.Right;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// A second step on top of a wide bluff: a smaller one a little way behind its rim, winding the way the rim does
    /// </summary>
    private void PlaceTerrace(Cliff below, Vector2i at)
    {
        for (var tries = 0; tries < 14; tries++)
        {
            var width = (int) (below.Right * Between(0.35f, 0.75f));
            if (width < _style.BluffMinWidth)
                return;

            var from = _random.Next(2, Math.Max(3, below.Right - width - 2));
            var highest = int.MinValue;
            for (var x = from - 2; x < from + width + 4; x++)
            {
                highest = Math.Max(highest, below.Rim.GetValueOrDefault(x, int.MinValue));
            }

            if (highest == int.MinValue)
                continue;

            var start = below.Rim.GetValueOrDefault(from, highest);
            var cliff = DrawBluff(width, x => (below.Rim.GetValueOrDefault(from + (int) x, start) - start) * 0.5f);
            var place = at + new Vector2i(from, highest + _style.Pass + _random.Next(2, 6));
            if (cliff == null || !HasRoom(cliff, place))
                continue;

            Build(cliff, place);
            _plan.Bluffs++;
            return;
        }
    }

    private bool IsFree(int x, int y)
    {
        return (uint) x < Size && (uint) y < Size && !_noCliff[y * Size + x] && !_nearCliff[y * Size + x];
    }

    /// <summary>
    /// Draws a cliff at the origin and looks for a place it fits into
    /// </summary>
    private bool TryPlace(int tries, Func<Cliff?> draw)
    {
        Cliff? cliff = null;
        for (var i = 0; i < tries; i++)
        {
            if (i % 12 == 0)
                cliff = draw();

            if (cliff == null)
                continue;

            var at = new Vector2i(_random.Next(8, Size - 8), _random.Next(8, Size - 8));

            // between the stretches of rock lie open flats
            if (Field(at.X, at.Y, 60f, 0) < _style.Flats || !HasRoom(cliff, at))
                continue;

            Build(cliff, at);
            return true;
        }

        return false;
    }

    private bool HasRoom(Cliff cliff, Vector2i at)
    {
        foreach (var (id, tile) in cliff.Pieces)
        {
            foreach (var offset in TilesOf(id))
            {
                var x = tile.X + at.X + offset.X;
                var y = tile.Y + at.Y + offset.Y;
                if ((uint) x >= Size || (uint) y >= Size || _noCliff[y * Size + x] || _nearCliff[y * Size + x])
                    return false;
            }
        }

        return true;
    }

    private void Build(Cliff cliff, Vector2i at)
    {
        var reach = _style.Pass;
        foreach (var (id, tile) in cliff.Pieces)
        {
            var place = tile + at;
            _plan.Entities.Add(new ST14PlannedEntity(id, place));

            var shape = ST14SectorShapes.Get(id);
            _canvas.Paint(shape.Drawn, place.X * PerTile, place.Y * PerTile, ST14Ground.Thing);
            _canvas.Paint(shape.Solid, place.X * PerTile, place.Y * PerTile, ST14Ground.Solid);

            foreach (var offset in TilesOf(id))
            {
                for (var dy = -reach; dy <= reach; dy++)
                {
                    for (var dx = -reach; dx <= reach; dx++)
                    {
                        var x = place.X + offset.X + dx;
                        var y = place.Y + offset.Y + dy;
                        if (dx * dx + dy * dy <= reach * reach && (uint) x < Size && (uint) y < Size)
                            _nearCliff[y * Size + x] = true;
                    }
                }
            }
        }

        foreach (var end in cliff.Ends)
        {
            _ridgeEnds.Add(end + at);
        }

        if (cliff.Top is { } top)
            _hillTops.Add(Middle(top + at));
    }

    private static readonly Dictionary<string, Vector2i[]> PieceTiles = new();

    /// <summary>
    /// The tiles a piece covers, from the one it stands on
    /// </summary>
    private static Vector2i[] TilesOf(string id)
    {
        lock (PieceTiles)
        {
            if (PieceTiles.TryGetValue(id, out var tiles))
                return tiles;

            var set = new HashSet<Vector2i>();
            foreach (var (x, y) in ST14SectorShapes.Get(id).Drawn.Cells)
            {
                set.Add(new Vector2i(x / PerTile, y / PerTile));
            }

            return PieceTiles[id] = set.ToArray();
        }
    }

    #region Shapes

    /// <summary>
    /// High ground open to the north: a long winding face, a side at either end, short ridges on top of the sides and
    /// one or two on their own further back
    /// </summary>
    private Cliff? DrawBluff(int width, Func<float, float> line)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var cliff = new Cliff();
            var west = SideHeight();
            var (right, level) = DrawFace(cliff, west, width, line, _style.Clefts, _style.Steps);
            var east = SideHeight();
            AddEastSide(cliff, right, level, east);
            cliff.Right = right;

            // the ridges leave a way in between them
            var westReach = RidgeReach(right);
            var eastReach = RidgeReach(right);
            if (westReach + eastReach > right - 9)
                westReach = eastReach = 0;

            var from = AddRidgeFromWest(cliff, 0, SideTop(0, west), westReach);
            var to = AddRidgeFromEast(cliff, right, SideTop(level, east), eastReach);
            if (to - from > 22 && Chance(0.7f))
                AddRidgeBehind(cliff, from + 6, to - 6);

            if (to - from >= 6 && TopIsClear(cliff, 4))
                return cliff;
        }

        return null;
    }

    private int SideHeight()
    {
        return PickWeighted([0.62f, 0.24f, 0.09f, 0.05f]);
    }

    /// <summary>
    /// How far a ridge runs along the top from a side: mostly just a stub
    /// </summary>
    private int RidgeReach(int width)
    {
        return Chance(0.5f) ? 0 : _random.Next(4, Math.Max(5, Math.Min(22, width / 2)));
    }

    /// <summary>
    /// A ridge on its own behind the rim, closing off part of the top from the north
    /// </summary>
    private void AddRidgeBehind(Cliff cliff, int from, int to)
    {
        var length = _random.Next(3, Math.Max(4, Math.Min(18, to - from - 6)));
        var start = _random.Next(from, Math.Max(from + 1, to - length - 6));
        var highest = int.MinValue;
        for (var x = start - 2; x < start + length + 10; x++)
        {
            highest = Math.Max(highest, cliff.Rim.GetValueOrDefault(x, int.MinValue));
        }

        if (highest == int.MinValue)
            return;

        var (right, level) = RidgeUp(cliff, start, highest + _random.Next(7, 11));
        (right, level) = RidgeAlong(cliff, right, level, length);
        RidgeDown(cliff, right, level);
    }

    /// <summary>
    /// A small steep hill, its ridge closed all round
    /// </summary>
    private Cliff? DrawHill()
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var cliff = new Cliff();
            var west = PickWeighted([0.8f, 0.2f]);
            var east = PickWeighted([0.8f, 0.2f]);
            var (right, level) = DrawFace(cliff, west, _random.Next(7, 15), _ => 0f, 0.12f, 0f);
            AddEastSide(cliff, right, level, east);
            if (!CloseTop(cliff, 0, SideTop(0, west), right, SideTop(level, east)) || !TopIsClear(cliff, 1))
                continue;

            var middle = right / 2;
            cliff.Top = new Vector2i(middle, (cliff.Rim.GetValueOrDefault(middle) + cliff.Ridge.GetValueOrDefault(middle)) / 2);
            return cliff;
        }

        return null;
    }

    /// <summary>
    /// A ridge on its own. Ridges are what there is most of, so no two have the same outline: a long back, a roof, steps
    /// up or down, a few teeth, a single slope that breaks off
    /// </summary>
    private Cliff DrawRidge()
    {
        var cliff = new Cliff();
        var (x, level) = RidgeUp(cliff, 0, 0);
        switch (PickWeighted([0.3f, 0.2f, 0.22f, 0.16f, 0.12f]))
        {
            case 0:
                (x, level) = RidgeAlong(cliff, x, level, _random.Next(3, 17));
                break;
            case 1:
            {
                // steep on one side, long on the other
                var up = _random.Next(0, 4);
                (x, level) = RidgeSlope(cliff, x, level, up);
                (x, level) = RidgeSlope(cliff, x, level, -Math.Min(up + 1, _random.Next(1, 5)));
                break;
            }
            case 2:
            {
                var rises = Chance(0.5f);
                for (var i = _random.Next(2, 4); i > 0; i--)
                {
                    (x, level) = RidgeAlong(cliff, x, level, _random.Next(2, 7), 0f);
                    if (rises || level >= 4)
                        (x, level) = RidgeSlope(cliff, x, level, (rises ? 1 : -1) * _random.Next(1, 3));
                }

                break;
            }
            case 3:
                for (var i = _random.Next(2, 4); i > 0; i--)
                {
                    var tooth = _random.Next(1, 3);
                    (x, level) = RidgeSlope(cliff, x, level, tooth);
                    (x, level) = RidgeSlope(cliff, x, level, -tooth);
                    if (Chance(0.4f))
                        (x, level) = RidgeAlong(cliff, x, level, 3, 0f);
                }

                break;
            default:
                (x, level) = RidgeSlope(cliff, x, level, _random.Next(1, 4));
                (x, level) = RidgeAlong(cliff, x, level, _random.Next(1, 5), 0f);
                cliff.Ends.Add(new Vector2i(x, level));
                return cliff;
        }

        RidgeDown(cliff, x, level);
        return cliff;
    }

    /// <summary>
    /// So many steps of two tiles up, or down when negative
    /// </summary>
    private static (int X, int Level) RidgeSlope(Cliff cliff, int x, int level, int steps)
    {
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            if (steps < 0)
                level -= 2;

            cliff.AddRidge(steps < 0 ? "TopDiagNwMid" : "TopDiagNeMid", x, level, 2);
            x += 2;
            if (steps > 0)
                level += 2;
        }

        return (x, level);
    }

    /// <summary>
    /// The face from the west side at column 0, level 0, eastwards. Returns the column and the level it ends at, ready
    /// for the east side. The rim winds the way it does on hand-made maps: down from the side, level, up, a peak or a
    /// notch, and up to the other side, and all the while it follows <paramref name="line"/>
    /// </summary>
    private (int Right, int Level) DrawFace(Cliff cliff, int west, int width, Func<float, float> line, float clefts, float steps)
    {
        AddWestSide(cliff, 0, 0, west);

        var x = 0;
        var level = 0;
        var swing = Math.Clamp(width / 5, 3, 8);
        var last = 'w';
        while (true)
        {
            var left = width - x;
            if (left <= 6 && last != 'w')
                break;

            // the bluff hangs below its sides, so the wanted level lies a little under the line
            var wanted = line(x + 4) - swing * 0.45f;
            var deepest = (int) MathF.Floor(wanted) - swing;
            var highest = (int) MathF.Ceiling(wanted) + swing;
            var below = Math.Clamp((wanted - level) / swing, -1f, 1f); // above 0: the rim has to climb
            var down = level - 2 < deepest ? 0f : 1f - 0.75f * below;
            var up = level + 2 > highest ? 0f : 1f + 0.75f * below;

            // down, level, up, cleft, step down, step up
            Span<float> weights =
            [
                last == 'l' ? 0f : last == 'w' ? 3.2f : last == 'r' ? 0.8f * down : 1.2f * down,
                last == 'f' ? 0f : last == 'w' ? 0.8f : 1.5f,
                last is 'r' or 'w' or 'c' or 'd' ? 0f : last == 'l' ? 0.7f * up : 1.2f * up,
                last is 'r' or 'f' && left > 8 ? clefts * (last == 'r' ? 6f : 2.5f) : 0f,
                last is 'l' or 'f' && level - 6 >= deepest ? steps * 3f * down : 0f,
                last is 'r' or 'f' && level + 6 <= highest ? steps * 3f * up : 0f,
            ];

            switch (PickWeighted(weights))
            {
                case 0:
                {
                    var count = Math.Min(1 + PickWeighted([0.35f, 0.35f, 0.3f]), Math.Max(1, (level - deepest) / 2));
                    for (var i = 0; i < count; i++)
                    {
                        // below an upright rim the first piece has a flat top instead of a peak
                        var piece = i > 0 || last is not ('w' or 'c' or 'd') ? "AngleL1" : count > 1 ? "AngleL2" : "AngleL3";
                        level -= 2;
                        cliff.AddFace(piece, x, level, 2, level + 6);
                        x += 2;
                    }

                    last = 'l';
                    break;
                }
                case 1:
                {
                    var count = 1 + PickWeighted([0.42f, 0.38f, 0.2f]);
                    for (var i = 0; i < count; i++)
                    {
                        cliff.AddFace("FaceFront", x, level, 2, level + FaceHeight);
                        x += 2;
                    }

                    last = 'f';
                    break;
                }
                case 2:
                {
                    var count = Math.Min(1 + PickWeighted([0.35f, 0.35f, 0.3f]), Math.Max(1, (highest - level) / 2));
                    for (var i = 0; i < count; i++)
                    {
                        cliff.AddFace("AngleR1", x, level, 2, level + 6);
                        level += 2;
                        x += 2;
                    }

                    last = 'r';
                    break;
                }
                case 3:
                    AddCleft(cliff, x, level, PickWeighted([0.7f, 0.3f]));
                    x += 2;
                    last = 'c';
                    break;
                case 4:
                {
                    // the rim turns straight down for a few tiles
                    var height = level - 9 >= deepest && Chance(0.35f) ? 1 : 0;
                    var foot = level - FaceHeight - SidePiece * height;
                    cliff.AddFace("CornerL", x, level, 2, level + FaceHeight);
                    AddRim(cliff, "R", x + 1, level - SidePiece * height, SidePiece * height);
                    AddStrip(cliff, "L", x, foot, height);
                    level = foot;
                    x++;
                    last = 'd';
                    break;
                }
                default:
                {
                    // and straight up
                    var height = level + 9 <= highest && Chance(0.35f) ? 1 : 0;
                    var top = level + FaceHeight + SidePiece * height;
                    AddRim(cliff, "L", x - 1, level + FaceHeight, SidePiece * height);
                    cliff.AddFace("CornerR", x - 1, top, 2, top + FaceHeight);
                    AddStrip(cliff, "R", x, level, height);
                    level = top;
                    x++;
                    last = 'u';
                    break;
                }
            }
        }

        // up to the east side; it wants a level or a rising stretch under it
        var rise = Math.Clamp(((int) line(width) + _random.Next(-1, 2) * 2 - level) / 2, 0, 3);
        if (rise == 0 && last is not ('r' or 'f'))
            rise = 1;

        for (var i = 0; i < rise; i++)
        {
            cliff.AddFace(i < rise - 1 ? "AngleR1" : rise > 1 || last == 'r' ? "AngleR2" : "AngleR3", x, level, 2, level + 6);
            level += 2;
            x += 2;
        }

        return (x, level);
    }

    /// <summary>
    /// The row on top of the rim of a side
    /// </summary>
    private static int SideTop(int level, int height)
    {
        return level + FaceHeight + 2 + SidePiece * height;
    }

    /// <summary>
    /// The side of a bluff towards the west: an upright rim over the first column and the strip of rock left of it
    /// </summary>
    private static void AddWestSide(Cliff cliff, int x, int level, int height)
    {
        AddRim(cliff, "R", x, level + FaceHeight, 2 + SidePiece * height);
        AddStrip(cliff, "L", x - 1, level, height);
    }

    private static void AddEastSide(Cliff cliff, int x, int level, int height)
    {
        AddRim(cliff, "L", x - 1, level + FaceHeight, 2 + SidePiece * height);
        AddStrip(cliff, "R", x, level, height);
    }

    /// <summary>
    /// An upright rim. <paramref name="lit"/> is the side of the high ground it is drawn for
    /// </summary>
    private static void AddRim(Cliff cliff, string lit, int x, int y, int length)
    {
        while (length > 0)
        {
            var piece = Math.Min(length, 3);
            cliff.Add((piece == 3 ? "TopVerticalLong" : piece == 2 ? "TopVerticalMid" : "TopSingle") + lit, x, y);
            y += piece;
            length -= piece;
        }
    }

    /// <summary>
    /// The strip of rock under an upright rim, six tiles high and three more for every step of
    /// <paramref name="height"/>. The top piece hides its ragged foot behind the one below
    /// </summary>
    private static void AddStrip(Cliff cliff, string side, int x, int y, int height)
    {
        if (height > 0)
        {
            cliff.Add($"Diag{side}2", x, y);
            for (var i = 1; i < height; i++)
            {
                cliff.Add($"Diag{side}1", x, y + FaceHeight + SidePiece * (i - 1));
            }
        }

        cliff.Add($"Diag{side}3", x, y + SidePiece * height);
    }

    /// <summary>
    /// A narrow cleft cut into the rim, two tiles wide
    /// </summary>
    private static void AddCleft(Cliff cliff, int x, int level, int height)
    {
        var top = level + FaceHeight + SidePiece * height;
        AddRim(cliff, "L", x - 1, level + FaceHeight, SidePiece * height);
        AddRim(cliff, "R", x + 2, level + FaceHeight, SidePiece * height);
        cliff.AddFace("CornerR", x - 1, top, 2, top + FaceHeight);
        cliff.AddFace("CornerL", x + 1, top, 2, top + FaceHeight);
        AddStrip(cliff, "R", x, level, height);
        AddStrip(cliff, "L", x + 1, level, height);
    }

    #endregion

    #region Ridges

    /// <summary>
    /// A ridge rising to the north-east. Starts at the foot, returns the column and the row the level stretch goes on at
    /// </summary>
    private (int X, int Level) RidgeUp(Cliff cliff, int x, int y)
    {
        var level = y + 1;
        if (Chance(0.4f))
        {
            cliff.AddRidge("TopDiagNeLong", x, y, 4);
            x += 4;
            level += 2;
        }
        else
        {
            cliff.AddRidge("TopDiagNeShort", x, y, 2);
            x += 2;
        }

        if (Chance(0.25f))
        {
            cliff.AddRidge("TopDiagNeMid", x, level, 2);
            x += 2;
            level += 2;
        }

        return (x, level);
    }

    /// <summary>
    /// The end of a ridge going down to the south-east, tapering off
    /// </summary>
    private int RidgeDown(Cliff cliff, int x, int level)
    {
        if (Chance(0.25f))
        {
            level -= 2;
            cliff.AddRidge("TopDiagNwMid", x, level, 2);
            x += 2;
        }

        if (Chance(0.45f))
        {
            cliff.AddRidge("TopDiagNwLong", x, level - 3, 4);
            return x + 4;
        }

        cliff.AddRidge("TopDiagNwShort", x, level - 1, 2);
        return x + 2;
    }

    /// <summary>
    /// A level stretch of ridge about <paramref name="length"/> long, sometimes with a step up or down in it
    /// </summary>
    private (int X, int Level) RidgeAlong(Cliff cliff, int x, int level, int length, float steps = 0.14f)
    {
        var end = x + length;
        var start = level;
        while (x < end)
        {
            var step = PickWeighted([1f, level < start + 4 ? steps : 0f, level > start - 2 ? steps : 0f]);
            if (step == 0)
            {
                cliff.AddRidge("TopHorizontal", x, level, 3);
                x += 3;
            }
            else if (step == 1)
            {
                cliff.AddRidge("TopDiagNeMid", x, level, 2);
                level += 2;
                x += 2;
            }
            else
            {
                level -= 2;
                cliff.AddRidge("TopDiagNwMid", x, level, 2);
                x += 2;
            }
        }

        return (x, level);
    }

    /// <summary>
    /// The ridge on top of a west side. Without <paramref name="reach"/> it is a stub that breaks off at once. Returns
    /// the column it ends at
    /// </summary>
    private int AddRidgeFromWest(Cliff cliff, int x, int y, int reach)
    {
        if (reach == 0)
        {
            var far = Chance(0.35f);
            cliff.AddRidge(far ? "TopDiagNeLong" : "TopDiagNeShort", x, y, far ? 4 : 2);
            cliff.Ends.Add(new Vector2i(x + (far ? 4 : 2), y + (far ? 3 : 1)));
            return x + (far ? 4 : 2);
        }

        var (right, level) = RidgeUp(cliff, x, y);
        if (right - x < reach)
            (right, level) = RidgeAlong(cliff, right, level, reach - (right - x));

        if (Chance(0.75f))
            return RidgeDown(cliff, right, level);

        cliff.Ends.Add(new Vector2i(right, level));
        return right;
    }

    /// <summary>
    /// The same from the east side, drawn from right to left
    /// </summary>
    private int AddRidgeFromEast(Cliff cliff, int x, int y, int reach)
    {
        var left = x - reach;
        var far = Chance(0.4f);
        x -= far ? 4 : 2;
        cliff.AddRidge(far ? "TopDiagNwLong" : "TopDiagNwShort", x, y, far ? 4 : 2);
        var level = y + (far ? 3 : 1);
        if (reach == 0)
        {
            cliff.Ends.Add(new Vector2i(x - 1, level));
            return x;
        }

        if (Chance(0.25f))
        {
            x -= 2;
            cliff.AddRidge("TopDiagNwMid", x, level, 2);
            level += 2;
        }

        while (x > left)
        {
            x -= 3;
            cliff.AddRidge("TopHorizontal", x, level, 3);
        }

        if (!Chance(0.75f))
        {
            cliff.Ends.Add(new Vector2i(x - 1, level));
            return x;
        }

        if (Chance(0.45f))
        {
            cliff.AddRidge("TopDiagNeLong", x - 4, level - 3, 4);
            return x - 4;
        }

        cliff.AddRidge("TopDiagNeShort", x - 2, level - 1, 2);
        return x - 2;
    }

    /// <summary>
    /// A ridge from side to side without a gap. Level stretches are three tiles wide and the steps two, so not every
    /// width can be closed: false when this one cannot
    /// </summary>
    private bool CloseTop(Cliff cliff, int left, int leftTop, int right, int rightTop)
    {
        var width = right - left - 4;
        var climb = rightTop - leftTop;
        if (width < 0 || climb % 2 != 0)
            return false;

        climb /= 2;
        var ways = new List<(int Flat, int Up, int Down)>();
        for (var up = 0; up <= 4; up++)
        {
            var down = up - climb;
            var rest = width - 2 * (up + down);
            if (down is >= 0 and <= 4 && rest >= 0 && rest % 3 == 0)
                ways.Add((rest / 3, up, down));
        }

        if (ways.Count == 0)
            return false;

        var (flat, ups, downs) = Pick(ways);
        cliff.AddRidge("TopDiagNeShort", left, leftTop, 2);
        var x = left + 2;
        var level = leftTop + 1;

        // up first, down last, the level stretches anywhere between: a rounded back
        while (ups > 0 || flat > 0 || downs > 0)
        {
            var step = PickWeighted([ups > 0 ? 3f : 0f, flat, ups == 0 && downs > 0 ? 1.2f : 0f]);
            switch (step)
            {
                case 0:
                    cliff.AddRidge("TopDiagNeMid", x, level, 2);
                    level += 2;
                    x += 2;
                    ups--;
                    break;
                case 1:
                    cliff.AddRidge("TopHorizontal", x, level, 3);
                    x += 3;
                    flat--;
                    break;
                default:
                    level -= 2;
                    cliff.AddRidge("TopDiagNwMid", x, level, 2);
                    x += 2;
                    downs--;
                    break;
            }
        }

        cliff.AddRidge("TopDiagNwShort", x, level - 1, 2);
        return true;
    }

    /// <summary>
    /// The ridges stay clear of the rim of the face below them
    /// </summary>
    private static bool TopIsClear(Cliff cliff, int room)
    {
        foreach (var (x, bottom) in cliff.Ridge)
        {
            if (cliff.Rim.TryGetValue(x, out var top) && x > 1 && cliff.Rim.ContainsKey(x + 2) && bottom - top < room)
                return false;
        }

        return true;
    }

    #endregion
}
