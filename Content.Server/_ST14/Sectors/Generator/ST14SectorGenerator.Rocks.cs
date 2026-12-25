using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Rocks to take cover behind and pits to stay away from
/// </summary>
public sealed partial class ST14SectorGenerator
{
    private const string ShortRocks = "ST14RockFormationShortRocks";
    private const string TarPit = "ST14TarPit";

    /// <summary>
    /// The big ones and how often each is taken
    /// </summary>
    private static readonly (string Id, float Weight)[] LargeRocks =
    {
        ("ST14RockFormation4", 3f),
        ("ST14RockFormation3Left", 1.5f),
        ("ST14RockFormation3Right", 1.5f),
        ("ST14RockFormation2Left", 1.7f),
        ("ST14RockFormation2Right", 1.7f),
        ("ST14RockFormation1", 1.8f),
    };

    /// <summary>
    /// What stands beside a big one
    /// </summary>
    private static readonly (string Id, float Weight)[] SmallRocks =
    {
        ("ST14RockFormation2Left", 1.6f),
        ("ST14RockFormation2Right", 1.6f),
        ("ST14RockFormation1", 2f),
        (ShortRocks, 1.6f),
    };

    private static readonly (string Id, float Weight)[] PitKinds =
    {
        ("ST14Pit1", 0.8f),
        ("ST14Pit2", 1f),
        ("ST14Pit3", 1.2f),
        ("ST14Pit4", 1.4f),
    };

    /// <summary>
    /// Between two solid things there is either no gap or one wide enough to walk through, in cells
    /// </summary>
    private const int WalkGap = 13;

    private const ST14Ground NoRocks = ST14Ground.Outside | ST14Ground.Thing | ST14Ground.Open;

    /// <summary>
    /// Groups of rocks per 100 tiles on ground laid by hand
    /// </summary>
    private const float RocksPer100 = 1.05f;

    private readonly List<ST14PlannedEntity> _rocks = new();
    private readonly List<ST14PlannedEntity> _pits = new();
    private readonly List<(Vector2 Middle, float Radius)> _craters = new();

    private void PlaceRocks()
    {
        foreach (var road in _roads)
        {
            foreach (var at in road)
            {
                _canvas.PaintDisc(at.X, at.Y, 1.6f, ST14Ground.Open);
            }
        }

        // a ridge that breaks off ends at a rock
        foreach (var end in _ridgeEnds)
        {
            if (Chance(0.75f))
                CoverEnd(end);
        }

        for (var i = 0; i < _style.Craters; i++)
        {
            PlaceCrater();
        }

        PlacePits();

        var groups = Reached() / 100f * RocksPer100 * _style.Rocks;
        for (var i = 0; i < groups; i++)
        {
            if (Chance(0.18f))
                PlaceSpine();
            else
                PlaceRockGroup();
        }

        FillOpenGround();
        PlaceTarPits();
    }

    private int Reached()
    {
        return _reached.Count(r => r);
    }

    private string PickKind((string Id, float Weight)[] kinds)
    {
        Span<float> weights = stackalloc float[kinds.Length];
        for (var i = 0; i < kinds.Length; i++)
        {
            weights[i] = kinds[i].Weight;
        }

        return kinds[PickWeighted(weights)].Id;
    }

    /// <summary>
    /// A rock for a tile, unlike the ones around it: there are only a few drawings, so the same one twice on the screen is
    /// seen at once
    /// </summary>
    private string PickRock((string Id, float Weight)[] kinds, Vector2i tile)
    {
        const float memory = 26f;
        const float never = 9f;

        Span<float> weights = stackalloc float[kinds.Length];
        for (var i = 0; i < kinds.Length; i++)
        {
            var (id, weight) = kinds[i];
            var (drawing, turn) = Mirror(id);
            var twin = NearestTwin(drawing, Middle(tile), memory, turn);
            weights[i] = twin < never ? 0.0001f : weight * twin / memory * twin / memory;
        }

        return kinds[PickWeighted(weights)].Id;
    }

    /// <summary>
    /// Some rocks have a mirrored brother: not the same drawing, but like it
    /// </summary>
    private static (string Drawing, int Turn) Mirror(string id)
    {
        return id.EndsWith("Left") ? (id[..^4], 0) : id.EndsWith("Right") ? (id[..^5], 1) : (id, 0);
    }

    /// <summary>
    /// Puts a solid thing on a tile unless it stands in something or leaves a gap too narrow to walk through
    /// </summary>
    private bool TryThing(string id, Vector2i tile, List<ST14PlannedEntity> list, int gap = WalkGap, ST14Ground avoid = NoRocks)
    {
        var shape = ST14SectorShapes.Get(id);
        var x = tile.X * PerTile;
        var y = tile.Y * PerTile;
        if (!_canvas.Fits(shape.Drawn, x, y, avoid) || !_canvas.Fits(shape.Solid.Grown(gap), x, y, ST14Ground.Solid))
            return false;

        Put(id, tile, list);
        return true;
    }

    private void Put(string id, Vector2i tile, List<ST14PlannedEntity> list)
    {
        var shape = ST14SectorShapes.Get(id);
        _canvas.Paint(shape.Drawn, tile.X * PerTile, tile.Y * PerTile, ST14Ground.Thing);
        _canvas.Paint(shape.Solid, tile.X * PerTile, tile.Y * PerTile, ST14Ground.Solid);
        var thing = new ST14PlannedEntity(id, tile);
        list.Add(thing);
        _plan.Entities.Add(thing);

        var (drawing, turn) = Mirror(id);
        Remember(list == _pits ? Thing.Pit : id is SmallCactus or LargeCactus ? Thing.Cactus : Thing.Rock, drawing, Middle(tile), turn);
    }

    /// <summary>
    /// The rock stands in front of the cut end, so the ridge runs into it
    /// </summary>
    private void CoverEnd(Vector2i end)
    {
        var id = Chance(0.35f) ? ShortRocks : PickRock(SmallRocks, end);
        var shape = ST14SectorShapes.Get(id);
        for (var dy = 0; dy >= -1; dy--)
        {
            var tile = end + new Vector2i(0, dy);
            var x = tile.X * PerTile;
            var y = tile.Y * PerTile;

            // it may cover the end of the ridge, nothing else
            if (_canvas.Overlap(shape.Drawn, x, y, ST14Ground.Thing) > 0.4f || !_canvas.Fits(shape.Drawn, x, y, ST14Ground.Outside | ST14Ground.Open))
                continue;

            Put(id, tile, _rocks);
            return;
        }
    }

    private void PlaceRockGroup()
    {
        for (var tries = 0; tries < 24; tries++)
        {
            var x = _random.Next(Size);
            var y = _random.Next(Size);
            var tile = new Vector2i(x, y);
            if (!_reached[y * Size + x] || !Chance(Suits(Thing.Rock, Middle(tile)) * 0.5f))
                continue;

            // groups keep their distance, inside a group they stand close
            if (_things[(int) Thing.Rock].Nearest(Middle(tile), 6.5f) < 6.5f || !TryThing(PickRock(LargeRocks, tile), tile, _rocks))
                continue;

            var more = _style.RockGroup <= 1 ? 0 : PickWeighted([0.5f, 0.32f, 0.18f]);
            for (var i = 0; i < Math.Min(more, _style.RockGroup - 1); i++)
            {
                AddBeside(tile);
            }

            return;
        }
    }

    /// <summary>
    /// A vein of hard rock that weathered out of the ground: rocks in a line, the big ones in the middle, all veins of the
    /// neighbourhood running about the same way
    /// </summary>
    private void PlaceSpine()
    {
        for (var tries = 0; tries < 24; tries++)
        {
            var middle = new Vector2(Between(0f, Size), Between(0f, Size));
            var tile = ST14SectorLayout.Tile(middle);
            if (!_reached[tile.Y * Size + tile.X] || !Chance(Suits(Thing.Rock, middle) * 0.5f) || _things[(int) Thing.Rock].Nearest(middle, 8f) < 8f)
                continue;

            if (!TryThing(PickRock(LargeRocks, tile), tile, _rocks))
                continue;

            var way = Direction(MathF.PI * Field(middle.X, middle.Y, 90f, 12) + Between(-0.25f, 0.25f));
            foreach (var side in (ReadOnlySpan<int>) [-1, 1])
            {
                var at = middle;
                for (var i = _random.Next(1, 4); i > 0; i--)
                {
                    at += way * side * Between(3.6f, 5.6f) + new Vector2(-way.Y, way.X) * Between(-0.9f, 0.9f);
                    var next = ST14SectorLayout.Tile(at);
                    if ((uint) next.X >= Size || (uint) next.Y >= Size || !_reached[next.Y * Size + next.X])
                        break;

                    TryThing(PickRock(i > 1 && Chance(0.5f) ? LargeRocks : SmallRocks, next), next, _rocks);
                }
            }

            return;
        }
    }

    private void AddBeside(Vector2i rock)
    {
        for (var tries = 0; tries < 14; tries++)
        {
            var offset = Direction(Between(0f, MathF.Tau)) * Between(3f, 6.5f);
            var tile = rock + new Vector2i((int) MathF.Round(offset.X), (int) MathF.Round(offset.Y));
            if (TryThing(PickRock(SmallRocks, tile), tile, _rocks))
                return;
        }
    }

    /// <summary>
    /// Wherever somebody would stand too far from any cover comes another rock. Where none fits right there, on a road or
    /// in the bed of a river, the second round looks further around for a place
    /// </summary>
    private void FillOpenGround()
    {
        foreach (var (reach, tries) in (ReadOnlySpan<(int, int)>) [(2, 10), (6, 40)])
        {
            MeasureClearance(ST14Ground.Solid);
            var open = new PriorityQueue<Vector2i, float>();
            for (var y = 0; y < Size; y += 2)
            {
                for (var x = 0; x < Size; x += 2)
                {
                    var far = ClearanceAt(x + 0.5f, y + 0.5f);
                    if (_reached[y * Size + x] && far > _style.Cover)
                        open.Enqueue(new Vector2i(x, y), -far);
                }
            }

            while (open.TryDequeue(out var tile, out _))
            {
                if (ClearanceAt(tile.X + 0.5f, tile.Y + 0.5f) > _style.Cover)
                    CoverSpot(tile, reach, tries);
            }
        }
    }

    private void CoverSpot(Vector2i tile, int reach, int tries)
    {
        for (var i = 0; i < tries; i++)
        {
            var at = tile + new Vector2i(_random.Next(-reach, reach + 1), _random.Next(-reach, reach + 1));
            if (!TryThing(PickRock(Chance(0.6f) && i < 10 ? LargeRocks : SmallRocks, at), at, _rocks))
                continue;

            if (Chance(0.35f))
                AddBeside(at);

            NoteCover(at);
            return;
        }
    }

    /// <summary>
    /// Takes a new rock into the distances without measuring everything again
    /// </summary>
    private void NoteCover(Vector2i rock)
    {
        const float half = 1.2f;
        var reach = (int) ((_style.Cover + 6f) * Fine);
        var cx = (int) ((rock.X + 0.5f) * Fine);
        var cy = (int) ((rock.Y + 0.9f) * Fine);
        for (var y = Math.Max(0, cy - reach); y < Math.Min(FineSide, cy + reach); y++)
        {
            for (var x = Math.Max(0, cx - reach); x < Math.Min(FineSide, cx + reach); x++)
            {
                var distance = MathF.Max(0f, MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / Fine - half);
                _clearance[y * FineSide + x] = MathF.Min(_clearance[y * FineSide + x], distance);
            }
        }
    }

    /// <summary>
    /// Whoever falls into a pit is gone, so none lies where the sides land or come out of the storm
    /// </summary>
    private bool TryPit(Vector2i tile)
    {
        if (NearSide(tile.X + 0.5f, tile.Y + 0.5f) || !TryThing(PickKind(PitKinds), tile, _pits, 18))
            return false;

        _plan.Pits++;
        return true;
    }

    /// <summary>
    /// Pits lie in the open, off the roads and away from everything somebody has to get to; a slab of rock leans over the
    /// rim of most of them
    /// </summary>
    private void PlacePits()
    {
        for (var i = 0; i < _style.Pits; i++)
        {
            for (var tries = 0; tries < 120; tries++)
            {
                var tile = new Vector2i(_random.Next(Size), _random.Next(Size));
                if (!_reached[tile.Y * Size + tile.X] || _pits.Any(p => (p.Tile - tile).LengthSquared < 26 * 26) ||
                    _plan.Points.Any(p => (p - tile).LengthSquared < 15 * 15) || Field(tile.X, tile.Y, 50f, 2) < Between(0.1f, 0.8f))
                {
                    continue;
                }

                if (!TryPit(tile))
                    continue;

                if (Chance(0.75f))
                    LeanSlab(tile);

                break;
            }
        }
    }

    /// <summary>
    /// A ring of thrown up rock around cracked ground, now and then with a hole left in the middle. Gaps in the ring lead
    /// in from all sides
    /// </summary>
    private void PlaceCrater()
    {
        for (var tries = 0; tries < 80; tries++)
        {
            var tile = new Vector2i(_random.Next(Size), _random.Next(Size));
            var radius = Between(4.5f, 8.5f);
            if (!_reached[tile.Y * Size + tile.X] || ClearanceAt(tile.X + 0.5f, tile.Y + 0.5f) < radius + 1.5f ||
                _craters.Any(c => (c.Middle - Middle(tile)).Length() < c.Radius + radius + 5f) ||
                _plan.Points.Any(p => (Middle(p) - Middle(tile)).Length() < radius + 9f) || Field(tile.X, tile.Y, 60f, 2) < Between(0f, 0.6f))
            {
                continue;
            }

            _craters.Add((Middle(tile), radius));
            _plan.Craters.Add(tile);
            if (radius > 5.5f && Chance(0.5f))
                TryPit(tile);

            // the rim stands in a few arcs, the gaps between them are the ways in
            var turn = Between(0f, MathF.Tau);
            var gaps = _random.Next(2, 4);
            var steps = (int) (MathF.Tau * radius / 1.1f);
            for (var i = 0; i < steps; i++)
            {
                var angle = MathF.Tau * i / steps;
                if (MathF.Cos(angle * gaps) > 0.72f)
                    continue;

                var at = Middle(tile) + Direction(turn + angle) * new Vector2(1f, 0.8f) * (radius + Between(-0.3f, 0.3f));
                var stone = ST14SectorLayout.Tile(at);
                TryThing(PickRock(SmallRocks, stone), stone, _rocks, 4);
            }

            // and its floor stays free of other rocks
            _canvas.PaintDisc(tile.X + 0.5f, tile.Y + 0.5f, radius * 0.72f, ST14Ground.Open);
            return;
        }
    }

    /// <summary>
    /// A slab of rock over the rim of a pit, about a third of it in the air
    /// </summary>
    private void LeanSlab(Vector2i pit)
    {
        var shape = ST14SectorShapes.Get(ShortRocks);
        var spots = new List<Vector2i>();
        for (var dx = -3; dx <= 3; dx++)
        {
            for (var dy = -2; dy <= 2; dy++)
            {
                var tile = pit + new Vector2i(dx, dy);
                if (_canvas.Overlap(shape.Drawn, tile.X * PerTile, tile.Y * PerTile, ST14Ground.Thing) is > 0.22f and < 0.45f &&
                    _canvas.Fits(shape.Drawn, tile.X * PerTile, tile.Y * PerTile, ST14Ground.Outside | ST14Ground.Open))
                {
                    spots.Add(tile);
                }
            }
        }

        if (spots.Count > 0)
            Put(ShortRocks, Pick(spots), _rocks);
    }

    private void PlaceTarPits()
    {
        for (var i = 0; i < _style.TarPits; i++)
        {
            for (var tries = 0; tries < 80; tries++)
            {
                var tile = new Vector2i(_random.Next(Size), _random.Next(Size));
                if (!_reached[tile.Y * Size + tile.X] || Field(tile.X, tile.Y, 50f, 2) < Between(0.1f, 0.8f) ||
                    !_canvas.Fits(ST14SectorShapes.Get(TarPit).Drawn.Grown(6), tile.X * PerTile, tile.Y * PerTile, NoRocks))
                {
                    continue;
                }

                Put(TarPit, tile, _pits);
                break;
            }
        }
    }
}
