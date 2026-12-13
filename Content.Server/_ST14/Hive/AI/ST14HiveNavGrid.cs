using System.Numerics;

namespace Content.Server._ST14.Hive.AI;

[Flags]
public enum ST14HiveNavTile : byte
{
    None = 0,

    /// <summary>
    /// No floor here: the edge of the world, a trench or a dug-out
    /// </summary>
    Empty = 1 << 0,

    /// <summary>
    /// Something solid that cannot be brought down
    /// </summary>
    Blocked = 1 << 1,

    /// <summary>
    /// Something solid the bugs can tear down
    /// </summary>
    Breakable = 1 << 2,

    /// <summary>
    /// Nobody sees through it
    /// </summary>
    Opaque = 1 << 3,
}

/// <summary>
/// Where the bugs can walk on one grid. The big bugs are wider than a tile, so ways are laid over the corners of the
/// tiles: a bug stands on a corner when the four tiles around it are free, and then it fits there for certain
/// </summary>
public sealed class ST14HiveNavGrid
{
    /// <summary>
    /// Half of the body of a bug, with a little room
    /// </summary>
    public const float HalfBody = 0.65f;

    public readonly EntityUid Grid;
    public readonly Vector2i Origin;
    public readonly int Width;
    public readonly int Height;

    /// <summary>
    /// Corners in a row: one more than tiles
    /// </summary>
    public readonly int Stride;

    private readonly ST14HiveNavTile[] _tiles;
    private readonly ushort[] _blocked;
    private readonly ushort[] _opaque;
    private readonly ushort[] _breakable;
    private readonly float[] _toughness;

    /// <summary>
    /// What every corner costs, NaN until somebody asks: the fields ask for the same corners over and over
    /// </summary>
    private readonly float[] _costs;

    /// <summary>
    /// Goes up with every change
    /// </summary>
    public int Version { get; private set; }

    public ST14HiveNavGrid(EntityUid grid, Vector2i origin, int width, int height)
    {
        Grid = grid;
        Origin = origin;
        Width = width;
        Height = height;
        Stride = width + 1;
        _tiles = new ST14HiveNavTile[width * height];
        _blocked = new ushort[width * height];
        _opaque = new ushort[width * height];
        _breakable = new ushort[width * height];
        _toughness = new float[width * height];
        _costs = new float[Stride * (height + 1)];
        Array.Fill(_costs, float.NaN);
        Array.Fill(_tiles, ST14HiveNavTile.Empty);
    }

    #region Tiles

    private int Index(Vector2i tile)
    {
        var x = tile.X - Origin.X;
        var y = tile.Y - Origin.Y;
        return x < 0 || y < 0 || x >= Width || y >= Height ? -1 : y * Width + x;
    }

    public ST14HiveNavTile TileAt(Vector2i tile)
    {
        var index = Index(tile);
        return index < 0 ? ST14HiveNavTile.Empty : _tiles[index];
    }

    public bool Contains(Vector2i tile)
    {
        return Index(tile) >= 0;
    }

    public void SetFloor(Vector2i tile, bool floor)
    {
        var index = Index(tile);
        if (index < 0 || floor == ((_tiles[index] & ST14HiveNavTile.Empty) == 0))
            return;

        if (floor)
            _tiles[index] &= ~ST14HiveNavTile.Empty;
        else
            _tiles[index] |= ST14HiveNavTile.Empty;

        Changed(index);
    }

    /// <summary>
    /// Something solid came onto the tile, or left it
    /// </summary>
    public void Occupy(Vector2i tile, ST14HiveNavTile flags, float toughness, bool add)
    {
        var index = Index(tile);
        if (index < 0)
            return;

        Count(_blocked, index, flags, ST14HiveNavTile.Blocked, add);
        Count(_opaque, index, flags, ST14HiveNavTile.Opaque, add);
        Count(_breakable, index, flags, ST14HiveNavTile.Breakable, add);
        if ((flags & ST14HiveNavTile.Breakable) != 0)
            _toughness[index] = _breakable[index] == 0 ? 0f : MathF.Max(0f, _toughness[index] + (add ? toughness : -toughness));

        Changed(index);
    }

    /// <summary>
    /// The four corners of the tile cost something else now
    /// </summary>
    private void Changed(int index)
    {
        var node = index / Width * Stride + index % Width;
        _costs[node] = _costs[node + 1] = _costs[node + Stride] = _costs[node + Stride + 1] = float.NaN;
        Version++;
    }

    private void Count(ushort[] counts, int index, ST14HiveNavTile flags, ST14HiveNavTile flag, bool add)
    {
        if ((flags & flag) == 0)
            return;

        if (add)
            counts[index]++;
        else if (counts[index] > 0)
            counts[index]--;

        if (counts[index] > 0)
            _tiles[index] |= flag;
        else
            _tiles[index] &= ~flag;
    }

    public static Vector2i TileOf(Vector2 local)
    {
        return new Vector2i((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y));
    }

    #endregion

    #region Corners

    public int Node(int x, int y)
    {
        return x < 0 || y < 0 || x > Width || y > Height ? -1 : y * Stride + x;
    }

    /// <summary>
    /// The corner nearest to a point of the grid
    /// </summary>
    public int NodeAt(Vector2 local)
    {
        return Node((int) MathF.Round(local.X) - Origin.X, (int) MathF.Round(local.Y) - Origin.Y);
    }

    public Vector2 PositionOf(int node)
    {
        return new Vector2(node % Stride + Origin.X, node / Stride + Origin.Y);
    }

    /// <summary>
    /// What standing on a corner costs, negative when a bug does not fit. Walls that can be torn down cost the time it
    /// takes to chew through them
    /// </summary>
    public float CostOf(int node)
    {
        if (node < 0)
            return -1f;

        var cost = _costs[node];
        if (float.IsNaN(cost))
            _costs[node] = cost = Count(node);

        return cost;
    }

    private float Count(int node)
    {
        var x = node % Stride;
        var y = node / Stride;
        // the border of the grid has nothing behind it
        if (x == 0 || y == 0 || x >= Width || y >= Height)
            return -1f;

        var b = (y - 1) * Width + x - 1;
        var t = b + Width;
        var all = _tiles[b] | _tiles[b + 1] | _tiles[t] | _tiles[t + 1];
        if ((all & ~ST14HiveNavTile.Opaque) == 0)
            return 1f;

        if ((all & ST14HiveNavTile.Blocked) != 0)
            return -1f;

        var empty = Holes(_tiles[b]) + Holes(_tiles[b + 1]) + Holes(_tiles[t]) + Holes(_tiles[t + 1]);
        // a hole this wide swallows the bug, over a narrow trench it walks
        if (empty == 4)
            return -1f;

        return 1f + empty * 0.5f + _toughness[b] + _toughness[b + 1] + _toughness[t] + _toughness[t + 1];
    }

    private static int Holes(ST14HiveNavTile tile)
    {
        return (tile & ST14HiveNavTile.Empty) != 0 ? 1 : 0;
    }

    /// <summary>
    /// The nearest corner a bug can stand on, -1 when there is none around
    /// </summary>
    /// <param name="open">Only corners with nothing to tear down on them</param>
    public int NearestFree(Vector2 local, int range, bool open = false)
    {
        var cx = (int) MathF.Round(local.X) - Origin.X;
        var cy = (int) MathF.Round(local.Y) - Origin.Y;
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var radius = 0; radius <= range; radius++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                        continue;

                    var node = Node(cx + dx, cy + dy);
                    var cost = CostOf(node);
                    if (cost < 0f || open && cost > 3f)
                        continue;

                    var distance = (PositionOf(node) - local).LengthSquared();
                    if (distance >= bestDistance)
                        continue;

                    best = node;
                    bestDistance = distance;
                }
            }

            // the corner of a ring may be further than the side of the next one
            if (best >= 0 && radius * radius > bestDistance)
                break;
        }

        return best;
    }

    #endregion

    #region Lines

    /// <summary>
    /// Whether a body of the given half width gets from one point to the other in a straight line. Breakable things stop
    /// it too unless told otherwise
    /// </summary>
    public bool LineClear(Vector2 from, Vector2 to, float half = HalfBody, bool ignoreBreakable = false)
    {
        var stop = ignoreBreakable ? ST14HiveNavTile.Blocked : ST14HiveNavTile.Blocked | ST14HiveNavTile.Breakable;
        var delta = to - from;
        var steps = Math.Max(1, (int) MathF.Ceiling(delta.Length() / 0.25f));
        for (var i = 0; i <= steps; i++)
        {
            var point = from + delta * ((float) i / steps);
            var min = TileOf(point - new Vector2(half));
            var max = TileOf(point + new Vector2(half));
            var empty = true;
            for (var y = min.Y; y <= max.Y; y++)
            {
                for (var x = min.X; x <= max.X; x++)
                {
                    var tile = TileAt(new Vector2i(x, y));
                    if ((tile & stop) != 0)
                        return false;

                    empty &= (tile & ST14HiveNavTile.Empty) != 0;
                }
            }

            // over a trench it walks, into a pit it falls
            if (empty && half > 0.4f)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether one point is seen from the other. The tile of the target itself does not count, so a wall is seen too
    /// </summary>
    public bool Sees(Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var last = TileOf(to);
        var first = TileOf(from);
        var steps = Math.Max(1, (int) MathF.Ceiling(delta.Length() / 0.4f));
        for (var i = 1; i < steps; i++)
        {
            var tile = TileOf(from + delta * ((float) i / steps));
            if (tile != last && tile != first && (TileAt(tile) & ST14HiveNavTile.Opaque) != 0)
                return false;
        }

        return true;
    }

    #endregion
}
