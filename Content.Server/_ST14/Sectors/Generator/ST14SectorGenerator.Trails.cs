using System.Linq;
using System.Numerics;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Footprints somebody left behind. Every decal of them has places where the steps leave it; a trail is laid by joining
/// the end of one to the beginning of the next, choosing whichever leads best along the road it follows and was not seen
/// just before. Footprints have no light and no shadow, so each is turned the way the trail goes
/// </summary>
public sealed partial class ST14SectorGenerator
{
    /// <summary>
    /// People hardly ever get here: a few short trails in the whole sector, never two of them in the same place
    /// </summary>
    private void LayTrails()
    {
        const float apart = 60f;

        for (var i = 0; i < _style.Trails && _roads.Count > 0; i++)
        {
            for (var tries = 0; tries < 30; tries++)
            {
                var road = Pick(_roads);
                var from = _random.Next(road.Count);
                if (_things[(int) Thing.Track].Nearest(road[from], apart) < apart)
                    continue;

                LayTrail(road, from, Chance(0.5f) ? 1 : -1, _random.Next(3, 7));
                break;
            }
        }
    }

    private void LayTrail(List<Vector2> road, int from, int step, int pieces)
    {
        // nobody walks in the very middle of a road
        var at = road[from] + new Vector2(Between(-1.8f, 1.8f), Between(-1.8f, 1.8f));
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
    /// Lays the footprints that lead on best from the end of the last ones, null when none have room. Returns their own end
    /// </summary>
    private (Vector2 At, float Angle)? JoinTrack(Vector2 at, float angle, Vector2 goal)
    {
        var want = Vector2.Normalize(goal - at);
        var ways = new List<(float Score, int Look, Vector2 Corner, Vector2 End, float Angle)>();
        for (var i = 0; i < Tracks.Looks.Length; i++)
        {
            var look = Tracks.Looks[i];
            var fresh = Freshness(Tracks, look, at);
            if (fresh < 0f)
                continue;

            foreach (var entry in TrackEnds[i])
            {
                if (MathF.Abs(Turn(entry.Angle, angle + MathF.PI)) > 0.7f)
                    continue;

                var corner = at + Direction(angle) * 0.25f - entry.At;
                foreach (var exit in TrackEnds[i])
                {
                    if (exit == entry)
                        continue;

                    var end = corner + exit.At;
                    var way = end - at;
                    if (way.LengthSquared() < 1f)
                        continue;

                    var leads = Vector2.Dot(Vector2.Normalize(way), want) + 0.35f * Vector2.Dot(Direction(exit.Angle), want);
                    ways.Add((leads + 0.5f * fresh + TrackWeights[i] * Between(0f, 0.6f), i, corner, end, exit.Angle));
                }
            }
        }

        foreach (var (score, i, corner, end, heading) in ways.OrderByDescending(w => w.Score).Take(12))
        {
            if (score < 0.3f)
                break;

            var mask = Tracks.Looks[i].Mask;
            if (LayLook(Tracks, Tracks.Looks[i], corner + new Vector2(mask.X + mask.Width / 2f, mask.Y + mask.Height / 2f) / PerTile, 0) != null)
                return (end, heading);
        }

        return null;
    }

    private static float Turn(float a, float b)
    {
        return MathF.IEEERemainder(a - b, MathF.Tau);
    }
}
