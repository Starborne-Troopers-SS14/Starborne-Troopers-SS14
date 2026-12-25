using System.Linq;
using System.Numerics;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Trails of bug tracks. Every track decal has places where the tracks leave it; a trail is laid by joining the end of
/// one to the beginning of the next, choosing whichever leads best along the road it follows
/// </summary>
public sealed partial class ST14SectorGenerator
{
    /// <summary>
    /// Where tracks leave a decal, in pixels from its bottom left corner, and which way they head there, in degrees
    /// </summary>
    private readonly record struct TrackEnd(float X, float Y, float Angle);

    private static readonly (string Id, float Weight, TrackEnd[] Ends)[] Tracks =
    {
        ("_ST14FloorDecalFootprint1", 0.25f, [new(33, 35, 180), new(119, 15, -30), new(83, 70, 90), new(83, 5, -100)]),
        ("_ST14FloorDecalFootprint2", 0.55f, [new(38, 68, 160), new(98, 76, 85), new(104, 2, -87), new(115, 39, 10)]),
        ("_ST14FloorDecalFootprint3", 0.7f, [new(14, 34, 178), new(85, 76, 95), new(137, 29, 30), new(139, 4, -12)]),
        ("_ST14FloorDecalFootprint4", 0.7f, [new(18, 75, 165), new(137, 66, 55), new(137, 44, 25), new(33, 5, 185), new(104, 2, -87)]),
        ("_ST14FloorDecalFootprint5", 1f, [new(25, 70, 165), new(129, 8, -25)]),
        ("_ST14FloorDecalFootprint6", 0.9f, [new(29, 56, 150), new(38, 25, 192), new(122, 42, 8), new(125, 33, 12), new(116, 19, -60)]),
        ("_ST14FloorDecalFootprint7", 1f, [new(18, 39, 190), new(136, 28, -20)]),
        ("_ST14FloorDecalFootprint8", 0.8f, [new(57, 51, 165), new(47, 26, 212), new(90, 46, 5), new(106, 31, 0)]),
    };

    private const float PixelsPerTile = 32f;

    private void LayTrails()
    {
        for (var i = 0; i < _style.Trails && _roads.Count > 0; i++)
        {
            var road = Pick(_roads);
            var from = _random.Next(road.Count);
            LayTrail(road, from, Chance(0.5f) ? 1 : -1, _random.Next(3, 10));
        }
    }

    private void LayTrail(List<Vector2> road, int from, int step, int pieces)
    {
        var at = road[from];
        var next = road[Math.Clamp(from + step * 5, 0, road.Count - 1)];
        var heading = next - at;
        if (heading.LengthSquared() < 1f)
            return;

        var angle = MathF.Atan2(heading.Y, heading.X);
        for (var i = 0; i < pieces; i++)
        {
            // a little further along the road from where the trail has got to
            var near = 0;
            for (var j = 1; j < road.Count; j++)
            {
                if ((road[j] - at).LengthSquared() < (road[near] - at).LengthSquared())
                    near = j;
            }

            var goal = road[Math.Clamp(near + step * 7, 0, road.Count - 1)];
            if ((goal - at).LengthSquared() < 4f || JoinTrack(at, angle, goal) is not { } end)
                return;

            (at, angle) = end;
        }
    }

    /// <summary>
    /// Lays the track that leads on best from the end of the last one, null when none has room. Returns its own end
    /// </summary>
    private (Vector2 At, float Angle)? JoinTrack(Vector2 at, float angle, Vector2 goal)
    {
        var want = Vector2.Normalize(goal - at);
        var ways = new List<(float Score, string Id, Vector2 Corner, Vector2 End, float Angle)>();
        foreach (var (id, weight, ends) in Tracks)
        {
            foreach (var entry in ends)
            {
                if (MathF.Abs(Turn(entry.Angle * MathF.PI / 180f, angle + MathF.PI)) > 0.95f)
                    continue;

                var corner = at + Direction(angle) * 0.25f - new Vector2(entry.X, entry.Y) / PixelsPerTile;
                foreach (var exit in ends)
                {
                    if (exit == entry)
                        continue;

                    var end = corner + new Vector2(exit.X, exit.Y) / PixelsPerTile;
                    var way = end - at;
                    if (way.LengthSquared() < 1f)
                        continue;

                    var leads = Vector2.Dot(Vector2.Normalize(way), want) + 0.35f * Vector2.Dot(Direction(exit.Angle * MathF.PI / 180f), want);
                    ways.Add((leads + weight * Between(0f, 0.7f), id, corner, end, exit.Angle * MathF.PI / 180f));
                }
            }
        }

        foreach (var (score, id, corner, end, heading) in ways.OrderByDescending(w => w.Score).Take(10))
        {
            if (score < 0.2f)
                break;

            var mask = ST14SectorShapes.Get(id).Drawn;
            if (TryDecal(id, corner + new Vector2(mask.X + mask.Width / 2f, mask.Y + mask.Height / 2f) / PerTile, TrackLayer, 0))
                return (end, heading);
        }

        return null;
    }

    private static float Turn(float a, float b)
    {
        return MathF.IEEERemainder(a - b, MathF.Tau);
    }
}
