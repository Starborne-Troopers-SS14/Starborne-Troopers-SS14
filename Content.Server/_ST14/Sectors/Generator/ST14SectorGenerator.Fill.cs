using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Closes what is still bare after everything else has its place. The largest bare spot gets something first, then the
/// next one, and what comes there suits the stretch and is not what lies next to it already. So no spot stays empty and
/// nothing is heaped up where there is enough
/// </summary>
public sealed partial class ST14SectorGenerator
{
    /// <summary>
    /// The bare spots closed in one go, by the way from their middle to the nearest thing in tiles, and the share of them
    /// that gets something: the smaller ones may stay, a little sand has to be seen
    /// </summary>
    private static readonly (float Bare, float Share)[] Rounds =
    {
        (2.6f, 1f),
        (2.1f, 1f),
        (1.75f, 1f),
        (1.5f, 1f),
        (1.3f, 1f),
        (1.1f, 0.65f),
        (0.9f, 0.3f),
    };

    private void CloseBareGround()
    {
        const int step = 2;

        var places = new List<Vector2i>();
        for (var y = 0; y < Size; y += step)
        {
            for (var x = 0; x < Size; x += step)
            {
                places.Add(new Vector2i(x, y));
            }
        }

        foreach (var (bare, share) in Rounds)
        {
            MeasureClearance(NoDecals);
            Shuffle(places);
            foreach (var place in places)
            {
                var at = new Vector2(place.X + Between(0f, step), place.Y + Between(0f, step));
                if (ClearanceAt(at.X, at.Y) < bare * 0.8f)
                    continue;

                at = MiddleOfBare(at);
                var room = ClearanceAt(at.X, at.Y);
                if (room < bare || !Chance(share))
                    continue;

                var from = _plan.Decals.Count;
                CloseSpot(at, room);
                for (var i = from; i < _plan.Decals.Count; i++)
                {
                    NoteDecal(_plan.Decals[i]);
                }
            }
        }
    }

    /// <summary>
    /// Climbs to where everything around is the furthest
    /// </summary>
    private Vector2 MiddleOfBare(Vector2 at)
    {
        const float step = 0.5f;

        var best = ClearanceAt(at.X, at.Y);
        for (var i = 0; i < 8; i++)
        {
            var next = at;
            for (var turn = 0; turn < 8; turn++)
            {
                var beside = at + Direction(turn * MathF.PI / 4f) * step;
                var clearance = ClearanceAt(beside.X, beside.Y);
                if (clearance <= best)
                    continue;

                best = clearance;
                next = beside;
            }

            if (next == at)
                break;

            at = next;
        }

        return at;
    }

    private void CloseSpot(Vector2 at, float room)
    {
        const float neighbour = 3f;

        Span<float> chances = stackalloc float[Fillers.Length];
        for (var i = 0; i < Fillers.Length; i++)
        {
            var (kind, wants, often) = Fillers[i];
            if (room < wants)
                continue;

            var suits = Suits(often, at);
            var style = kind.Thing switch
            {
                Thing.Dune => _style.Dunes,
                Thing.Crack => _style.Cracks,
                Thing.Slab or Thing.Flat or Thing.Stone => 0.5f + 0.5f * _style.Scree,
                Thing.Patch or Thing.SmallFern => _style.Grass,
                _ => 0.4f + 0.6f * _style.Reeds,
            };

            // something else than what lies there already, unless the stretch is made of it
            var near = _things[(int) kind.Thing].Nearest(at, neighbour + room) - room;
            var other = Math.Clamp(near / neighbour, 0f, 1f);
            var alike = Math.Clamp(suits / 6f, 0f, 0.9f);

            // a stone in the middle of a wide spot leaves it as bare as it was
            var size = room > 1.7f && wants < 0.7f ? 0.3f : 1f;
            chances[i] = suits * style * size * (alike + (1f - alike) * (0.15f + 0.85f * other));
        }

        for (var tries = 0; tries < 4; tries++)
        {
            var i = PickWeighted(chances);
            if (chances[i] <= 0f)
                return;

            var kind = Fillers[i].Kind;
            var done = kind.Thing == Thing.Dune && room > 1.6f
                ? CloseWithDrift(at, room)
                : LayWithCompany(kind, at + new Vector2(Between(-0.3f, 0.3f), Between(-0.2f, 0.2f)));
            if (done)
                return;

            chances[i] = 0f;
        }
    }

    private bool CloseWithDrift(Vector2 at, float room)
    {
        var before = _plan.Decals.Count;
        var wind = Wind(at);
        LayDrift(at - Direction(wind) * room * Between(0.6f, 1.1f), wind, room > 2.2f ? 3 : 2);
        return _plan.Decals.Count > before;
    }

    /// <summary>
    /// Takes a new decal into the distances without measuring everything again
    /// </summary>
    private void NoteDecal(ST14PlannedDecal decal)
    {
        const float reach = 3.2f;

        // the box around a drawing has empty corners
        const float full = 0.85f;

        var mask = ST14SectorShapes.Get(decal.Id, decal.Turn).Drawn;
        var half = HalfOf(mask);
        var middle = decal.Position + new Vector2(mask.X, mask.Y) / PerTile + half;
        half *= full;

        var fromX = Math.Max(0, (int) ((middle.X - half.X - reach) * Fine));
        var fromY = Math.Max(0, (int) ((middle.Y - half.Y - reach) * Fine));
        var toX = Math.Min(FineSide - 1, (int) ((middle.X + half.X + reach) * Fine));
        var toY = Math.Min(FineSide - 1, (int) ((middle.Y + half.Y + reach) * Fine));
        for (var y = fromY; y <= toY; y++)
        {
            var dy = MathF.Max(0f, MathF.Abs((y + 0.5f) / Fine - middle.Y) - half.Y);
            for (var x = fromX; x <= toX; x++)
            {
                var dx = MathF.Max(0f, MathF.Abs((x + 0.5f) / Fine - middle.X) - half.X);
                var distance = MathF.Sqrt(dx * dx + dy * dy);
                ref var clearance = ref _clearance[y * FineSide + x];
                if (distance < clearance)
                    clearance = distance;
            }
        }
    }
}
