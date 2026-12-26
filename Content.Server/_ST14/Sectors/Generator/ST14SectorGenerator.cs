using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Maths;
using Robust.Shared.Noise;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Lays out the ground of a sector the way a mapper does it by hand: bluffs with their sheer face to the south and low
/// ridges closing them from the north, rocks with bare stone and rubble around them, dunes, cracked flats, patches of
/// grass and, once in a while, somebody's footprints. It knows nothing of the engine: it returns a list of what to put
/// where, the same one for the same seed.
///
/// The order matters. First comes what the battle needs and nothing may stand on: the strips where either side may land,
/// the resource points, the roads between them. Cliffs go into what is left. Then the ground is divided into stretches
/// that each have a face of their own, dried up rivers find their way between the cliffs and rocks come until there is
/// cover everywhere. Last the small things, laid side by side by their real outline: how much there is of each, what lies
/// against what and how far a drawing keeps from its like is read off a map laid by hand
/// </summary>
public sealed partial class ST14SectorGenerator
{
    private const int Size = ST14SectorGeometry.Size;
    private const int PerTile = ST14SectorCanvas.PerTile;

    /// <summary>
    /// Layouts of cliffs tried for one sector, the most even one is kept
    /// </summary>
    private const int Attempts = 6;

    /// <summary>
    /// The ways of two opposite sides differing by less than this share count as even
    /// </summary>
    private const float EvenEnough = 0.06f;

    /// <summary>
    /// Tiles along the storm that nothing solid stands on: whoever crosses from the next sector comes out there
    /// </summary>
    public const int CalmStrip = 3;

    private readonly ST14SectorStylePrototype _style;
    private readonly System.Random _random;
    private readonly ST14SectorCanvas _canvas = new();
    private readonly ST14SectorPlan _plan;
    private readonly FastNoiseLite _noise;

    private ST14SectorGenerator(ST14SectorStylePrototype style, int seed, int attempt)
    {
        _style = style;
        _random = new System.Random(unchecked(seed * 397 + attempt * 7919));
        _noise = new FastNoiseLite(_random.Next());
        _noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        _noise.SetFrequency(1f);
        _plan = new ST14SectorPlan { Seed = seed, Style = style.ID };
    }

    /// <summary>
    /// The ground of one sector
    /// </summary>
    public static ST14SectorPlan Generate(ST14SectorStylePrototype style, int seed)
    {
        if (style.Points.Count == 0)
            throw new ArgumentException($"The style {style.ID} has no resource points, a sector needs at least one to be taken");

        ST14SectorGenerator? best = null;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var ground = new ST14SectorGenerator(style, seed, attempt);
            ground.LayOut();
            ground.PlaceCliffs();
            ground.Measure();

            if (best == null || ground.Flaws < best.Flaws)
                best = ground;

            if (best.Flaws <= EvenEnough)
                break;
        }

        best!.OpenCaves();
        best.DivideGround();
        best.RunRivers();
        best.PlaceRocks();
        best.OpenPockets();
        best.MeasureCover();
        best.Decorate();
        return best._plan;
    }

    /// <summary>
    /// How uneven the layout is, and worse than any uneven one when a part of it is cut off
    /// </summary>
    private float Flaws => _plan.Unevenness + (_plan.CutOff > 0 ? 1f + _plan.CutOff / 1000f : 0f);

    #region Layout

    /// <summary>
    /// Tiles no cliff may stand on: the landing strips, the points, the roads, the rim of the sector
    /// </summary>
    private readonly bool[] _noCliff = new bool[Size * Size];

    /// <summary>
    /// The middle lines of the roads, a point about every tile. The footprints follow them
    /// </summary>
    private readonly List<List<Vector2>> _roads = new();

    private void LayOut()
    {
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var inset = ST14SectorLayout.EdgeDepth(x, y) - ST14SectorLayout.StormDepth;
                if (inset < CalmStrip)
                    _canvas.PaintTile(x, y, inset < 0 ? ST14Ground.Outside : ST14Ground.Open);

                _noCliff[y * Size + x] = NearSide(x + 0.5f, y + 0.5f);
            }
        }

        // either side may come from any edge
        for (var edge = 0; edge < 6; edge++)
        {
            foreach (var marker in ST14SectorLayout.Markers)
            {
                var at = ST14SectorLayout.AlongEdge(edge, marker.Inset, marker.Along);
                _canvas.PaintDisc(at.X, at.Y, marker.Room, ST14Ground.Open);
                KeepCliffsOff(at, marker.Room + 2.5f);
            }
        }

        PlacePoints();
        DrawRoads();
    }

    /// <summary>
    /// Along every edge there is a strip of even ground to land on; only the corners of the hexagon, past the ends of
    /// the strips, may have cliffs nearer to the storm
    /// </summary>
    private static bool NearSide(float x, float y)
    {
        const float strip = 20f;
        const float corner = 9f;
        const float stripHalf = 66f;

        var offset = new Vector2(x, y) - ST14SectorGeometry.Center;
        for (var edge = 0; edge < 6; edge++)
        {
            var normal = ST14SectorGeometry.EdgeNormal(edge);
            var inset = ST14SectorGeometry.Apothem - ST14SectorLayout.StormDepth - Vector2.Dot(offset, normal);
            if (inset < corner)
                return true;

            var along = Vector2.Dot(offset, new Vector2(-normal.Y, normal.X));
            if (inset < strip && MathF.Abs(along) < stripHalf)
                return true;
        }

        return false;
    }

    private void KeepCliffsOff(Vector2 at, float radius)
    {
        for (var y = (int) MathF.Floor(at.Y - radius); y <= at.Y + radius; y++)
        {
            for (var x = (int) MathF.Floor(at.X - radius); x <= at.X + radius; x++)
            {
                if ((uint) x < Size && (uint) y < Size && (new Vector2(x + 0.5f, y + 0.5f) - at).LengthSquared() <= radius * radius)
                    _noCliff[y * Size + x] = true;
            }
        }
    }

    /// <summary>
    /// One point near the middle, the others around it. They stand towards the corners of the hexagon, so both of two
    /// opposite edges are as far from them, whichever pair the sides get
    /// </summary>
    private void PlacePoints()
    {
        var turn = MathF.PI / 6f + (_random.Next(2) == 0 ? 0f : MathF.PI / 3f);
        var around = _style.Points.Count - 1;
        for (var i = 0; i < _style.Points.Count; i++)
        {
            Vector2 at;
            if (i == 0)
            {
                at = ST14SectorGeometry.Center + Direction(Between(0f, MathF.Tau)) * Between(0f, 6f);
            }
            else
            {
                var angle = turn + MathF.Tau * (i - 1) / around + Between(-0.05f, 0.05f);
                at = ST14SectorGeometry.Center + Direction(angle) * (_style.PointDistance + Between(-3f, 3f));
            }

            var tile = ST14SectorLayout.Tile(at);
            var middle = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
            _plan.Points.Add(tile);
            _plan.Entities.Add(new ST14PlannedEntity(_style.Points[i], tile));

            _canvas.PaintDisc(middle.X, middle.Y, 5.5f, ST14Ground.Open);
            _canvas.PaintDisc(middle.X, middle.Y, 2.2f, ST14Ground.Bare);
            KeepCliffsOff(middle, 10f);
        }
    }

    /// <summary>
    /// Winding roads from every edge to the points and from point to point. No cliff closes them
    /// </summary>
    private void DrawRoads()
    {
        var points = _plan.Points.Select(p => new Vector2(p.X + 0.5f, p.Y + 0.5f)).ToList();
        for (var edge = 0; edge < 6; edge++)
        {
            // every edge has a road from about its middle, half of them a second one from an end
            var from = ST14SectorLayout.AlongEdge(edge, 14f, Between(-20f, 20f));
            var near = points.OrderBy(p => (p - from).LengthSquared()).Take(2).ToList();
            DrawRoad(from, near[0], Between(3.2f, 4.6f));
            if (Chance(0.5f))
                DrawRoad(ST14SectorLayout.AlongEdge(edge, 14f, (Chance(0.5f) ? 1f : -1f) * Between(34f, 56f)), near[^1], Between(3.2f, 4.2f));
        }

        for (var i = 1; i < points.Count; i++)
        {
            DrawRoad(points[i], points[0], Between(3.2f, 4.6f));
            if (points.Count > 3)
                DrawRoad(points[i], points[i % (points.Count - 1) + 1], Between(3f, 4f));
        }
    }

    private void DrawRoad(Vector2 from, Vector2 to, float halfWidth)
    {
        var along = to - from;
        var length = along.Length();
        if (length < 1f)
            return;

        var across = new Vector2(-along.Y, along.X) / length;
        var sway = MathF.Min(length * 0.13f, 10f);
        var bend = Between(-1f, 1f);
        var wave = Between(-1f, 1f);
        var waves = _random.Next(2, 4);
        var road = new List<Vector2>();
        for (var i = 0; i <= (int) length; i++)
        {
            var t = i / length;
            var off = sway * (bend * MathF.Sin(MathF.PI * t) + wave * 0.6f * MathF.Sin(MathF.PI * waves * t));
            var at = from + along * t + across * off;
            road.Add(at);
            KeepCliffsOff(at, halfWidth);
        }

        _roads.Add(road);
    }

    #endregion

    #region Chance

    private float Between(float min, float max)
    {
        return min + (max - min) * _random.NextSingle();
    }

    private bool Chance(float chance)
    {
        return _random.NextSingle() < chance;
    }

    private T Pick<T>(IReadOnlyList<T> list)
    {
        return list[_random.Next(list.Count)];
    }

    /// <summary>
    /// An index of <paramref name="weights"/>, the heavier the likelier
    /// </summary>
    private int PickWeighted(ReadOnlySpan<float> weights)
    {
        var sum = 0f;
        foreach (var weight in weights)
        {
            sum += MathF.Max(0f, weight);
        }

        var at = _random.NextSingle() * sum;
        for (var i = 0; i < weights.Length; i++)
        {
            at -= MathF.Max(0f, weights[i]);
            if (at < 0f)
                return i;
        }

        return weights.Length - 1;
    }

    private void Shuffle<T>(IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static Vector2 Direction(float angle)
    {
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    }

    /// <summary>
    /// Slow noise from 0 to 1. Every channel is a field of its own
    /// </summary>
    private float Field(float x, float y, float size, int channel)
    {
        return 0.5f + 0.5f * _noise.GetNoise(x / size + channel * 137.31f, y / size - channel * 71.17f);
    }

    #endregion
}
