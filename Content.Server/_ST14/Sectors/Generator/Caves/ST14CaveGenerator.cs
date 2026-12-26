using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Maths;
using Robust.Shared.Noise;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Digs the caves under the mountains of a sector: halls and passages cut out of solid rock, the den of a queen at the far
/// end. Like the generator of the surface it knows nothing of the engine and makes the same caves for the same seed.
///
/// The art knows one way to draw a cave: black rock seen from above, its walls hanging down towards the viewer. So a cave
/// is first a map of what is rock and what is open. From that map alone follows which piece of wall stands where, by the
/// rules read off the maps the artist drew with the same pieces: they come out the same to the pixel
/// </summary>
public sealed partial class ST14CaveGenerator
{
    private const int Size = ST14SectorGeometry.Size;

    /// <summary>
    /// Layouts tried for one cave before a simpler one is taken
    /// </summary>
    private const int Attempts = 90;

    /// <summary>
    /// Caves that came out sound to choose the best of
    /// </summary>
    private const int Choice = 10;

    /// <summary>
    /// Tiles of rock left between a cave and the storm, and between two caves
    /// </summary>
    internal const int Margin = 5;

    private readonly int _seed;

    /// <summary>
    /// How high the walls are drawn, in tiles. The same in all the caves of a sector: the tunnels between them go on with it
    /// </summary>
    private readonly int _wall;

    /// <summary>
    /// Tiles that belong to a cave dug already with the rock around it, or lie under an arch
    /// </summary>
    private readonly bool[] _taken = new bool[Size * Size];

    /// <summary>
    /// The level under the ground, one for all the caves of the sector
    /// </summary>
    private readonly ST14SectorCanvas _canvas = new();

    private System.Random _random;
    private readonly FastNoiseLite _noise;

    /// <summary>
    /// The ground under a sector, solid rock as yet
    /// </summary>
    public ST14CaveGenerator(int seed)
    {
        _seed = seed;
        _random = new System.Random(seed);
        _wall = Chance(0.35f) ? 3 : 4;
        _noise = new FastNoiseLite(seed);
        _noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        _noise.SetFrequency(1f);
    }

    /// <summary>
    /// The caves behind all of these arches, by the tiles they stand on. Two arches near each other lead into the same
    /// cave. One with no room for a cave under it gets none
    /// </summary>
    public static List<ST14CavePlan> Generate(IReadOnlyCollection<Vector2i> entrances, int seed)
    {
        var ground = new ST14CaveGenerator(seed);

        // nobody digs through the way in of another cave
        foreach (var entrance in entrances)
        {
            ground.Reserve(entrance, true);
        }

        var plans = new List<ST14CavePlan>();
        var left = entrances.ToList();
        while (left.Count > 0)
        {
            var entrance = left[0];
            left.RemoveAt(0);
            ground.Reserve(entrance, false);
            if ((ground.DigWithOneOf(left, entrance) ?? ground.Dig(entrance)) is { } plan)
                plans.Add(plan);
        }

        return plans;
    }

    /// <summary>
    /// The cave behind an arch with the nearest of the others that stands right for its second way in. That one is gone
    /// from the list then
    /// </summary>
    private ST14CavePlan? DigWithOneOf(List<Vector2i> others, Vector2i entrance)
    {
        foreach (var other in others.Where(e => Joins(entrance, e)).OrderBy(e => (e - entrance).LengthSquared).ToList())
        {
            Reserve(other, false);
            if (Dig(entrance, other) is { } plan)
            {
                others.Remove(other);
                return plan;
            }

            Reserve(other, true);
        }

        return null;
    }

    /// <summary>
    /// Whether two arches stand right to be the two ways into one cave: not side by side and not a day's walk apart
    /// </summary>
    public static bool Joins(Vector2i a, Vector2i b)
    {
        const float near = 17f;
        const float far = 46f;
        var way = ((Vector2) (a - b)).Length();
        return way is >= near and <= far;
    }

    /// <summary>
    /// Keeps the ground around an arch for the cave behind it: the way in with rock enough on all sides
    /// </summary>
    private void Reserve(Vector2i entrance, bool taken)
    {
        Take(entrance.X - 4, entrance.Y - 4, entrance.X + 7, entrance.Y + 10, taken);
    }

    private void Take(int left, int bottom, int right, int top, bool taken = true)
    {
        for (var y = Math.Max(0, bottom); y <= Math.Min(Size - 1, top); y++)
        {
            for (var x = Math.Max(0, left); x <= Math.Min(Size - 1, right); x++)
            {
                _taken[y * Size + x] = taken;
            }
        }
    }

    /// <summary>
    /// The cave behind an arch or two, null when there is no room for one. Digs until enough came out to choose from, and
    /// furnishes the best of them. It depends on the seed and the arches alone, and on the caves dug before
    /// </summary>
    public ST14CavePlan? Dig(params Vector2i[] entrances)
    {
        foreach (var entrance in entrances)
        {
            for (var x = entrance.X; x < entrance.X + 4; x++)
            {
                if (!MayDig(x, entrance.Y) || !MayDig(x, entrance.Y + 2))
                    return null;
            }
        }

        _random = new System.Random(unchecked(_seed * 7919 + entrances[0].X * 521 + entrances[0].Y));
        var breaks = Chance(ChasmChance);
        Hollow? best = null;
        var score = float.MinValue;
        var found = 0;
        for (var attempt = 0; attempt < Attempts && found < Choice; attempt++)
        {
            // the first tries go for a whole warren, the last ones are content with a den
            var rooms = Math.Max(3, _random.Next(6, 9) - attempt / 8);
            var pit = new Hollow(entrances, _wall);
            if (!LayOut(pit, rooms) || !Carve(pit, breaks) || !Settle(pit))
                continue;

            found++;
            var worth = Worth(pit);
            if (worth <= score)
                continue;

            score = worth;
            best = pit;
        }

        if (best == null)
            return null;

        var plan = new ST14CavePlan
        {
            Entrances = entrances,
            Wall = _wall,
            Queen = best.Queen,
            Brain = best.Brain,
            WayToQueen = best.WayToQueen,
            Room = best.Way.Count(float.IsFinite),
        };

        plan.Larvae.AddRange(best.Larvae);
        LayFloors(best, plan);
        RaiseWalls(best, plan);
        LayChasm(best, plan);
        RaiseLedges(best, plan);
        Furnish(best, plan);
        Claim(best);
        return plan;
    }

    /// <summary>
    /// How good a cave came out: room enough to fight in but not to get lost in, rather round than long, with blocks of
    /// rock or a chasm to go round and the queen neither at the door nor at the end of the world
    /// </summary>
    private static float Worth(Hollow pit)
    {
        var (left, right, bottom, top) = (Hollow.Width, 0, Hollow.Height, 0);
        var room = 0;
        for (var i = 0; i < pit.Way.Length; i++)
        {
            if (!float.IsFinite(pit.Way[i]))
                continue;

            room++;
            var (x, y) = (i % Hollow.Width, i / Hollow.Width);
            (left, right, bottom, top) = (Math.Min(left, x), Math.Max(right, x), Math.Min(bottom, y), Math.Max(top, y));
        }

        float width = right - left + 1;
        float height = top - bottom + 1;
        return -MathF.Max(0f, MathF.Abs(room - 950f) - 200f) / 150f
               - MathF.Max(0f, MathF.Max(width / height, height / width) - 1.25f) * 2.5f
               - MathF.Max(0f, MathF.Abs(pit.WayToQueen - 60f) - 15f) / 12f
               + 0.9f * MathF.Min(4f, Islands(pit) + (pit.Broken != null ? 1 : 0))
               + room / (width * height) * 3f;
    }

    /// <summary>
    /// Blocks of rock one can walk round
    /// </summary>
    private static int Islands(Hollow pit)
    {
        var seen = (bool[]) pit.Open.Clone();
        var count = -1; // the rock around the cave is one of them
        var queue = new Queue<int>();
        for (var i = 0; i < seen.Length; i++)
        {
            if (seen[i])
                continue;

            count++;
            seen[i] = true;
            queue.Enqueue(i);
            while (queue.TryDequeue(out var at))
            {
                foreach (var (dx, dy) in Around)
                {
                    var (x, y) = (at % Hollow.Width + dx, at / Hollow.Width + dy);
                    if ((uint) x >= Hollow.Width || (uint) y >= Hollow.Height || seen[Hollow.At(x, y)])
                        continue;

                    seen[Hollow.At(x, y)] = true;
                    queue.Enqueue(Hollow.At(x, y));
                }
            }
        }

        return count;
    }

    /// <summary>
    /// The cave and the rock around it belong to it from now on
    /// </summary>
    private void Claim(Hollow pit)
    {
        for (var i = 0; i < Hollow.Width * Hollow.Height; i++)
        {
            if (!pit.Open[i])
                continue;

            var tile = pit.Tile(i);
            Take(tile.X - Margin, tile.Y - Margin, tile.X + Margin, tile.Y + Margin);
        }
    }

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
    /// Slow noise from -1 to 1. Every channel is a field of its own
    /// </summary>
    private float Noise(float x, float y, float size, int channel)
    {
        return _noise.GetNoise(x / size + channel * 137.31f, y / size - channel * 71.17f);
    }

    #endregion
}
