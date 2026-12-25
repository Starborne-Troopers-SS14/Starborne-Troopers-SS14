using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// How the ground is to fight on: can everything be reached, is it as far to the points from either of two opposite
/// sides, is there cover everywhere
/// </summary>
public sealed partial class ST14SectorGenerator
{
    /// <summary>
    /// Points a tile the distances are kept for
    /// </summary>
    private const int Fine = 4;
    private const int FineSide = Size * Fine;
    private const int CellsPerFine = PerTile / Fine;

    /// <summary>
    /// Half the width of the way somebody needs to pass, in tiles
    /// </summary>
    private const float WalkerRadius = 0.7f;

    /// <summary>
    /// From every quarter of a tile to the nearest solid thing, in tiles
    /// </summary>
    private readonly float[] _clearance = new float[FineSide * FineSide];

    private void MeasureClearance(ST14Ground solid)
    {
        const float straight = 1f / Fine;
        const float slant = 1.41421f / Fine;

        for (var y = 0; y < FineSide; y++)
        {
            for (var x = 0; x < FineSide; x++)
            {
                var blocked = false;
                for (var j = 0; j < CellsPerFine && !blocked; j++)
                {
                    for (var i = 0; i < CellsPerFine && !blocked; i++)
                    {
                        blocked = (_canvas[x * CellsPerFine + i, y * CellsPerFine + j] & solid) != 0;
                    }
                }

                _clearance[y * FineSide + x] = blocked ? 0f : 1000f;
            }
        }

        // two sweeps over the ground carry the distance along
        for (var y = 0; y < FineSide; y++)
        {
            for (var x = 0; x < FineSide; x++)
            {
                var at = y * FineSide + x;
                var best = _clearance[at];
                if (x > 0)
                    best = MathF.Min(best, _clearance[at - 1] + straight);
                if (y > 0)
                {
                    best = MathF.Min(best, _clearance[at - FineSide] + straight);
                    if (x > 0)
                        best = MathF.Min(best, _clearance[at - FineSide - 1] + slant);
                    if (x < FineSide - 1)
                        best = MathF.Min(best, _clearance[at - FineSide + 1] + slant);
                }

                _clearance[at] = best;
            }
        }

        for (var y = FineSide - 1; y >= 0; y--)
        {
            for (var x = FineSide - 1; x >= 0; x--)
            {
                var at = y * FineSide + x;
                var best = _clearance[at];
                if (x < FineSide - 1)
                    best = MathF.Min(best, _clearance[at + 1] + straight);
                if (y < FineSide - 1)
                {
                    best = MathF.Min(best, _clearance[at + FineSide] + straight);
                    if (x < FineSide - 1)
                        best = MathF.Min(best, _clearance[at + FineSide + 1] + slant);
                    if (x > 0)
                        best = MathF.Min(best, _clearance[at + FineSide - 1] + slant);
                }

                _clearance[at] = best;
            }
        }
    }

    private float ClearanceAt(float x, float y)
    {
        var fx = (int) (x * Fine);
        var fy = (int) (y * Fine);
        return (uint) fx < FineSide && (uint) fy < FineSide ? _clearance[fy * FineSide + fx] : 0f;
    }

    private bool Walkable(int x, int y)
    {
        return ClearanceAt(x + 0.5f, y + 0.5f) >= WalkerRadius;
    }

    /// <summary>
    /// The way on foot from a tile to every other one, in tiles
    /// </summary>
    private float[] WaysFrom(Vector2i start)
    {
        var ways = new float[Size * Size];
        Array.Fill(ways, float.PositiveInfinity);
        var queue = new PriorityQueue<int, float>();
        ways[start.Y * Size + start.X] = 0f;
        queue.Enqueue(start.Y * Size + start.X, 0f);

        while (queue.TryDequeue(out var at, out var way))
        {
            if (way > ways[at])
                continue;

            var x = at % Size;
            var y = at / Size;
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if (dx == 0 && dy == 0 || (uint) nx >= Size || (uint) ny >= Size || !_walkable[ny * Size + nx])
                        continue;

                    var next = way + (dx != 0 && dy != 0 ? 1.41421f : 1f);
                    if (next >= ways[ny * Size + nx])
                        continue;

                    ways[ny * Size + nx] = next;
                    queue.Enqueue(ny * Size + nx, next);
                }
            }
        }

        return ways;
    }

    private readonly bool[] _walkable = new bool[Size * Size];

    /// <summary>
    /// Tiles that can be walked to from the point in the middle
    /// </summary>
    private readonly bool[] _reached = new bool[Size * Size];

    private void Measure()
    {
        MeasureClearance(ST14Ground.Solid | ST14Ground.Outside);

        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                _walkable[y * Size + x] = Walkable(x, y);
            }
        }

        var ways = _plan.Points.Select(WaysFrom).ToList();
        for (var i = 0; i < _reached.Length; i++)
        {
            _reached[i] = ways[0][i] < float.PositiveInfinity;
        }

        _plan.CutOff = CutOff().Sum(pocket => pocket.Count);

        var all = new float[6];
        for (var edge = 0; edge < 6; edge++)
        {
            var from = FreeTileNear(ST14SectorLayout.AlongEdge(edge, 14f, 0f));
            _plan.ToMiddle[edge] = ways[0][from];
            _plan.ToNearest[edge] = ways.Min(w => w[from]);
            all[edge] = ways.Sum(w => w[from]);
        }

        _plan.Unevenness = 0f;
        for (var edge = 0; edge < 3; edge++)
        {
            _plan.Unevenness = MathF.Max(_plan.Unevenness, Difference(_plan.ToNearest[edge], _plan.ToNearest[edge + 3]));
            _plan.Unevenness = MathF.Max(_plan.Unevenness, Difference(all[edge], all[edge + 3]));
        }
    }

    /// <summary>
    /// Pockets of ground nobody can walk to, by their tiles. The tops of steep hills are meant to be out of reach, and a
    /// nook of a few tiles between two rocks is nothing to miss
    /// </summary>
    private List<List<int>> CutOff()
    {
        const int nook = 6;

        var pockets = new List<List<int>>();
        var seen = new bool[Size * Size];
        for (var start = 0; start < seen.Length; start++)
        {
            if (!_walkable[start] || _reached[start] || seen[start])
                continue;

            var pocket = new List<int> { start };
            seen[start] = true;
            for (var i = 0; i < pocket.Count; i++)
            {
                foreach (var next in (ReadOnlySpan<int>) [pocket[i] - 1, pocket[i] + 1, pocket[i] - Size, pocket[i] + Size])
                {
                    if (!_walkable[next] || seen[next])
                        continue;

                    seen[next] = true;
                    pocket.Add(next);
                }
            }

            if (pocket.Count > nook && !_hillTops.Any(top => pocket.Any(at => MathF.Abs(at % Size - top.X) < 3f && MathF.Abs(at / Size - top.Y) < 3f)))
                pockets.Add(pocket);
        }

        return pockets;
    }

    /// <summary>
    /// Rocks come where there is room for them, and now and then one of them closes the only way into a pocket. It goes
    /// again
    /// </summary>
    private void OpenPockets()
    {
        for (var round = 0; round < 8; round++)
        {
            Measure();
            var removed = false;
            foreach (var pocket in CutOff())
            {
                if (RockBetween(pocket) is not { } rock)
                    continue;

                _rocks.Remove(rock);
                _plan.Entities.Remove(rock);
                removed = true;
            }

            if (!removed)
                return;

            _canvas.Wipe(ST14Ground.Thing | ST14Ground.Solid);
            foreach (var (id, tile) in _plan.Entities)
            {
                // the resource fields have no shape, they stand on ground kept free for them
                if (_plan.Points.Contains(tile))
                    continue;

                var shape = ST14SectorShapes.Get(id);
                _canvas.Paint(shape.Drawn, tile.X * PerTile, tile.Y * PerTile, ST14Ground.Thing);
                _canvas.Paint(shape.Solid, tile.X * PerTile, tile.Y * PerTile, ST14Ground.Solid);
            }
        }
    }

    /// <summary>
    /// The rock that is nearest to both a pocket and the ground around it that can be walked to
    /// </summary>
    private ST14PlannedEntity? RockBetween(List<int> pocket)
    {
        const int near = 5;

        ST14PlannedEntity? best = null;
        var least = float.MaxValue;
        foreach (var rock in _rocks)
        {
            var inside = float.MaxValue;
            foreach (var at in pocket)
            {
                inside = MathF.Min(inside, new Vector2(at % Size - rock.Tile.X, at / Size - rock.Tile.Y).Length());
            }

            if (inside > near)
                continue;

            var outside = float.MaxValue;
            for (var dy = -near; dy <= near; dy++)
            {
                for (var dx = -near; dx <= near; dx++)
                {
                    var x = rock.Tile.X + dx;
                    var y = rock.Tile.Y + dy;
                    if ((uint) x < Size && (uint) y < Size && _reached[y * Size + x])
                        outside = MathF.Min(outside, new Vector2(dx, dy).Length());
                }
            }

            if (inside + outside >= least)
                continue;

            least = inside + outside;
            best = rock;
        }

        return best;
    }

    private void MeasureCover()
    {
        _plan.Rocks = _rocks.Count;

        MeasureClearance(ST14Ground.Solid);
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                if (_reached[y * Size + x])
                    _plan.Exposed = MathF.Max(_plan.Exposed, ClearanceAt(x + 0.5f, y + 0.5f));
            }
        }
    }

    private static float Difference(float a, float b)
    {
        return float.IsInfinity(a) || float.IsInfinity(b) ? 1f : MathF.Abs(a - b) / MathF.Max(1f, (a + b) / 2f);
    }

    private int FreeTileNear(Vector2 at)
    {
        var tile = ST14SectorLayout.Tile(at);
        for (var radius = 0; radius < 12; radius++)
        {
            for (var y = tile.Y - radius; y <= tile.Y + radius; y++)
            {
                for (var x = tile.X - radius; x <= tile.X + radius; x++)
                {
                    if ((uint) x < Size && (uint) y < Size && _walkable[y * Size + x])
                        return y * Size + x;
                }
            }
        }

        return tile.Y * Size + tile.X;
    }
}
