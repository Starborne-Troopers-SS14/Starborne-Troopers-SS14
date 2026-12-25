using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// The groups small things come in: grass with ferns and reeds, scree, drifts, cracked pans, dry grass
/// </summary>
public sealed partial class ST14SectorGenerator
{
    #region Grass

    /// <summary>
    /// Patches of grass growing out of one another, mounds and reeds against them, ferns at the edges
    /// </summary>
    private void GrowThicket(Vector2 middle)
    {
        var patches = 1 + PickWeighted([0.3f, 0.36f, 0.22f, 0.12f]) + (Chance(Share(Mood.Green, middle)) ? _random.Next(0, 4) : 0);
        var grown = new List<Laid>();
        for (var i = 0; i < patches; i++)
        {
            if ((grown.Count == 0 ? LayAround(Patches, middle, 0f, 2f) : LayBeside(Patches, Pick(grown), 0.8f, _random.Next(0, 3))) is { } patch)
                grown.Add(patch);
        }

        foreach (var patch in grown)
        {
            // ferns first, they want a place half in the grass
            if (Chance(0.5f))
                GrowFern(Ferns, patch);

            Accompany(Thing.Patch, patch);
        }

        if (grown.Count == 0)
            return;

        var last = Pick(grown);
        if (Chance(0.2f))
            LayBeside(Bushes, last);

        var cacti = _style.Cacti * Suits(Thing.Cactus, middle);
        if (Chance(0.42f * cacti))
            PlantCactus(SmallCactus, last.Middle, 1f, last.Half.X + 1.5f);
        if (Chance(0.2f * cacti))
            PlantCactus(LargeCactus, last.Middle, 1.5f, last.Half.X + 2.5f);
    }

    /// <summary>
    /// A fern at the edge of the grass, half out of it
    /// </summary>
    private void GrowFern(Kind kind, Laid grass)
    {
        Span<int> order = stackalloc int[kind.Looks.Length];
        for (var tries = 0; tries < 12; tries++)
        {
            var way = Direction(Between(0f, MathF.Tau));
            var at = grass.Middle + way * grass.Half * Between(0.8f, 1.25f);
            var count = Freshest(kind, at, order);
            for (var i = 0; i < count; i++)
            {
                var look = kind.Looks[order[i]];
                var x = (int) MathF.Round(at.X * PerTile - look.Mask.X - look.Mask.Width / 2f);
                var y = (int) MathF.Round(at.Y * PerTile - look.Mask.Y - look.Mask.Height / 2f);
                if (_canvas.Overlap(look.Mask, x, y, ST14Ground.Grass) < 0.45f && LayLook(kind, look, at, 0, NoDecals & ~ST14Ground.Grass) != null)
                    return;
            }
        }
    }

    /// <summary>
    /// Dry grass: reeds, tufts and mounds in loose bunches, thinning out towards the edge
    /// </summary>
    private void GrowMeadow(Vector2 middle)
    {
        var reach = Between(1.8f, 4.2f);
        for (var i = (int) (reach * Between(1.6f, 2.6f)); i > 0; i--)
        {
            var at = middle + Direction(Between(0f, MathF.Tau)) * new Vector2(1f, 0.74f) * reach * _random.NextSingle();
            var kind = PickWeighted([0.4f, 0.35f, 0.25f]) switch
            {
                0 => Tufts,
                1 => Reeds,
                _ => Mounds,
            };
            LayWithCompany(kind, at, _random.Next(1, 4));
        }

        // now and then a few cacti stand together there, the big ones in the middle
        if (!Chance(0.1f * _style.Cacti * Suits(Thing.Cactus, middle)))
            return;

        for (var i = _random.Next(1, 4); i > 0; i--)
        {
            PlantCactus(LargeCactus, middle, 0f, 3.5f);
        }

        for (var i = _random.Next(1, 4); i > 0; i--)
        {
            PlantCactus(SmallCactus, middle, 1f, 5.5f);
        }
    }

    #endregion

    #region Stone

    /// <summary>
    /// Bare rock showing through the sand: a few small slabs that broke off each other, one big one or, now and then, a
    /// whole outcrop of them. The rubble around it gets finer further out
    /// </summary>
    private void LayScree(Vector2 middle)
    {
        var outcrop = Chance(0.1f + 0.14f * Share(Mood.Stony, middle));
        var slabs = outcrop ? _random.Next(2, 4) : Chance(0.5f) ? 1 : 0;
        var flats = outcrop ? _random.Next(4, 9) : _random.Next(slabs == 0 ? 1 : 0, 4);
        var laid = new List<Laid>();
        for (var i = 0; i < slabs + flats; i++)
        {
            var kind = i < slabs ? Slabs : Flats;
            var room = outcrop ? 0.7f : 1.2f;
            if ((laid.Count == 0 ? LayAround(kind, middle, 0f, 1.5f) : LayBeside(kind, Pick(laid), room, _random.Next(0, outcrop ? 2 : 4))) is { } slab)
                laid.Add(slab);
        }

        foreach (var slab in laid)
        {
            Accompany(slab.Half.X > 1.5f ? Thing.Slab : Thing.Flat, slab, outcrop ? 0.6f : 1f);
        }

        for (var i = _random.Next(0, 4) + laid.Count / 2; i > 0; i--)
        {
            LayAround(Stones, middle, 1.5f + laid.Count * 0.35f, 4.5f + laid.Count * 0.4f);
        }
    }

    #endregion

    #region Sand

    private float _wind;

    /// <summary>
    /// Which way the drifts run: one wind blows over the whole sector and turns a little from place to place
    /// </summary>
    private float Wind(Vector2 at)
    {
        return _wind + (Field(at.X, at.Y, 85f, 9) - 0.5f) * 0.9f;
    }

    /// <summary>
    /// A few waves of light sand behind each other
    /// </summary>
    private void DriftSand(Vector2 middle)
    {
        var field = Share(Mood.Drifts, middle);
        var rows = 1 + PickWeighted([0.46f, 0.36f, 0.18f]) + (Chance(field) ? _random.Next(0, 3) : 0);
        var wind = Wind(middle);
        var along = Direction(wind);
        var across = new Vector2(-along.Y, along.X);
        var place = -(rows - 1) * 0.9f;
        for (var row = 0; row < rows; row++)
        {
            var pieces = _random.Next(2, 5 + (int) (field * 3f));
            LayDrift(middle + across * place - along * pieces * Between(0.8f, 2f), wind, pieces);
            place += Between(1.5f, 2.6f);
        }
    }

    /// <summary>
    /// One wave of sand from its west end on. Where something stands in its way it goes on behind it
    /// </summary>
    private void LayDrift(Vector2 at, float wind, int pieces)
    {
        const int most = 5;

        var along = Direction(wind);
        var start = at;
        Span<(float Score, int Index)> best = stackalloc (float, int)[most];
        for (var i = 0; i < pieces; i++)
        {
            // the wave swings round the wind: off to one side it turns back to the other
            var way = at - start;
            var off = way.X * -along.Y + way.Y * along.X;
            var want = wind - Math.Clamp(off * 0.35f, -0.6f, 0.6f);

            var count = 0;
            for (var j = 0; j < DriftTips.Length && !Crowded(Dunes, at); j++)
            {
                var drift = DriftTips[j];
                var fresh = Freshness(Dunes, drift.Look, at - drift.West);
                if (fresh < 0f)
                    continue;

                var score = fresh - MathF.Abs(drift.Lead - want) * 1.1f + Between(0f, 0.5f);
                if (count == most && score <= best[most - 1].Score)
                    continue;

                var place = count < most ? count++ : most - 1;
                for (; place > 0 && best[place - 1].Score < score; place--)
                {
                    best[place] = best[place - 1];
                }

                best[place] = (score, j);
            }

            Laid? laid = null;
            for (var j = 0; j < count && laid == null; j++)
            {
                var drift = DriftTips[best[j].Index];
                laid = LayLook(Dunes, drift.Look, at - drift.West, 0);
                if (laid is not { } done)
                    continue;

                at = done.Middle + drift.East + along * Between(0.1f, 0.5f);
                Accompany(Thing.Dune, done);
            }

            if (laid == null)
                at += along * Between(0.8f, 1.6f);
        }
    }

    /// <summary>
    /// Ground that dried up and cracked
    /// </summary>
    private void CrackGround(Vector2 middle)
    {
        var count = 1 + PickWeighted([0.5f, 0.32f, 0.18f]) + (Chance(Share(Mood.Pan, middle)) ? _random.Next(2, 9) : 0);
        foreach (var crack in SpreadCracks(middle, count))
        {
            Accompany(Thing.Crack, crack);
        }
    }

    /// <summary>
    /// Cracks spreading from a point, one running into the next
    /// </summary>
    private List<Laid> SpreadCracks(Vector2 middle, int count)
    {
        var laid = new List<Laid>();
        for (var i = 0; i < count; i++)
        {
            for (var tries = 0; tries < 5; tries++)
            {
                var at = middle + new Vector2(Between(-1f, 1f), Between(-0.7f, 0.7f));
                if (laid.Count > 0)
                {
                    var from = Pick(laid);
                    var way = Direction(Between(0f, MathF.Tau));
                    at = from.Middle + way * (Radius(from.Half, way) * Between(1.35f, 1.7f));
                }

                if (LayCrack(at) is not { } crack)
                    continue;

                laid.Add(crack);
                break;
            }
        }

        return laid;
    }

    /// <summary>
    /// Lays a crack that may run into other cracks with its thin ends. With <paramref name="along"/> its long side goes
    /// that way if there is one that does
    /// </summary>
    private Laid? LayCrack(Vector2 at, Vector2? along = null)
    {
        const float most = 0.3f;

        Span<int> order = stackalloc int[Cracks.Looks.Length];
        var count = Freshest(Cracks, at, order);
        bool? upright = along is { } way ? MathF.Abs(way.Y) > MathF.Abs(way.X) : null;
        for (var pass = upright == null ? 1 : 0; pass < 2; pass++)
        {
            for (var i = 0; i < count; i++)
            {
                var look = Cracks.Looks[order[i]];
                if (pass == 0 && look.Mask.Height > look.Mask.Width != upright)
                    continue;

                var x = (int) MathF.Round(at.X * PerTile - look.Mask.X - look.Mask.Width / 2f);
                var y = (int) MathF.Round(at.Y * PerTile - look.Mask.Y - look.Mask.Height / 2f);
                if (_canvas.Overlap(look.Mask, x, y, ST14Ground.Cracked) < most && LayLook(Cracks, look, at, 0, NoDecals & ~ST14Ground.Cracked) is { } crack)
                    return crack;
            }
        }

        return null;
    }

    #endregion
}
