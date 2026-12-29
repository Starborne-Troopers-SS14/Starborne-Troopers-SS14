using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator;
using Content.Shared._ST14.Sectors;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// Draws the map of a sector from what stands and lies on it. It knows nothing of the engine: whatever is there is laid
/// down first, <see cref="Finish"/> then thinks out what it amounts to. That takes a while, so it is done beside the game
/// </summary>
public sealed class ST14SurfaceDraft
{
    /// <summary>
    /// What the pieces of a mountain are called, see wall.yml
    /// </summary>
    private const string Cliff = "ST14WallRock";

    /// <summary>
    /// Two tiles of a straight face
    /// </summary>
    public const string Face = Cliff + "FaceFront";

    private const int Side = ST14SurfaceSheet.Side;
    private const int PerTile = ST14SurfaceSheet.PerTile;

    /// <summary>
    /// Cells of the shapes along the side of a cell of the map, and how many of them fill it
    /// </summary>
    private const int Fine = ST14SectorShapes.CellsPerTile / PerTile;
    private const int Filled = 6;

    /// <summary>
    /// How far the ground behind a cliff takes to come down to the ground before it, in cells
    /// </summary>
    private const int Fall = 34;

    /// <summary>
    /// Where the steps of the high ground begin, 1 is the edge of a cliff
    /// </summary>
    private const float Slope = 0.22f;
    private const float Rise = 0.47f;
    private const float Height = 0.72f;

    /// <summary>
    /// Which way the high ground lies from a cliff
    /// </summary>
    private enum Way : byte
    {
        None,
        North,
        East,
        South,
        West,
        SouthEast,
        SouthWest,
    }

    /// <summary>
    /// The step to the next cell that way
    /// </summary>
    private static readonly int[] Steps = [0, Side, 1, -Side, -1, 1 - Side, -1 - Side];

    private readonly bool[] _floor = new bool[Side * Side];
    private readonly bool[] _solid = new bool[Side * Side];

    /// <summary>
    /// The part of every cell that is a cliff, a bit for each cell of the shapes in it
    /// </summary>
    private readonly ushort[] _cliff = new ushort[Side * Side];
    private readonly Way[] _ways = new Way[Side * Side];

    /// <summary>
    /// The cliffs that only show their edge
    /// </summary>
    private readonly bool[] _ridge = new bool[Side * Side];
    private readonly float[] _cover = new float[ST14SurfaceSheet.Squares * ST14SurfaceSheet.Squares * ST14SurfaceSheet.Covers];

    #region What is there

    public void AddFloor(Vector2i tile)
    {
        for (var y = 0; y < PerTile; y++)
        {
            for (var x = 0; x < PerTile; x++)
            {
                if (At(tile.X * PerTile + x, tile.Y * PerTile + y) is { } at)
                    _floor[at] = true;
            }
        }
    }

    /// <summary>
    /// A piece of a mountain, by the outline of its drawing. False for one nobody knows
    /// </summary>
    public bool AddCliff(string id, Vector2i tile)
    {
        if (!id.StartsWith(Cliff) || OutlineOf(id) is not { } outline)
            return false;

        var (way, ridge) = HighGroundOf(id[Cliff.Length..]);
        foreach (var (x, y, bits) in outline)
        {
            if (At(tile.X * PerTile + x, tile.Y * PerTile + y) is not { } at)
                continue;

            _cliff[at] |= bits;
            _ways[at] = way;
            _ridge[at] = ridge;
        }

        return true;
    }

    /// <summary>
    /// A rock or a cactus, by the outline of its drawing. The more of them the more stony is the ground. False for one nobody
    /// knows
    /// </summary>
    public bool AddRock(string id, Vector2i tile)
    {
        if (OutlineOf(id) is not { } outline)
            return false;

        foreach (var (x, y, bits) in outline)
        {
            if (BitOperations.PopCount(bits) >= Filled)
                AddSolid(tile.X * PerTile + x, tile.Y * PerTile + y);
        }

        AddCover(ST14SurfaceCover.Stone, tile, ST14SectorShapes.Get(id).Drawn.Area);
        return true;
    }

    /// <summary>
    /// Nobody walks through this cell
    /// </summary>
    public void AddSolid(int x, int y)
    {
        if (At(x, y) is { } at)
            _solid[at] = true;
    }

    /// <summary>
    /// Something small on the ground, <paramref name="area"/> tiles of it around a place
    /// </summary>
    public void AddCover(ST14SurfaceCover cover, Vector2 tile, float area)
    {
        var x = (int) MathF.Floor(tile.X / ST14SurfaceSheet.SquareTiles);
        var y = (int) MathF.Floor(tile.Y / ST14SurfaceSheet.SquareTiles);
        if ((uint) x < ST14SurfaceSheet.Squares && (uint) y < ST14SurfaceSheet.Squares)
            _cover[(y * ST14SurfaceSheet.Squares + x) * ST14SurfaceSheet.Covers + (int) cover] += area;
    }

    private static int? At(int x, int y)
    {
        return (uint) x < Side && (uint) y < Side ? y * Side + x : null;
    }

    /// <summary>
    /// A face has the high ground behind it, in the north. The strips at the sides of a mountain and the upright rims on
    /// top of them have it on the inner side. A ridge is an edge seen from behind: the high ground comes up to it from
    /// the south
    /// </summary>
    private static (Way Way, bool Ridge) HighGroundOf(string piece)
    {
        return piece switch
        {
            "TopHorizontal" => (Way.South, true),
            _ when piece.StartsWith("TopDiagNe") => (Way.SouthEast, true),
            _ when piece.StartsWith("TopDiagNw") => (Way.SouthWest, true),
            _ when piece.StartsWith("Top") => (piece.EndsWith('L') ? Way.West : Way.East, true),
            _ when piece.StartsWith("DiagL") => (Way.East, false),
            _ when piece.StartsWith("DiagR") => (Way.West, false),
            _ => (Way.North, false),
        };
    }

    private static readonly ConcurrentDictionary<string, (int X, int Y, ushort Bits)[]?> Outlines = new();

    /// <summary>
    /// The cells a drawing covers, counted from the corner of the tile it stands on, and which part of each
    /// </summary>
    private static (int X, int Y, ushort Bits)[]? OutlineOf(string id)
    {
        return Outlines.GetOrAdd(id, _ =>
        {
            if (!ST14SectorShapes.TryGet(id, out var shape))
                return null;

            var cells = new Dictionary<(int X, int Y), ushort>();
            foreach (var (x, y) in shape.Drawn.Cells)
            {
                var cell = (X: (int) MathF.Floor((float) x / Fine), Y: (int) MathF.Floor((float) y / Fine));
                cells[cell] = (ushort) (cells.GetValueOrDefault(cell) | 1 << (y - cell.Y * Fine) * Fine + x - cell.X * Fine);
            }

            return cells.Select(c => (c.Key.X, c.Key.Y, c.Value)).ToArray();
        });
    }

    #endregion

    #region What it amounts to

    public ST14SurfaceSheet Finish()
    {
        var cliff = _cliff.Select(bits => BitOperations.PopCount(bits) >= Filled).ToArray();
        var reached = Reached(cliff);
        var heights = Heights(cliff);

        var sheet = new ST14SurfaceSheet();
        for (var at = 0; at < cliff.Length; at++)
        {
            sheet[at] = !_floor[at] ? ST14SurfaceCell.Nothing
                : cliff[at] ? IsRim(at) ? ST14SurfaceCell.Rim : ST14SurfaceCell.Face
                : !reached[at] ? ST14SurfaceCell.Top
                : _solid[at] ? ST14SurfaceCell.Solid
                : heights[at] switch
                {
                    > Height => ST14SurfaceCell.Height,
                    > Rise => ST14SurfaceCell.Rise,
                    > Slope => ST14SurfaceCell.Slope,
                    _ => ST14SurfaceCell.Ground,
                };
        }

        const float square = ST14SurfaceSheet.SquareTiles * ST14SurfaceSheet.SquareTiles;
        for (var i = 0; i < _cover.Length; i++)
        {
            var (at, cover) = (i / ST14SurfaceSheet.Covers, (ST14SurfaceCover) (i % ST14SurfaceSheet.Covers));
            sheet.SetCover(at % ST14SurfaceSheet.Squares, at / ST14SurfaceSheet.Squares, cover, _cover[i] / square);
        }

        return sheet;

        // a ridge is nothing but its edge. On top of a face the edge is a tile high, and where the face goes up or down it
        // runs on round the corners
        bool IsRim(int at)
        {
            var above = at + Side;
            return _ridge[at] || above + Side >= cliff.Length || !cliff[above] || !cliff[above + Side] || IsHigh(above - 1) || IsHigh(above + 1);
        }

        bool IsHigh(int at)
        {
            return !cliff[at] && (!reached[at] || heights[at] > Rise);
        }
    }

    /// <summary>
    /// What can be walked to from outside of the sector, past everything but cliffs
    /// </summary>
    private static bool[] Reached(bool[] cliff)
    {
        var reached = new bool[cliff.Length];
        var ways = new Stack<int>();
        Go(0);
        while (ways.TryPop(out var at))
        {
            if (at % Side > 0)
                Go(at - 1);

            if (at % Side < Side - 1)
                Go(at + 1);

            if (at >= Side)
                Go(at - Side);

            if (at < cliff.Length - Side)
                Go(at + Side);
        }

        return reached;

        void Go(int at)
        {
            if (reached[at] || cliff[at])
                return;

            reached[at] = true;
            ways.Push(at);
        }
    }

    /// <summary>
    /// How high the open ground lies: 1 behind the edge of a cliff, 0 before it and far from any. Between the two it
    /// depends on which is nearer
    /// </summary>
    private float[] Heights(bool[] cliff)
    {
        var high = new List<int>();
        var low = new List<int>();
        for (var at = Side + 1; at < cliff.Length - Side - 1; at++)
        {
            if (!cliff[at])
                continue;

            var step = Steps[(int) _ways[at]];
            if (!cliff[at + step])
                high.Add(at + step);

            if (!cliff[at - step])
                low.Add(at - step);
        }

        var up = Distances(cliff, high);
        var down = Distances(cliff, low);
        var heights = new float[cliff.Length];
        for (var at = 0; at < heights.Length; at++)
        {
            // far from the high ground, or nothing low anywhere near
            if (up[at] > 0)
                heights[at] = (1f - (up[at] - 1f) / Fall) * (down[at] > 0 ? down[at] / (float) (up[at] + down[at]) : 1f);
        }

        // the steps come out round
        for (var round = 0; round < 3; round++)
        {
            Smooth(cliff, heights, Side, 1);
            Smooth(cliff, heights, 1, Side);
        }

        return heights;
    }

    /// <summary>
    /// The way from the nearest of these cells to every other one over open ground, 1 for themselves and 0 where it is
    /// too far
    /// </summary>
    private static int[] Distances(bool[] cliff, List<int> from)
    {
        var distances = new int[cliff.Length];
        var next = new List<int>();
        foreach (var at in from)
        {
            Go(at, 1);
        }

        for (var way = 2; way <= Fall; way++)
        {
            var last = next;
            next = new List<int>();
            foreach (var at in last)
            {
                if (at % Side is 0 or Side - 1 || at < Side || at >= cliff.Length - Side)
                    continue;

                Go(at - 1, way);
                Go(at + 1, way);
                Go(at - Side, way);
                Go(at + Side, way);

                // every other step goes slantwise as well, so the distances grow about as fast every way. Not between two
                // cliffs that touch at a corner
                if (way % 2 != 0)
                    continue;

                foreach (var (x, y) in (ReadOnlySpan<(int, int)>) [(-1, -Side), (1, -Side), (-1, Side), (1, Side)])
                {
                    if (!cliff[at + x] && !cliff[at + y])
                        Go(at + x + y, way);
                }
            }
        }

        return distances;

        void Go(int at, int way)
        {
            if (distances[at] != 0 || cliff[at])
                return;

            distances[at] = way;
            next.Add(at);
        }
    }

    /// <summary>
    /// Evens out every line, from one cliff to the next
    /// </summary>
    private static void Smooth(bool[] cliff, float[] heights, int line, int step)
    {
        const int reach = 3;
        var sums = new float[Side + 1];
        for (var first = 0; first < Side * line; first += line)
        {
            for (var start = 0; start < Side; start++)
            {
                var end = start;
                sums[start] = 0f;
                for (; end < Side && !cliff[first + end * step]; end++)
                {
                    sums[end + 1] = sums[end] + heights[first + end * step];
                }

                for (var i = start; i < end; i++)
                {
                    var (from, to) = (Math.Max(start, i - reach), Math.Min(end, i + reach + 1));
                    heights[first + i * step] = (sums[to] - sums[from]) / (to - from);
                }

                start = end;
            }
        }
    }

    #endregion
}
