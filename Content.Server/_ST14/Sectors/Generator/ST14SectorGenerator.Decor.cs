using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// The small things that make ground out of a floor. First what runs across the whole sector, dried up rivers and footprints,
/// then what belongs to the things that stand there, then the groups in between: grass with ferns, scree, drifts, cracked
/// pans, dry grass. What is still bare after that is closed from the largest spot to the smallest
/// </summary>
public sealed partial class ST14SectorGenerator
{
    private void Decorate()
    {
        _wind = (Chance(0.6f) ? -1f : 1f) * Between(0.1f, 0.35f);

        LayRivers();
        LayTrails();

        foreach (var (middle, radius) in _craters)
        {
            DressCrater(middle, radius);
        }

        foreach (var pit in _pits)
        {
            DressPit(pit);
        }

        foreach (var point in _plan.Points)
        {
            DressPoint(Middle(point));
        }

        foreach (var rock in _rocks.ToArray())
        {
            DressRock(rock);
        }

        foreach (var top in _hillTops)
        {
            DressHill(top);
        }

        DressCliffs();

        Scatter(Thing.Patch, _style.Grass, 5f, GrowThicket);
        Scatter(Thing.Slab, _style.Scree * 1.4f, 4.5f, LayScree);
        Scatter(Thing.Dune, _style.Dunes, 4f, DriftSand);
        Scatter(Thing.Crack, _style.Cracks * 0.8f, 4f, CrackGround);
        Scatter(Thing.Tuft, _style.Reeds * 0.65f, 4f, GrowMeadow);
        CloseBareGround();
    }

    /// <summary>
    /// Finds places for the groups of one kind, about so many per 100 tiles. The stretches they belong to get more of
    /// them, and there they gather again, so some of it is full and some lies open. Two of a kind keep
    /// <paramref name="apart"/> tiles from each other
    /// </summary>
    private void Scatter(Thing thing, float per100, float apart, Action<Vector2> group)
    {
        const float gathering = 15f;
        const float full = 1.75f;

        var most = MoodOf[thing].Max() * full;
        var placed = new Spots();
        for (var darts = Reached() / 100f * per100 * most; darts > 0f; darts--)
        {
            for (var tries = 0; tries < 12; tries++)
            {
                var at = new Vector2(Between(0f, Size), Between(0f, Size));
                if (!IsGround(at))
                    continue;

                // where little of the thing belongs most of the darts are lost
                var gathers = Math.Clamp(3.4f * Field(at.X, at.Y, gathering, 20 + (int) thing) - 0.7f, 0.1f, full);
                if (!Chance(Suits(thing, at) * gathers / most))
                    break;

                if (placed.Nearest(at, apart) < apart)
                    continue;

                placed.Add(at);
                group(at);
                break;
            }
        }
    }

    /// <summary>
    /// Nothing stands there and it is no solid rock either; the tops of steep hills count, they are seen
    /// </summary>
    private bool IsGround(Vector2 at)
    {
        return (_canvas[(int) (at.X * PerTile), (int) (at.Y * PerTile)] & (ST14Ground.Outside | ST14Ground.Thing)) == 0;
    }

    #region Things

    /// <summary>
    /// The foot of something that stands: things lie against it, not under its top
    /// </summary>
    private static Laid FootOf(ST14PlannedEntity thing)
    {
        var shape = ST14SectorShapes.Get(thing.Id).Drawn;
        var half = new Vector2(shape.Width, shape.Height * 0.5f) / (2f * PerTile);
        return new Laid(new Vector2(thing.Tile.X + (shape.X + shape.Width / 2f) / PerTile, thing.Tile.Y + shape.Y / (float) PerTile + half.Y), half);
    }

    private void DressRock(ST14PlannedEntity rock)
    {
        // from the west over the south to the east: behind a rock hardly anything is seen
        const float west = -MathF.PI * 1.14f;
        const float east = MathF.PI * 0.14f;

        var foot = FootOf(rock);
        foreach (var (kind, count) in Company[Thing.Rock])
        {
            var stone = kind.Thing is Thing.Slab or Thing.Flat or Thing.Stone;
            for (var i = Some(count * (stone ? 1f : Suits(kind.Thing, foot.Middle))); i > 0; i--)
            {
                if (LayBeside(kind, foot, kind == Stones ? 1.8f : 1.1f, _random.Next(0, 3), west, east) is { } laid && kind != Stones && stone && Chance(0.6f))
                    LayBeside(Stones, laid, margin: _random.Next(0, 2));
            }
        }

        // the wind leaves sand on the far side of it
        if (Chance(0.3f * MathF.Min(2f, Suits(Thing.Dune, foot.Middle))))
            LayDrift(foot.Middle + new Vector2(foot.Half.X + 0.2f, Between(-0.4f, 0.5f)), Wind(foot.Middle), _random.Next(1, 4));

        if (Chance(0.16f * MathF.Min(2f, _style.Grass) * Suits(Thing.Fern, foot.Middle)))
            LayBeside(Ferns, foot, 0.8f, 0, west, east);
        if (Chance(0.11f * _style.Cacti * Suits(Thing.Cactus, foot.Middle)))
            PlantCactus(SmallCactus, foot.Middle, foot.Half.X + 0.4f, foot.Half.X + 2.2f);
    }

    private void DressPit(ST14PlannedEntity pit)
    {
        var shape = ST14SectorShapes.Get(pit.Id).Drawn;
        var rim = new Laid(new Vector2(pit.Tile.X + (shape.X + shape.Width / 2f) / PerTile, pit.Tile.Y + (shape.Y + shape.Height / 2f) / PerTile), HalfOf(shape));

        for (var i = _random.Next(1, 4); i > 0; i--)
        {
            LayBeside(Cracks, rim, 2.4f, 0);
        }

        for (var i = _random.Next(1, 4); i > 0; i--)
        {
            if (LayBeside(Flats, rim, 1.6f) is { } flat)
                Accompany(Thing.Flat, flat);
        }

        for (var i = _random.Next(2, 6); i > 0; i--)
        {
            LayBeside(Stones, rim, 2f, _random.Next(0, 4));
        }
    }

    private void DressPoint(Vector2 middle)
    {
        for (var i = _random.Next(2, 5); i > 0; i--)
        {
            var kind = Chance(0.35f) ? Slabs : Flats;
            if (LayAround(kind, middle, 2.6f, 6.5f) is { } laid)
                Accompany(kind.Thing, laid);
        }

        for (var i = _random.Next(3, 8); i > 0; i--)
        {
            LayAround(Stones, middle, 2.4f, 6.5f);
        }
    }

    /// <summary>
    /// Now and then a part of a face has come down: slabs at its foot, further out only stones. Between those falls a
    /// stone or some grass here and there, on the edge above as well
    /// </summary>
    private void DressCliffs()
    {
        foreach (var (id, tile) in _plan.Entities.ToArray())
        {
            var front = id == Wall + "FaceFront";
            if (!front && !id.StartsWith(Wall + "Angle"))
                continue;

            var foot = new Vector2(tile.X + Between(0f, 2f), tile.Y + (front ? -0.3f : 0.4f));
            if (Chance(0.13f * Suits(Thing.Slab, foot)))
                BringDown(foot);

            if (Chance(0.25f))
                Slide(Flats, foot, new Vector2(Between(-0.4f, 0.4f), -1f), 1.6f, _random.Next(0, 2));
            if (Chance(0.5f))
                Slide(Stones, foot, new Vector2(Between(-0.6f, 0.6f), -1f), 1.6f, _random.Next(0, 3));
            if (Chance(0.2f * Suits(Thing.Mound, foot)) && Slide(Chance(0.5f) ? Mounds : Reeds, foot, new Vector2(Between(-0.6f, 0.6f), -1f), 1.4f) is { } laid)
                Accompany(Thing.Mound, laid);

            var rim = new Vector2(tile.X + Between(0f, 2f), tile.Y + (front ? 5f : 6.3f));
            if (Chance(0.24f))
                Slide(Chance(0.55f) ? Stones : Chance(0.5f) ? Tufts : Flats, rim, new Vector2(Between(-0.4f, 0.4f), 1f), 1.6f);
        }
    }

    /// <summary>
    /// Rubble fallen off a face, spreading and getting finer away from it
    /// </summary>
    private void BringDown(Vector2 foot)
    {
        var reach = Between(2.5f, 4.5f);
        var pieces = (int) (reach * Between(2.4f, 3.6f));
        for (var i = 0; i < pieces; i++)
        {
            var far = (i + Between(0f, 1f)) / pieces;
            var at = foot + new Vector2(Between(-1f, 1f) * (1f + far * reach * 0.8f), -far * reach);
            var kind = far < 0.35f && Chance(0.28f) ? Slabs : far < 0.65f && Chance(0.55f) ? Flats : Stones;
            Lay(kind, at, _random.Next(0, 2));
        }
    }

    /// <summary>
    /// Nobody gets on top of a steep hill, but everybody sees it
    /// </summary>
    private void DressHill(Vector2 middle)
    {
        for (var tries = 0; tries < 12; tries++)
        {
            var tile = ST14SectorLayout.Tile(middle + new Vector2(Between(-3f, 3f), Between(-2f, 2f)));
            if (!TryThing(PickRock(Chance(0.5f) ? LargeRocks : SmallRocks, tile), tile, _plants, 2, NoRocks | NoDecals))
                continue;

            DressRock(_plants[^1]);
            break;
        }

        if (Chance(MathF.Min(0.7f, _style.Grass)))
            GrowThicket(middle);

        // the top is small, whatever fits lies on it
        for (var i = 0; i < 6; i++)
        {
            LayAround(Chance(0.3f) ? Flats : Chance(0.6f) ? Stones : Tufts, middle, 0f, 3.5f);
        }
    }

    private const string SmallCactus = "ST14CactusSmall";
    private const string LargeCactus = "ST14CactusLarge";

    private readonly List<ST14PlannedEntity> _plants = new();

    private void PlantCactus(string id, Vector2 middle, float from, float to)
    {
        const float apart = 2.5f;
        const int copies = 3;

        var shape = ST14SectorShapes.Get(id);
        for (var tries = 0; tries < 12; tries++)
        {
            var tile = ST14SectorLayout.Tile(middle + Direction(Between(0f, MathF.Tau)) * new Vector2(1f, 0.74f) * Between(from, to));
            if (_things[(int) Thing.Cactus].Nearest(Middle(tile), apart) < apart ||
                _drawings.TryGetValue(id, out var others) && others.Count(Middle(tile), Sight) >= copies ||
                !_canvas.Fits(shape.Drawn.Grown(1), tile.X * PerTile, tile.Y * PerTile, NoDecals | ST14Ground.Open) ||
                !_canvas.Fits(shape.Solid.Grown(WalkGap), tile.X * PerTile, tile.Y * PerTile, ST14Ground.Solid))
            {
                continue;
            }

            Put(id, tile, _plants);
            if (Chance(0.45f))
                LayBeside(SmallFerns, FootOf(_plants[^1]), 0.6f, 0);
            return;
        }
    }

    #endregion

    #region Craters

    /// <summary>
    /// The floor of a crater is cracked. What was thrown out lies in a ring around it, thick on one side and thin on the
    /// other, and in rays further out, finer and finer
    /// </summary>
    private void DressCrater(Vector2 middle, float radius)
    {
        // the floor first, all of it: a few cracks from the middle on, the others where there is room
        for (var i = (int) (radius * Between(1.6f, 2.2f)); i > 0; i--)
        {
            var spot = middle + Direction(Between(0f, MathF.Tau)) * new Vector2(1f, 0.8f) * radius * 0.72f * MathF.Sqrt(_random.NextSingle());
            if (LayCrack(spot) is { } crack)
                Accompany(Thing.Crack, crack, 0.5f);
        }

        var heavy = Between(0f, MathF.Tau);
        var steps = (int) (MathF.Tau * radius / 0.7f);
        for (var i = 0; i < steps; i++)
        {
            // the ring is no circle and has holes
            var angle = MathF.Tau * i / steps;
            var way = Direction(angle);
            var rim = middle + way * radius;
            var thick = (0.62f + 0.38f * MathF.Cos(angle - heavy)) * (0.35f + 1.3f * Field(rim.X, rim.Y, 6f, 10));
            if (!Chance(thick))
                continue;

            var bent = 0.92f + 0.24f * Field(middle.X + way.X * 3f, middle.Y + way.Y * 3f, 3f, 11);
            var at = middle + way * new Vector2(1f, 0.8f) * (radius * bent + Between(-0.5f, 1.5f * thick));
            LayWithCompany(Chance(0.1f) ? Slabs : Chance(0.5f) ? Flats : Stones, at, _random.Next(0, 2));
        }

        for (var ray = _random.Next(4, 8); ray > 0; ray--)
        {
            var way = Direction(heavy + Between(-1.9f, 1.9f)) * new Vector2(1f, 0.8f);
            var length = Between(2f, 5f);
            for (var far = 0.8f; far < length; far += Between(0.5f, 1.1f))
            {
                Lay(far < length * 0.4f && Chance(0.4f) ? Flats : Stones, middle + way * (radius + far) + new Vector2(Between(-0.4f, 0.4f), Between(-0.3f, 0.3f)));
            }
        }
    }

    #endregion
}
