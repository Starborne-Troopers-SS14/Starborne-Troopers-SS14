using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// The small things that make ground out of a floor. They come in groups, the way they lie in nature: bare stone and
/// rubble at the foot of rocks and cliffs, grass with ferns and reeds, sand drifts, cracked flats, trails of tracks. Two
/// decals lie side by side and do not cover each other, only ferns grow out of the grass
/// </summary>
public sealed partial class ST14SectorGenerator
{
    // the later ones are drawn over the earlier ones
    private const int SandLayer = 0;
    private const int TrackLayer = 1;
    private const int StoneLayer = 2;
    private const int GrassLayer = 3;
    private const int PlantLayer = 4;

    private const ST14Ground NoDecals = ST14Ground.Outside | ST14Ground.Thing | ST14Ground.Decal | ST14Ground.Grass | ST14Ground.Bare;

    private static readonly string[] Dunes = Numbered("_ST14FloorDecalDune", 10);
    private static readonly string[] Cracks = Numbered("_ST14FloorDecalCrack", 3);
    private static readonly string[] BigFlats = Numbered("_ST14FloorDecalFlatRock", 3);
    private static readonly string[] Flats = { "_ST14FloorDecalFlatRock3", "_ST14FloorDecalFlatRock4", "_ST14FloorDecalFlatRock5", "_ST14FloorDecalFlatRock6", "_ST14FloorDecalFlatRock7" };
    private static readonly string[] Stones = Numbered("_ST14SmallRockDecal", 10);
    private static readonly string[] BigGrass = Numbered("_ST14VegetationGrassPatch", 3);
    private static readonly string[] Mounds = { "_ST14VegetationGrassPatch4", "_ST14VegetationGrassMound1", "_ST14VegetationGrassMound2", "_ST14VegetationGrassMound3", "_ST14VegetationGrassMound4", "_ST14VegetationShrub2", "_ST14VegetationShrub3" };
    private static readonly string[] Tufts = Numbered("_ST14VegetationGrassPiece", 7);
    private static readonly string[] Reeds = Numbered("_ST14VegetationReeds", 4);
    private static readonly string[] Ferns = { "_ST14VegetationFernGreen", "_ST14VegetationFernRed" };
    private static readonly string[] SmallFerns = { "_ST14VegetationSmallFernGreen", "_ST14VegetationSmallFernRed" };
    private const string Bush = "_ST14VegetationShrub1";

    private static string[] Numbered(string prefix, int count)
    {
        return Enumerable.Range(1, count).Select(i => prefix + i).ToArray();
    }

    private void Decorate()
    {
        var ground = Reached() / 100f;

        LayTrails();
        foreach (var (middle, radius) in _craters)
        {
            DressCrater(middle, radius);
        }

        foreach (var pit in _pits)
        {
            DressPit(Middle(pit.Tile));
        }

        foreach (var point in _plan.Points)
        {
            DressPoint(Middle(point));
        }

        foreach (var rock in _rocks)
        {
            DressRock(rock);
        }

        foreach (var top in _hillTops)
        {
            DressHill(top);
        }

        DressCliffs();
        Spread(ground * _style.Grass, 5, 34f, 6f, GrowGrass);
        Spread(ground * _style.Cracks, 6, 38f, 5f, CrackGround);
        Spread(ground * _style.Scree, 1, 36f, 4.5f, ScatterScree);
        Spread(ground * _style.Dunes, 4, 42f, 3.5f, DriftSand);
        Strew(ground * _style.Strewn);
        FillBareGround();
    }

    #region Laying

    private static Vector2 Middle(Vector2i tile)
    {
        return new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
    }

    /// <summary>
    /// Lays a decal with its middle at a point, unless something lies there
    /// </summary>
    private bool TryDecal(string id, Vector2 middle, int layer, int margin = 1, ST14Ground avoid = NoDecals, ST14Ground paint = ST14Ground.Decal)
    {
        var mask = ST14SectorShapes.Get(id).Drawn;
        var x = (int) MathF.Round(middle.X * PerTile - mask.X - mask.Width / 2f);
        var y = (int) MathF.Round(middle.Y * PerTile - mask.Y - mask.Height / 2f);
        if (!_canvas.Fits(mask.Grown(margin), x, y, avoid))
            return false;

        _canvas.Paint(mask, x, y, paint);
        _plan.Decals.Add(new ST14PlannedDecal(id, new Vector2(x, y) / PerTile, layer));
        return true;
    }

    /// <summary>
    /// Slides a decal outwards from a point in one direction until it finds room, so a group lies close together
    /// </summary>
    private bool TryAround(string id, Vector2 middle, float from, float to, int layer, float angle, int margin = 1,
        ST14Ground avoid = NoDecals, ST14Ground paint = ST14Ground.Decal)
    {
        // the ground is seen from a height: groups are wider than they are deep
        var way = Direction(angle) * new Vector2(1f, 0.72f);
        for (var distance = from; distance <= to; distance += 0.3f)
        {
            if (TryDecal(id, middle + way * distance, layer, margin, avoid, paint))
                return true;
        }

        return false;
    }

    private bool TryAround(IReadOnlyList<string> ids, Vector2 middle, float from, float to, int layer, int margin = 1)
    {
        for (var tries = 0; tries < 4; tries++)
        {
            if (TryAround(Pick(ids), middle, from, to, layer, Between(0f, MathF.Tau), margin))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Finds places for a number of groups. They gather where the slow noise of their own is high and keep
    /// <paramref name="apart"/> tiles from each other
    /// </summary>
    private void Spread(float count, int channel, float size, float apart, Action<Vector2> group)
    {
        var placed = new List<Vector2>();
        for (var i = 0; i < count; i++)
        {
            for (var tries = 0; tries < 30; tries++)
            {
                var at = new Vector2(Between(0f, Size), Between(0f, Size));
                if (!IsGround(at) || Field(at.X, at.Y, size, channel) < Between(0.15f, 0.85f) ||
                    placed.Any(p => (p - at).LengthSquared() < apart * apart))
                {
                    continue;
                }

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

    #endregion

    #region Groups

    private void DressRock(ST14PlannedEntity rock)
    {
        var shape = ST14SectorShapes.Get(rock.Id).Drawn;
        var foot = new Vector2(rock.Tile.X + (shape.X + shape.Width / 2f) / PerTile, rock.Tile.Y + (shape.Y + shape.Height * 0.25f) / PerTile);
        var half = shape.Width / 2f / PerTile;

        // bare stone lies in front of it and at its sides
        var flats = PickWeighted([0.14f, 0.32f, 0.32f, 0.22f]);
        for (var i = 0; i < flats; i++)
        {
            TryAround(Chance(i == 0 ? 0.38f : 0.15f) ? Pick(BigFlats) : Pick(Flats), foot, half * 0.6f, half + 3f, StoneLayer, Between(-MathF.PI * 1.12f, MathF.PI * 0.12f));
        }

        var stones = _random.Next(1, 5);
        for (var i = 0; i < stones; i++)
        {
            TryAround(Stones, foot, half * 0.7f, half + 3.2f, StoneLayer);
        }

        if (Chance(0.3f))
            TryAround(Chance(0.4f) ? SmallFerns : Chance(0.5f) ? Mounds : Reeds, foot, half * 0.8f, half + 2f, PlantLayer);
        if (Chance(0.12f * MathF.Min(2f, _style.Grass)))
            TryAround(Ferns, foot, half * 0.8f, half + 2f, PlantLayer);
        if (Chance(_style.Cacti))
            PlantCactus("ST14CactusSmall", foot, half + 0.8f, half + 2.6f);
    }

    private void DressPit(Vector2 middle)
    {
        for (var i = _random.Next(1, 4); i > 0; i--)
        {
            TryAround(Cracks, middle, 2f, 7f, SandLayer);
        }

        for (var i = _random.Next(1, 4); i > 0; i--)
        {
            TryAround(Flats, middle, 1.5f, 5f, StoneLayer);
        }

        for (var i = _random.Next(2, 6); i > 0; i--)
        {
            TryAround(Stones, middle, 1.5f, 5f, StoneLayer);
        }
    }

    /// <summary>
    /// The floor of a crater is cracked, the rim is bare stone and what was thrown out lies around it
    /// </summary>
    private void DressCrater(Vector2 middle, float radius)
    {
        for (var i = (int) (radius * 1.2f); i > 0; i--)
        {
            TryAround(Cracks, middle, 0f, radius * 0.7f, SandLayer);
        }

        // two rings of stone laid as close as they go
        for (var ring = 0; ring < 2; ring++)
        {
            var steps = (int) (MathF.Tau * radius / 0.6f);
            for (var i = 0; i < steps; i++)
            {
                var outward = Direction(MathF.Tau * i / steps) * new Vector2(1f, 0.8f);
                TryDecal(Chance(0.12f) ? Pick(BigFlats) : Pick(Flats), middle + outward * (radius + ring * 1.1f + Between(-0.4f, 0.4f)), StoneLayer);
            }
        }

        for (var i = (int) (radius * 4f); i > 0; i--)
        {
            var outward = Direction(Between(0f, MathF.Tau)) * new Vector2(1f, 0.8f);
            TryDecal(Pick(Stones), middle + outward * (radius + Between(-0.5f, 4f)), StoneLayer);
        }

        _canvas.PaintDisc(middle.X, middle.Y, radius * 0.75f, ST14Ground.Bare);
    }

    private void DressPoint(Vector2 middle)
    {
        for (var i = _random.Next(2, 5); i > 0; i--)
        {
            TryAround(Chance(0.35f) ? BigFlats : Flats, middle, 2.6f, 6.5f, StoneLayer);
        }

        for (var i = _random.Next(3, 8); i > 0; i--)
        {
            TryAround(Stones, middle, 2.4f, 6.5f, StoneLayer);
        }
    }

    /// <summary>
    /// Rubble at the foot of the faces, a stone or a tuft on the edge above
    /// </summary>
    private void DressCliffs()
    {
        foreach (var (id, tile) in _plan.Entities.ToArray())
        {
            var front = id == Wall + "FaceFront";
            if (!front && !id.StartsWith(Wall + "Angle"))
                continue;

            var foot = new Vector2(tile.X + Between(0f, 2f), tile.Y + (front ? 0f : 0.7f));
            if (Chance(0.2f))
                TryAround(Flats, foot - new Vector2(0f, 0.6f), 0f, 1.8f, StoneLayer);
            if (Chance(0.45f))
                TryAround(Stones, foot - new Vector2(0f, 0.4f), 0f, 1.6f, StoneLayer);
            if (Chance(0.16f))
                TryAround(Chance(0.5f) ? Mounds : Reeds, foot - new Vector2(0f, 0.4f), 0f, 1.6f, PlantLayer);

            var rim = new Vector2(tile.X + Between(0f, 2f), tile.Y + (front ? 5.3f : 6.6f));
            if (Chance(0.2f))
                TryAround(Chance(0.6f) ? Stones : Tufts, rim, 0f, 1.4f, StoneLayer);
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
            if (!TryThing(PickKind(Chance(0.5f) ? LargeRocks : SmallRocks), tile, _plants, 2, NoRocks | NoDecals))
                continue;

            DressRock(_plants[^1]);
            break;
        }

        if (Chance(MathF.Min(0.7f, _style.Grass)))
            GrowGrass(middle);

        // the top is small, whatever fits lies on it
        for (var i = 0; i < 6; i++)
        {
            TryAround(Chance(0.3f) ? Flats : Chance(0.6f) ? Stones : Tufts, middle, 0f, 3.5f, StoneLayer);
        }
    }

    private void GrowGrass(Vector2 middle)
    {
        var patches = 1 + PickWeighted([0.32f, 0.38f, 0.2f, 0.1f]);
        for (var i = 0; i < patches; i++)
        {
            TryAround(Pick(BigGrass), middle, i == 0 ? 0f : 0.8f, 4.5f, GrassLayer, Between(0f, MathF.Tau), 1, NoDecals, ST14Ground.Grass);
        }

        var reach = 1.6f + patches * 0.9f;
        for (var i = _random.Next(2, 4 + patches); i > 0; i--)
        {
            TryAround(Mounds, middle, reach * 0.4f, reach + 1.6f, PlantLayer);
        }

        // ferns grow at the edge of the grass, half out of it
        for (var i = PickWeighted([0.35f, 0.45f, 0.2f]); i > 0; i--)
        {
            GrowFern(Pick(Ferns), middle, reach);
        }

        for (var i = PickWeighted([0.45f, 0.4f, 0.15f]); i > 0; i--)
        {
            GrowFern(Pick(SmallFerns), middle, reach + 0.5f);
        }

        for (var i = _random.Next(3, 6 + patches); i > 0; i--)
        {
            TryAround(Chance(0.55f) ? Reeds : Tufts, middle, reach * 0.5f, reach + 2f, PlantLayer);
        }

        if (Chance(0.18f))
            TryAround(Bush, middle, reach * 0.5f, reach + 1.5f, PlantLayer, Between(0f, MathF.Tau));
        if (Chance(_style.Cacti * 4f))
            PlantCactus("ST14CactusSmall", middle, 1f, reach + 1.5f);
        if (Chance(_style.Cacti * 1.5f))
            PlantCactus("ST14CactusLarge", middle, 1.5f, reach + 2.5f);
        for (var i = _random.Next(0, 3); i > 0; i--)
        {
            TryAround(Stones, middle, reach * 0.6f, reach + 2f, StoneLayer);
        }
    }

    private void GrowFern(string id, Vector2 middle, float reach)
    {
        var mask = ST14SectorShapes.Get(id).Drawn;
        for (var tries = 0; tries < 12; tries++)
        {
            var at = middle + Direction(Between(0f, MathF.Tau)) * new Vector2(1f, 0.72f) * Between(0.4f, reach + 1f);
            var x = (int) MathF.Round(at.X * PerTile - mask.X - mask.Width / 2f);
            var y = (int) MathF.Round(at.Y * PerTile - mask.Y - mask.Height / 2f);
            if (_canvas.Overlap(mask, x, y, ST14Ground.Grass) < 0.45f && TryDecal(id, at, PlantLayer, 0, NoDecals & ~ST14Ground.Grass))
                return;
        }
    }

    private void PlantCactus(string id, Vector2 middle, float from, float to)
    {
        var shape = ST14SectorShapes.Get(id);
        for (var tries = 0; tries < 12; tries++)
        {
            var tile = ST14SectorLayout.Tile(middle + Direction(Between(0f, MathF.Tau)) * new Vector2(1f, 0.72f) * Between(from, to));
            if (_canvas.Fits(shape.Drawn.Grown(1), tile.X * PerTile, tile.Y * PerTile, NoDecals | ST14Ground.Open) &&
                _canvas.Fits(shape.Solid.Grown(WalkGap), tile.X * PerTile, tile.Y * PerTile, ST14Ground.Solid))
            {
                Put(id, tile, _plants);
                return;
            }
        }
    }

    private readonly List<ST14PlannedEntity> _plants = new();

    private void CrackGround(Vector2 middle)
    {
        TryDecal(Pick(Cracks), middle, SandLayer);
        for (var i = PickWeighted([0.45f, 0.37f, 0.18f]); i > 0; i--)
        {
            TryAround(Cracks, middle, 1.6f, 4.6f, SandLayer);
        }

        if (Chance(0.5f))
            TryAround(Stones, middle, 1f, 3.5f, StoneLayer);
    }

    /// <summary>
    /// Drifts of light sand run one after another the way the wind lays them, slanting down to the east or to the west
    /// </summary>
    private void DriftSand(Vector2 middle)
    {
        var wind = Chance(0.7f) ? Between(-0.75f, 0.1f) : MathF.PI + Between(-0.1f, 0.6f);
        var at = middle;
        for (var i = _random.Next(3, 8); i > 0; i--)
        {
            var id = Pick(Dunes);
            var first = at == middle;
            var angle = wind + Between(-0.8f, 0.8f) + (Chance(0.2f) ? MathF.PI / 2f : 0f);
            if (!TryAround(id, at, first ? 0f : 0.8f, 3.4f, SandLayer, angle))
                continue;

            var mask = ST14SectorShapes.Get(id).Drawn;
            at = _plan.Decals[^1].Position + new Vector2(mask.X + mask.Width / 2f, mask.Y + mask.Height / 2f) / PerTile;
        }
    }

    private void ScatterScree(Vector2 middle)
    {
        if (Chance(0.45f))
            TryDecal(Pick(BigFlats), middle, StoneLayer);

        for (var i = _random.Next(1, 4); i > 0; i--)
        {
            TryAround(Flats, middle, 0.4f, 4f, StoneLayer);
        }

        for (var i = _random.Next(2, 7); i > 0; i--)
        {
            TryAround(Stones, middle, 0.8f, 4.5f, StoneLayer);
        }
    }

    /// <summary>
    /// Single stones and tufts between the groups
    /// </summary>
    private void Strew(float count)
    {
        for (var i = 0; i < count; i++)
        {
            var at = new Vector2(Between(0f, Size), Between(0f, Size));
            if (!IsGround(at))
                continue;

            var (ids, layer) = PickWeighted([0.56f, 0.2f, 0.12f, 0.08f, 0.04f]) switch
            {
                0 => (Stones, StoneLayer),
                1 => (Tufts, PlantLayer),
                2 => (Reeds, PlantLayer),
                3 => (Mounds, PlantLayer),
                _ => (SmallFerns, PlantLayer),
            };
            TryDecal(Pick(ids), at, layer, 3);
        }
    }

    /// <summary>
    /// No stretch of floor is left empty: where nothing lies within a few tiles comes something that suits the place
    /// </summary>
    private void FillBareGround()
    {
        const float bare = 2.7f;

        MeasureClearance(NoDecals);
        for (var y = 1; y < Size; y += 2)
        {
            for (var x = 1; x < Size; x += 2)
            {
                if (ClearanceAt(x, y) < bare || Chance(0.12f))
                    continue;

                var at = new Vector2(x + Between(-0.6f, 0.6f), y + Between(-0.6f, 0.6f));
                var kind = PickWeighted(
                [
                    _style.Dunes * Field(x, y, 42f, 4),
                    _style.Cracks * Field(x, y, 38f, 6),
                    _style.Scree * Field(x, y, 36f, 1),
                    _style.Grass * Field(x, y, 34f, 5) * 0.6f,
                ]);
                var done = kind switch
                {
                    0 => TryDecal(Pick(Dunes), at, SandLayer),
                    1 => TryDecal(Pick(Cracks), at, SandLayer),
                    2 => TryDecal(Pick(Flats), at, StoneLayer),
                    _ => TryDecal(Pick(Mounds), at, PlantLayer),
                };
                if (done)
                    NoteDecal(at);
            }
        }
    }

    private void NoteDecal(Vector2 at)
    {
        const int reach = 5 * Fine;
        var cx = (int) (at.X * Fine);
        var cy = (int) (at.Y * Fine);
        for (var y = Math.Max(0, cy - reach); y < Math.Min(FineSide, cy + reach); y++)
        {
            for (var x = Math.Max(0, cx - reach); x < Math.Min(FineSide, cx + reach); x++)
            {
                var distance = MathF.Max(0f, MathF.Sqrt((x - cx) * (x - cx) * 0.35f + (y - cy) * (y - cy)) / Fine - 0.5f);
                _clearance[y * FineSide + x] = MathF.Min(_clearance[y * FineSide + x], distance);
            }
        }
    }

    #endregion
}
