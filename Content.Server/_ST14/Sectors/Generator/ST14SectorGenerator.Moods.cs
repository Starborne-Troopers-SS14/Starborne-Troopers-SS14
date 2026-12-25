using System.Numerics;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// The stretches a sector is made of. The same mixture of everything from one storm to the other looks like noise, so
/// the ground is divided into stretches with a face of their own: a field of drifts, a dried up pan, green ground, bare
/// rock, dry grass. How much of the sector each gets follows from the numbers of the style
/// </summary>
public sealed partial class ST14SectorGenerator
{
    private enum Mood : byte
    {
        /// <summary>
        /// Some of everything, the way of the style as a whole
        /// </summary>
        Mixed,
        Drifts,
        Pan,
        Green,
        Stony,
        Steppe,
    }

    private const int Moods = 6;

    /// <summary>
    /// How many groups of a thing there are on each stretch against the style as a whole. What is dark and catches the
    /// eye keeps to the stretches it belongs to, or the whole sector is speckled with it
    /// </summary>
    private static readonly Dictionary<Thing, float[]> MoodOf = new()
    {
        //                 Mixed Drifts Pan  Green Stony Steppe
        [Thing.Dune] = [1f, 3f, 0.2f, 0.4f, 0.2f, 0.6f],
        [Thing.Crack] = [1f, 0.1f, 3.4f, 0.2f, 0.5f, 0.4f],
        [Thing.Slab] = [0.9f, 0.1f, 0.45f, 0.3f, 2.4f, 0.15f],
        [Thing.Flat] = [1f, 0.4f, 0.6f, 0.7f, 1.6f, 0.5f],
        [Thing.Stone] = [1f, 0.5f, 1f, 0.7f, 1.4f, 0.6f],
        [Thing.Patch] = [0.8f, 0.1f, 0.2f, 4f, 0.1f, 0.6f],
        [Thing.Mound] = [1f, 0.3f, 0.3f, 1.8f, 0.4f, 2.4f],
        [Thing.Tuft] = [0.8f, 0.3f, 0.8f, 1.6f, 0.4f, 4f],
        [Thing.Reed] = [1f, 0.3f, 0.6f, 1.6f, 0.3f, 2.4f],
        [Thing.Fern] = [1f, 0.4f, 0.2f, 1.6f, 0.4f, 0.8f],
        [Thing.SmallFern] = [1f, 0.4f, 0.5f, 1.4f, 0.4f, 1.1f],
        [Thing.Bush] = [1f, 0.3f, 0.2f, 1.6f, 0.2f, 1.2f],
        [Thing.Cactus] = [1f, 0.8f, 0.3f, 1.7f, 0.3f, 1.6f],
        [Thing.Rock] = [0.8f, 0.3f, 0.3f, 0.7f, 3.2f, 0.5f],
    };

    /// <summary>
    /// What lies between the groups on each stretch. Mostly what hardly stands out from the sand: drifts, cracks, a tuft
    /// </summary>
    private static readonly (Kind Kind, float Room, float[] Often)[] Fillers =
    {
        //                 Mixed Drifts Pan  Green Stony Steppe
        (Dunes, 1.1f, [4.6f, 9f, 3f, 1.2f, 2.4f, 1.8f]),
        (Cracks, 1.4f, [1.7f, 0.15f, 2.6f, 0.3f, 1.4f, 0.5f]),
        (Slabs, 2f, [0f, 0f, 0f, 0f, 0.1f, 0f]),
        (Flats, 0.9f, [0.15f, 0.05f, 0.15f, 0.1f, 0.4f, 0.05f]),
        (Stones, 0f, [1.6f, 0.7f, 1.8f, 0.8f, 4f, 0.8f]),
        (Patches, 1.4f, [0.15f, 0.03f, 0f, 1.6f, 0f, 0.25f]),
        (Mounds, 0.6f, [0.6f, 0.15f, 0.4f, 1.8f, 0.2f, 2.2f]),
        (Tufts, 0f, [1f, 0.5f, 1f, 2.2f, 0.5f, 3.4f]),
        (Reeds, 0f, [0.8f, 0.3f, 1.1f, 1.8f, 0.3f, 2.8f]),
        (SmallFerns, 0f, [0.12f, 0.04f, 0.08f, 0.5f, 0.03f, 0.25f]),
    };

    /// <summary>
    /// The shares are kept for every other tile
    /// </summary>
    private const int MoodStep = 2;
    private const int MoodSide = Size / MoodStep;

    private readonly float[] _moods = new float[MoodSide * MoodSide * Moods];

    /// <summary>
    /// Divides the sector: a middle for every stretch on a loose grid, each spot belongs to the middle nearest to it with
    /// the ways bent by slow noise, so the borders wind, and over a few tiles one stretch turns into the next
    /// </summary>
    private void DivideGround()
    {
        const float bend = 9f;
        const float border = 5f;

        var size = MathF.Max(16f, _style.Stretch);
        var middles = new List<(Vector2 At, Mood Mood)>();
        for (var row = 0; row * size * 0.87f < Size + size; row++)
        {
            for (var column = 0; column * size < Size + size; column++)
            {
                var at = new Vector2((column + (row % 2) * 0.5f) * size, row * size * 0.87f);
                middles.Add((at + new Vector2(Between(-0.3f, 0.3f), Between(-0.3f, 0.3f)) * size, Mood.Mixed));
            }
        }

        ReadOnlySpan<float> wanted =
        [
            1.1f,
            MathF.Pow(_style.Dunes, 1.5f),
            MathF.Pow(_style.Cracks, 1.5f) * 0.55f,
            MathF.Pow(_style.Grass, 1.3f) * 0.9f,
            MathF.Pow(_style.Scree, 1.5f) * 0.9f,
            _style.Reeds * 0.7f,
        ];

        var order = new List<int>();
        for (var i = 0; i < middles.Count; i++)
        {
            order.Add(i);
        }

        Shuffle(order);
        var given = new bool[middles.Count];
        Span<float> chances = stackalloc float[Moods];
        foreach (var i in order)
        {
            wanted.CopyTo(chances);
            for (var j = 0; j < middles.Count; j++)
            {
                // two of a kind side by side would be one large one
                if (given[j] && (middles[j].At - middles[i].At).Length() < size * 1.4f)
                    chances[(int) middles[j].Mood] *= 0.3f;
            }

            middles[i] = (middles[i].At, (Mood) PickWeighted(chances));
            given[i] = true;

            var tile = ST14SectorLayout.Tile(middles[i].At);
            if (ST14SectorLayout.EdgeDepth(tile.X, tile.Y) > ST14SectorLayout.StormDepth)
                _plan.Stretches.Add((tile, middles[i].Mood.ToString()));
        }

        for (var y = 0; y < MoodSide; y++)
        {
            for (var x = 0; x < MoodSide; x++)
            {
                var at = new Vector2(x + 0.5f, y + 0.5f) * MoodStep;
                at += new Vector2(Field(at.X, at.Y, 24f, 7) - 0.5f, Field(at.X, at.Y, 24f, 8) - 0.5f) * 2f * bend;

                var nearest = float.MaxValue;
                foreach (var (middle, _) in middles)
                {
                    nearest = MathF.Min(nearest, (middle - at).Length());
                }

                var shares = _moods.AsSpan((y * MoodSide + x) * Moods, Moods);
                var sum = 0f;
                foreach (var (middle, mood) in middles)
                {
                    var share = 1f - ((middle - at).Length() - nearest) / border;
                    if (share <= 0f)
                        continue;

                    shares[(int) mood] += share;
                    sum += share;
                }

                foreach (ref var share in shares)
                {
                    share /= sum;
                }
            }
        }
    }

    /// <summary>
    /// How much a spot belongs to a stretch of some kind, 0 to 1
    /// </summary>
    private float Share(Mood mood, Vector2 at)
    {
        return _moods[MoodIndex(at) + (int) mood];
    }

    /// <summary>
    /// How much of a thing belongs to a spot, 1 is as much as the style has on the average
    /// </summary>
    private float Suits(Thing thing, Vector2 at)
    {
        return Suits(MoodOf[thing], at);
    }

    private float Suits(float[] table, Vector2 at)
    {
        var index = MoodIndex(at);
        var suits = 0f;
        for (var i = 0; i < Moods; i++)
        {
            suits += _moods[index + i] * table[i];
        }

        return suits;
    }

    private static int MoodIndex(Vector2 at)
    {
        var x = Math.Clamp((int) at.X / MoodStep, 0, MoodSide - 1);
        var y = Math.Clamp((int) at.Y / MoodStep, 0, MoodSide - 1);
        return (y * MoodSide + x) * Moods;
    }
}
