using System.Numerics;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The way to one place from everywhere around it: every corner knows how far the goal is, a bug just walks downhill.
/// One field serves the whole pack
/// </summary>
public sealed class ST14HiveFlowField
{
    private static readonly (int X, int Y)[] Steps =
    {
        (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1),
    };

    private const float Diagonal = 1.41421f;

    public readonly ST14HiveNavGrid Nav;

    /// <summary>
    /// The version of the grid the field was built on
    /// </summary>
    public readonly int Version;

    /// <summary>
    /// Corners looked at while it was built, for the measurements
    /// </summary>
    public int Visited { get; private set; }

    private readonly int _x;
    private readonly int _y;
    private readonly int _width;
    private readonly int _height;
    private readonly float[] _distance;

    private ST14HiveFlowField(ST14HiveNavGrid nav, int x, int y, int width, int height)
    {
        Nav = nav;
        Version = nav.Version;
        _x = x;
        _y = y;
        _width = width;
        _height = height;
        _distance = new float[width * height];
        Array.Fill(_distance, float.PositiveInfinity);
    }

    /// <summary>
    /// Builds the field over a rectangle of corners
    /// </summary>
    /// <param name="nav">The walking grid</param>
    /// <param name="goals">Corners the distance is counted from</param>
    /// <param name="radius">Half of the side of the rectangle round the first goal, the whole grid when negative</param>
    /// <param name="allowed">Corners the field keeps to, null for all of them</param>
    /// <param name="danger">Extra cost of a corner, null for none</param>
    public static ST14HiveFlowField Build(
        ST14HiveNavGrid nav,
        List<int> goals,
        int radius,
        Func<int, bool>? allowed = null,
        Func<int, float>? danger = null)
    {
        var field = radius < 0 || goals.Count == 0
            ? new ST14HiveFlowField(nav, 0, 0, nav.Stride, nav.Height + 1)
            : Around(nav, goals[0], radius);

        field.Fill(goals, allowed, danger);
        return field;
    }

    private static ST14HiveFlowField Around(ST14HiveNavGrid nav, int node, int radius)
    {
        var cx = node % nav.Stride;
        var cy = node / nav.Stride;
        var x0 = Math.Max(0, cx - radius);
        var y0 = Math.Max(0, cy - radius);
        var x1 = Math.Min(nav.Width, cx + radius);
        var y1 = Math.Min(nav.Height, cy + radius);
        return new ST14HiveFlowField(nav, x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    private int Local(int node)
    {
        if (node < 0)
            return -1;

        var x = node % Nav.Stride - _x;
        var y = node / Nav.Stride - _y;
        return x < 0 || y < 0 || x >= _width || y >= _height ? -1 : y * _width + x;
    }

    private void Fill(List<int> goals, Func<int, bool>? allowed, Func<int, float>? danger)
    {
        var queue = new PriorityQueue<int, float>();
        foreach (var goal in goals)
        {
            var local = Local(goal);
            if (local < 0)
                continue;

            _distance[local] = 0f;
            queue.Enqueue(goal, 0f);
        }

        while (queue.TryDequeue(out var node, out var distance))
        {
            if (distance > _distance[Local(node)])
                continue;

            Visited++;
            var x = node % Nav.Stride;
            var y = node / Nav.Stride;

            // the way is walked from the next corner to this one, so this one is what the step costs
            var enter = MathF.Max(1f, Nav.CostOf(node)) + (danger?.Invoke(node) ?? 0f);
            foreach (var (dx, dy) in Steps)
            {
                var next = Nav.Node(x + dx, y + dy);
                var local = Local(next);
                if (local < 0 || allowed != null && !allowed(next) || Nav.CostOf(next) < 0f)
                    continue;

                var total = distance + enter;
                if (dx != 0 && dy != 0)
                {
                    // no cutting corners: the body would not fit between
                    if (Nav.CostOf(Nav.Node(x + dx, y)) < 0f || Nav.CostOf(Nav.Node(x, y + dy)) < 0f)
                        continue;

                    total = distance + enter * Diagonal;
                }

                if (total >= _distance[local])
                    continue;

                _distance[local] = total;
                queue.Enqueue(next, total);
            }
        }
    }

    /// <summary>
    /// How far the goal is from a corner, infinity when there is no way
    /// </summary>
    public float DistanceAt(int node)
    {
        var local = Local(node);
        return local < 0 ? float.PositiveInfinity : _distance[local];
    }

    /// <summary>
    /// How far the goal is from a point, infinity when there is no way
    /// </summary>
    public float DistanceFrom(Vector2 position)
    {
        return DistanceAt(Entry(position));
    }

    /// <summary>
    /// The corner a body at this point joins the field at
    /// </summary>
    private int Entry(Vector2 position)
    {
        var best = -1;
        var bestDistance = float.PositiveInfinity;
        var fx = (int) MathF.Floor(position.X) - Nav.Origin.X;
        var fy = (int) MathF.Floor(position.Y) - Nav.Origin.Y;
        for (var dy = 0; dy <= 1; dy++)
        {
            for (var dx = 0; dx <= 1; dx++)
            {
                var node = Nav.Node(fx + dx, fy + dy);
                var distance = DistanceAt(node);
                if (float.IsPositiveInfinity(distance))
                    continue;

                distance += (Nav.PositionOf(node) - position).Length();
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = node;
            }
        }

        if (best >= 0)
            return best;

        // pushed against a wall: the nearest corner that has a way
        var free = Nav.NearestFree(position, 3);
        return float.IsPositiveInfinity(DistanceAt(free)) ? -1 : free;
    }

    /// <summary>
    /// The point to walk to from here, a few corners ahead as long as the line to it is free.
    /// False when there is no way or the body is there already
    /// </summary>
    public bool TryNext(Vector2 position, out Vector2 next, int ahead = 5)
    {
        next = position;
        var node = Entry(position);
        if (node < 0)
            return false;

        for (var i = 0; i < ahead; i++)
        {
            var step = Downhill(node);
            if (step < 0)
                break;

            if (i > 0 && !Nav.LineClear(position, Nav.PositionOf(step), ignoreBreakable: true))
                break;

            node = step;
        }

        next = Nav.PositionOf(node);
        return (next - position).LengthSquared() > 0.01f;
    }

    private int Downhill(int node)
    {
        var best = -1;
        var bestDistance = DistanceAt(node);
        var x = node % Nav.Stride;
        var y = node / Nav.Stride;
        foreach (var (dx, dy) in Steps)
        {
            var next = Nav.Node(x + dx, y + dy);
            var distance = DistanceAt(next);
            if (distance >= bestDistance)
                continue;

            if (dx != 0 && dy != 0 &&
                (Nav.CostOf(Nav.Node(x + dx, y)) < 0f || Nav.CostOf(Nav.Node(x, y + dy)) < 0f))
                continue;

            best = next;
            bestDistance = distance;
        }

        return best;
    }
}
