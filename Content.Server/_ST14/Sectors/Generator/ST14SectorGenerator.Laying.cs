using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Lays the drawings and keeps in mind where each of them lies. Nobody who maps by hand lays the same drawing twice side
/// by side, so of those that fit a place the one comes there that is furthest from its like
/// </summary>
public sealed partial class ST14SectorGenerator
{
    private const ST14Ground NoDecals = ST14Ground.Outside | ST14Ground.Thing | ST14Ground.Decal | ST14Ground.Grass | ST14Ground.Cracked | ST14Ground.Bare;

    /// <summary>
    /// Half a pixel in tiles: a drawing turned on its side lies that much off the grid of the pixels
    /// </summary>
    private const float HalfPixel = 1f / 64f;

    #region Memory

    /// <summary>
    /// Where something lies, to be asked for the nearest one
    /// </summary>
    private sealed class Spots
    {
        private const int Cell = 6;
        private const int Side = Size / Cell + 1;

        private readonly List<(Vector2 At, int Turn)>?[] _cells = new List<(Vector2, int)>?[Side * Side];

        public void Add(Vector2 at, int turn = 0)
        {
            var cell = Math.Clamp((int) at.Y / Cell, 0, Side - 1) * Side + Math.Clamp((int) at.X / Cell, 0, Side - 1);
            (_cells[cell] ??= new List<(Vector2, int)>()).Add((at, turn));
        }

        /// <summary>
        /// The way to the nearest one, <paramref name="reach"/> when there is none within it. One that is turned
        /// another way looks different enough to count as further off. <paramref name="seen"/> is how many there are
        /// within sight, however they are turned
        /// </summary>
        public float Nearest(Vector2 at, float reach, int turn, out int seen)
        {
            const float otherTurn = 1.6f;

            seen = 0;
            var best = reach;
            var wide = MathF.Max(reach, Sight);
            var fromX = Math.Max(0, (int) MathF.Floor((at.X - wide) / Cell));
            var fromY = Math.Max(0, (int) MathF.Floor((at.Y - wide) / Cell));
            var toX = Math.Min(Side - 1, (int) MathF.Floor((at.X + wide) / Cell));
            var toY = Math.Min(Side - 1, (int) MathF.Floor((at.Y + wide) / Cell));
            for (var y = fromY; y <= toY; y++)
            {
                for (var x = fromX; x <= toX; x++)
                {
                    if (_cells[y * Side + x] is not { } cell)
                        continue;

                    foreach (var (other, otherWay) in cell)
                    {
                        var distance = (other - at).Length();
                        if (distance < Sight)
                            seen++;

                        best = MathF.Min(best, distance * (otherWay == turn ? 1f : otherTurn));
                    }
                }
            }

            return best;
        }

        public float Nearest(Vector2 at, float reach)
        {
            return Nearest(at, reach, 0, out _);
        }

        /// <summary>
        /// How many there are within some way
        /// </summary>
        public int Count(Vector2 at, float reach)
        {
            var count = 0;
            var fromX = Math.Max(0, (int) MathF.Floor((at.X - reach) / Cell));
            var fromY = Math.Max(0, (int) MathF.Floor((at.Y - reach) / Cell));
            var toX = Math.Min(Side - 1, (int) MathF.Floor((at.X + reach) / Cell));
            var toY = Math.Min(Side - 1, (int) MathF.Floor((at.Y + reach) / Cell));
            for (var y = fromY; y <= toY; y++)
            {
                for (var x = fromX; x <= toX; x++)
                {
                    if (_cells[y * Side + x] is not { } cell)
                        continue;

                    foreach (var (other, _) in cell)
                    {
                        if ((other - at).LengthSquared() < reach * reach)
                            count++;
                    }
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Where every single drawing lies, and where anything that stands for the same thing does
    /// </summary>
    private readonly Dictionary<string, Spots> _drawings = new();
    private readonly Spots[] _things = Enum.GetValues<Thing>().Select(_ => new Spots()).ToArray();

    private void Remember(Thing thing, string drawing, Vector2 at, int turn = 0)
    {
        if (!_drawings.TryGetValue(drawing, out var spots))
            _drawings[drawing] = spots = new Spots();

        spots.Add(at, turn);
        _things[(int) thing].Add(at);
    }

    /// <summary>
    /// The way to the nearest copy of a drawing
    /// </summary>
    private float NearestTwin(string drawing, Vector2 at, float reach, int turn = 0)
    {
        return _drawings.TryGetValue(drawing, out var spots) ? spots.Nearest(at, reach, turn, out _) : reach;
    }

    /// <summary>
    /// How new a drawing would look at a point: 1 when there is no other one like it far around, below 0 when it must not
    /// come there because one lies too near or there are enough of them in sight
    /// </summary>
    private float Freshness(Kind kind, Look look, Vector2 at)
    {
        const float memory = 3f;

        if (!_drawings.TryGetValue(look.Id, out var spots))
            return 1f;

        var reach = kind.Apart * memory;
        var distance = spots.Nearest(at, reach, look.Turn, out var seen);
        return distance < kind.Apart || seen >= kind.Copies ? -1f : distance / reach;
    }

    /// <summary>
    /// There is as much of a kind around a point as is ever laid together
    /// </summary>
    private bool Crowded(Kind kind, Vector2 at)
    {
        return _things[(int) kind.Thing].Count(at, Crowd) >= kind.Most;
    }

    /// <summary>
    /// The drawings of a kind that may come to a point, the one seen furthest from it first. Returns how many there are
    /// </summary>
    private int Freshest(Kind kind, Vector2 at, Span<int> order)
    {
        const float whim = 0.3f;

        // the drawings are wider than they are high, on its side one looks right but not usual
        const float onSide = 0.25f;

        if (Crowded(kind, at))
            return 0;

        Span<float> scores = stackalloc float[kind.Looks.Length];
        var count = 0;
        for (var i = 0; i < kind.Looks.Length; i++)
        {
            var look = kind.Looks[i];
            var fresh = Freshness(kind, look, at);
            if (fresh < 0f)
                continue;

            var score = fresh + Between(0f, whim) - (look.Turn % 2 == 0 ? 0f : onSide);
            var place = count++;
            while (place > 0 && scores[place - 1] < score)
            {
                scores[place] = scores[place - 1];
                order[place] = order[place - 1];
                place--;
            }

            scores[place] = score;
            order[place] = i;
        }

        return count;
    }

    #endregion

    #region Laying

    /// <summary>
    /// Something that lies there: its middle and half its width and height, in tiles
    /// </summary>
    private readonly record struct Laid(Vector2 Middle, Vector2 Half);

    private static Vector2 Middle(Vector2i tile)
    {
        return new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
    }

    private static Vector2 HalfOf(ST14ShapeMask mask)
    {
        return new Vector2(mask.Width, mask.Height) / (2f * PerTile);
    }

    /// <summary>
    /// Lays one drawing with its middle at a point, unless something lies there or the same drawing lies too near
    /// </summary>
    private Laid? LayLook(Kind kind, Look look, Vector2 middle, int margin = 1, ST14Ground avoid = NoDecals)
    {
        var mask = look.Mask;
        var x = (int) MathF.Round(middle.X * PerTile - mask.X - mask.Width / 2f);
        var y = (int) MathF.Round(middle.Y * PerTile - mask.Y - mask.Height / 2f);
        var laid = new Laid(new Vector2(x + mask.X + mask.Width / 2f, y + mask.Y + mask.Height / 2f) / PerTile, HalfOf(mask));
        if (!_canvas.Fits(mask.Grown(margin), x, y, avoid) || Freshness(kind, look, laid.Middle) < 0f)
            return null;

        _canvas.Paint(mask, x, y, kind.Thing switch
        {
            Thing.Patch => ST14Ground.Grass,
            Thing.Crack => ST14Ground.Cracked,
            _ => ST14Ground.Decal,
        });

        var corner = new Vector2(x, y) / PerTile;
        if (look.Turn % 2 != 0)
            corner += new Vector2(HalfPixel, HalfPixel);

        _plan.Decals.Add(new ST14PlannedDecal(look.Id, corner, kind.Layer, look.Turn));
        Remember(kind.Thing, look.Id, laid.Middle, look.Turn);
        return laid;
    }

    /// <summary>
    /// Lays something of a kind at a point: the freshest drawing that fits
    /// </summary>
    private Laid? Lay(Kind kind, Vector2 middle, int margin = 1)
    {
        const int most = 6;

        Span<int> order = stackalloc int[kind.Looks.Length];
        var count = Math.Min(most, Freshest(kind, middle, order));
        for (var i = 0; i < count; i++)
        {
            if (LayLook(kind, kind.Looks[order[i]], middle, margin) is { } laid)
                return laid;
        }

        return null;
    }

    /// <summary>
    /// Slides a drawing along a line until it finds room
    /// </summary>
    private Laid? Slide(Kind kind, Vector2 from, Vector2 way, float length, int margin = 1)
    {
        const float step = 0.2f;
        const int most = 3;

        Span<int> order = stackalloc int[kind.Looks.Length];
        var count = Math.Min(most, Freshest(kind, from + way * MathF.Min(length, 0.8f), order));
        for (var i = 0; i < count; i++)
        {
            for (var distance = 0f; distance <= length; distance += step)
            {
                if (LayLook(kind, kind.Looks[order[i]], from + way * distance, margin) is { } laid)
                    return laid;
            }
        }

        return null;
    }

    /// <summary>
    /// Lays something of a kind around a point, as near to it as there is room between <paramref name="from"/> and
    /// <paramref name="to"/> tiles. The ground is seen from a height, so a group is wider than it is deep
    /// </summary>
    private Laid? LayAround(Kind kind, Vector2 middle, float from, float to, int margin = 1, float turnFrom = 0f, float turnTo = MathF.Tau)
    {
        for (var tries = 0; tries < 4; tries++)
        {
            var way = Direction(Between(turnFrom, turnTo)) * new Vector2(1f, 0.74f);
            if (Slide(kind, middle + way * from, way, to - from, margin) is { } laid)
                return laid;
        }

        return null;
    }

    /// <summary>
    /// Lays something of a kind against something that lies there already, close to its outline
    /// </summary>
    private Laid? LayBeside(Kind kind, Laid laid, float gap = 0.9f, int margin = 1, float turnFrom = 0f, float turnTo = MathF.Tau)
    {
        for (var tries = 0; tries < 4; tries++)
        {
            var way = Direction(Between(turnFrom, turnTo));
            if (Slide(kind, laid.Middle + way * laid.Half * 0.75f, way, Radius(laid.Half, way) * 0.25f + gap, margin) is { } beside)
                return beside;
        }

        return null;
    }

    /// <summary>
    /// How far an ellipse reaches in a direction
    /// </summary>
    private static float Radius(Vector2 half, Vector2 way)
    {
        var x = way.X / MathF.Max(0.1f, half.X);
        var y = way.Y / MathF.Max(0.1f, half.Y);
        return 1f / MathF.Sqrt(x * x + y * y);
    }

    /// <summary>
    /// A whole number that comes out as <paramref name="average"/> on the average
    /// </summary>
    private int Some(float average)
    {
        return (int) average + (Chance(average - MathF.Floor(average)) ? 1 : 0);
    }

    #endregion

    #region Company

    /// <summary>
    /// Lays what belongs to a thing around it
    /// </summary>
    private void Accompany(Thing thing, Laid laid, float share = 1f)
    {
        if (!Company.TryGetValue(thing, out var company))
            return;

        foreach (var (kind, count) in company)
        {
            for (var i = Some(count * share * Suits(kind.Thing, laid.Middle)); i > 0; i--)
            {
                LayBeside(kind, laid, margin: _random.Next(0, 3));
            }
        }
    }

    /// <summary>
    /// Lays something with everything that belongs to it
    /// </summary>
    private bool LayWithCompany(Kind kind, Vector2 middle, int margin = 1)
    {
        if (Lay(kind, middle, margin) is not { } laid)
            return false;

        Accompany(kind.Thing, laid);
        return true;
    }

    #endregion
}
