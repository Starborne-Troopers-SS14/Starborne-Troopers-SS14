using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// The caves in the mountains: an arch takes the place of two straight pieces of a face, and the cave is dug under the
/// mountain behind it, on the level below. Most have a second arch in another face. The queens of the hive sit in the
/// caves furthest from where the troopers land, and since they may land along any edge the caves lie all over the sector
/// </summary>
public sealed partial class ST14SectorGenerator
{
    public const string CaveEntrance = "ST14CaveEntrance";

    /// <summary>
    /// How far apart two arches are at least, in tiles
    /// </summary>
    private const float CavesApart = 62f;

    /// <summary>
    /// Free ground in front of an arch, in tiles
    /// </summary>
    private const float CaveYard = 4f;

    /// <summary>
    /// Places tried before the sector is content with fewer caves than it should have
    /// </summary>
    private const int CaveTries = 40;

    private void OpenCaves()
    {
        var seed = unchecked(_plan.Seed * 31 + 17);
        var ground = new ST14CaveGenerator(seed);
        var places = CavePlaces();
        for (var tries = 0; tries < CaveTries && _plan.Caves.Count < _style.Caves && places.Count > 0; tries++)
        {
            // the place furthest from the caves there are, the first one anywhere
            var at = _plan.Caves.Count == 0
                ? Pick(places)
                : places.MaxBy(p => MathF.Min(110f, NearestCave(p)) + Between(0f, 14f));

            places.Remove(at);
            if (NearestCave(at) < CavesApart || DigCave(ground, places, at) is not { } cave)
                continue;

            _plan.Caves.Add(cave);
            foreach (var entrance in cave.Entrances)
            {
                places.Remove(entrance);
                for (var i = 0; i < 2; i++)
                {
                    _plan.Entities.Remove(new ST14PlannedEntity(Wall + "FaceFront", entrance + new Vector2i(2 * i, 0)));
                }

                _plan.Entities.Add(new ST14PlannedEntity(CaveEntrance, entrance));
                _canvas.PaintDisc(entrance.X + 2f, entrance.Y - 2f, CaveYard, ST14Ground.Open);
            }
        }

        _plan.Tunnels = ST14CaveGenerator.Connect(_plan.Caves, seed);
    }

    /// <summary>
    /// A cave with a second way out of it when another face stands right for one: with a single one the hive could be shut
    /// in by a squad or two in front of the arch
    /// </summary>
    private static ST14CavePlan? DigCave(ST14CaveGenerator ground, List<Vector2i> places, Vector2i at)
    {
        const int most = 4;
        const float wanted = 32f;
        foreach (var other in places.Where(p => ST14CaveGenerator.Joins(at, p)).OrderBy(p => MathF.Abs(((Vector2) (p - at)).Length() - wanted)).Take(most).ToList())
        {
            if (ground.Dig(at, other) is { } both)
                return both;
        }

        return ground.Dig(at);
    }

    private float NearestCave(Vector2i at)
    {
        return _plan.Caves.SelectMany(c => c.Entrances).Select(e => ((Vector2) (e - at)).Length()).DefaultIfEmpty(float.MaxValue).Min();
    }

    /// <summary>
    /// Straight stretches of a face wide enough for an arch, with ground before them that can be walked to
    /// </summary>
    private List<Vector2i> CavePlaces()
    {
        var faces = _plan.Entities.Where(e => e.Id == Wall + "FaceFront").Select(e => e.Tile).ToHashSet();
        return faces
            .Where(at => faces.Contains(at + new Vector2i(2, 0)) && IsYard(at))
            .OrderBy(at => at.Y * Size + at.X)
            .ToList();

        bool IsYard(Vector2i at)
        {
            // the cave needs room behind the arch
            if (ST14SectorLayout.EdgeDepth(at.X + 2, at.Y + 30) < 20f)
                return false;

            for (var y = at.Y - 5; y < at.Y; y++)
            {
                for (var x = at.X; x < at.X + 4; x++)
                {
                    if ((uint) x >= Size || (uint) y >= Size || y < at.Y - 1 && !_reached[y * Size + x])
                        return false;
                }
            }

            return true;
        }
    }
}
