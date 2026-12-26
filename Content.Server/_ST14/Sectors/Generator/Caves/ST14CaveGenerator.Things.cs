using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Everything that lies, stands, grows and hangs in a cave: what there is, and how one thing is put beside the others by
/// its real outline
/// </summary>
public sealed partial class ST14CaveGenerator
{
    private const int PerTile = ST14SectorCanvas.PerTile;

    // what the ground of the canvas means down here
    private const ST14Ground RockCell = ST14Ground.Outside;
    private const ST14Ground FaceCell = ST14Ground.Bare;
    private const ST14Ground LaneCell = ST14Ground.Open;
    private const ST14Ground ShelfCell = ST14Ground.Cracked;

    // the rim over a face: a web may be tied to it
    private const ST14Ground RimCell = ST14Ground.Grass;
    private const ST14Ground Taken = ST14Ground.Thing | ST14Ground.Decal;

    /// <summary>
    /// One drawing of a thing
    /// </summary>
    private readonly record struct Look(string Id, ST14ShapeMask Drawn, ST14ShapeMask Solid);

    /// <param name="apart">How far the same drawing keeps from itself, in tiles</param>
    /// <param name="avoid">What no part of the drawing comes over</param>
    /// <param name="decal">Lies on the floor under everything else</param>
    /// <param name="onGrid">Stands in the middle of a tile</param>
    private sealed class Kind(float apart, ST14Ground avoid, bool decal, bool onGrid, params string[] ids)
    {
        public readonly float Apart = apart;
        public readonly ST14Ground Avoid = avoid;
        public readonly bool Decal = decal;
        public readonly bool OnGrid = onGrid;
        public readonly Look[] Looks = ids.Select(id => (id, Shape: ST14SectorShapes.Get(id))).Select(s => new Look(s.id, s.Shape.Drawn, s.Shape.Solid)).ToArray();
    }

    private static string[] Numbered(string id, params int[] numbers)
    {
        return numbers.Select(n => id + n).ToArray();
    }

    private static Kind Solids(float apart, params string[] ids)
    {
        return new Kind(apart, RockCell | RimCell | Taken | ShelfCell, false, true, ids);
    }

    private static Kind Growth(float apart, params string[] ids)
    {
        return new Kind(apart, RockCell | RimCell | Taken | FaceCell, false, false, ids);
    }

    private static Kind Decal(float apart, params string[] ids)
    {
        return new Kind(apart, RockCell | RimCell | Taken | FaceCell, true, false, ids);
    }

    /// <summary>
    /// Hangs on a wall, all of it
    /// </summary>
    private static Kind Hanging(float apart, params string[] ids)
    {
        return new Kind(apart, RockCell | Taken, false, false, ids);
    }

    private static readonly Kind GreatRocks = Solids(30f, Numbered("ST14CaveBoulder", 8, 9, 11, 12, 13, 21, 22, 24, 25, 26));
    private static readonly Kind Rocks = Solids(14f, Numbered("ST14CaveBoulder", 4, 6, 7, 10, 17, 19, 20, 23));
    private static readonly Kind SmallRocks = Solids(9f, Numbered("ST14CaveBoulder", 1, 2, 3, 5, 14, 15, 16, 18));
    private static readonly Kind Heaps = Solids(16f, Numbered("ST14CaveRubble", 1, 2, 8, 9, 10, 11, 12, 18, 19, 20));
    private static readonly Kind Rubble = Growth(7f, Numbered("ST14CaveRubble", 3, 4, 5, 6, 7, 13, 14, 15, 16, 17));
    private static readonly Kind Stalagmites = Solids(14f, Numbered("ST14CaveStalagmite", 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20));
    private static readonly Kind SmallStalagmites = Solids(4f, Numbered("ST14CaveStalagmite", 1, 2, 3, 4, 5, 6, 7, 8, 9));
    private static readonly Kind BigMushrooms = Growth(2f, "ST14CaveMushroomBig1", "ST14CaveMushroomBig2");
    private static readonly Kind SmallMushrooms = Growth(1f, "ST14CaveMushroomSmall1", "ST14CaveMushroomSmall2");
    private static readonly Kind BlueShelves = new(4f, RockCell | RimCell | Taken, false, false, Numbered("ST14CaveShelfBlue", 1, 2, 3, 4, 5, 6, 7, 8));
    private static readonly Kind RedShelves = new(4f, RockCell | RimCell | Taken, false, false, Numbered("ST14CaveShelfRed", 1, 2, 3, 4, 5, 6, 7, 8));
    private static readonly Kind HangingWebs = Hanging(9f, "ST14CaveWebSwag1", "ST14CaveWebSwag2", "ST14CaveWebCurtain1", "ST14CaveWebCurtain2", "ST14CaveWebThreads1", "ST14CaveWebThreads2");
    private static readonly Kind LeftWebs = Hanging(9f, "ST14CaveWebCornerLeft1", "ST14CaveWebCornerLeft2");
    private static readonly Kind RightWebs = Hanging(9f, "ST14CaveWebCornerRight1", "ST14CaveWebCornerRight2");
    private static readonly Kind StandingWebs = new(9f, RockCell | RimCell | Taken, false, false, "ST14CaveWebStanding1", "ST14CaveWebStanding2", "ST14CaveWebSide1", "ST14CaveWebSide2");
    private static readonly Kind Holes = new(18f, RockCell | RimCell | Taken | FaceCell | ShelfCell | LaneCell, false, true, Numbered("ST14CavePit", 5, 6, 7, 8, 13, 14, 15, 16));

    private static readonly Kind Reeds = Decal(0f, "_ST14CaveReedsGreen", "_ST14CaveReedsGreen", "_ST14CaveReedsRed");
    private static readonly Kind Tufts = Decal(0f, "_ST14CaveTuftWhite", "_ST14CaveTuftWhite", "_ST14CaveTuftOrange");
    private static readonly Kind WhiteFlowers = Decal(2f, Numbered("_ST14CaveFlowerWhite", 1, 2, 3, 4, 5, 6));
    private static readonly Kind OrangeFlowers = Decal(2f, Numbered("_ST14CaveFlowerOrange", 1, 2, 3, 4, 5, 6));
    private static readonly Kind Stones = Decal(6f, Numbered("_ST14CaveStone", 1, 3, 4, 5, 6, 7, 8, 9, 12, 13, 14, 15, 16, 17, 18, 20));
    private static readonly Kind Crumbs = Decal(4f, Numbered("_ST14CaveStone", 1, 2, 5, 7, 8, 9, 12, 13, 14, 16, 19, 20));
    private static readonly Kind BrownMarks = Decal(9f, Enumerable.Range(1, 24).Select(i => $"_ST14CaveMarkBrown{i}").ToArray());
    private static readonly Kind DarkMarks = Decal(9f, Enumerable.Range(1, 24).Select(i => $"_ST14CaveMarkDark{i}").ToArray());

    private readonly Dictionary<string, List<Vector2>> _lying = new();

    /// <summary>
    /// Something that was put down: its middle and half its width and height, in tiles
    /// </summary>
    private readonly record struct Laid(Vector2 Middle, Vector2 Half);

    /// <summary>
    /// Paints what the cave is made of
    /// </summary>
    private void PaintCave(Hollow pit)
    {
        for (var y = 0; y < Hollow.Height; y++)
        {
            for (var x = 0; x < Hollow.Width; x++)
            {
                var at = Hollow.At(x, y);
                var ground = !pit.Open[at] ? pit.IsOpen(x, y - 1) ? RimCell : RockCell
                    : pit.Void[at] ? RockCell
                    : pit.Face[at] > 0 ? FaceCell
                    : pit.Shelf[at] ? ShelfCell
                    : pit.Blocked[at] ? ST14Ground.Thing | ST14Ground.Solid
                    : pit.Lane[at] ? LaneCell
                    : ST14Ground.None;

                if (ground == ST14Ground.None)
                    continue;

                var tile = pit.Tile(x, y);
                if ((uint) tile.X < Size && (uint) tile.Y < Size)
                    _canvas.PaintTile(tile.X, tile.Y, ground);
            }
        }
    }

    /// <summary>
    /// Puts something of a kind down with its middle at a point: the drawing whose like is furthest away
    /// </summary>
    private Laid? Put(ST14CavePlan plan, Kind kind, Vector2 middle, int margin = 1, int most = 5)
    {
        var order = kind.Looks
            .Select(look => (Look: look, Fresh: Freshness(kind, look, middle) + Between(0f, 0.35f)))
            .Where(l => l.Fresh >= 0f)
            .OrderByDescending(l => l.Fresh)
            .Take(most);

        foreach (var (look, _) in order)
        {
            if (PutLook(plan, kind, look, middle, margin) is { } laid)
                return laid;
        }

        return null;
    }

    private float Freshness(Kind kind, Look look, Vector2 at)
    {
        if (kind.Apart <= 0f || !_lying.TryGetValue(look.Id, out var spots))
            return 1f;

        var nearest = spots.Min(s => (s - at).Length());
        return nearest < kind.Apart ? -1f : MathF.Min(1f, nearest / (kind.Apart * 4f));
    }

    private Laid? PutLook(ST14CavePlan plan, Kind kind, Look look, Vector2 middle, int margin)
    {
        var mask = look.Drawn;
        var x = (int) MathF.Round(middle.X * PerTile - mask.X - mask.Width / 2f);
        var y = (int) MathF.Round(middle.Y * PerTile - mask.Y - mask.Height / 2f);
        if (kind.OnGrid)
        {
            x = (int) MathF.Round(x / (float) PerTile) * PerTile;
            y = (int) MathF.Round(y / (float) PerTile) * PerTile;
        }

        if (!_canvas.Fits(mask, x, y, kind.Avoid) || margin > 0 && !_canvas.Fits(mask.Grown(margin), x, y, Taken))
            return null;

        // what stops a walker stands on the floor, off the ways
        if (look.Solid.Cells.Length > 0 && !_canvas.Fits(look.Solid, x, y, RockCell | RimCell | FaceCell | ShelfCell | LaneCell | ST14Ground.Solid))
            return null;

        var laid = new Laid(new Vector2(x + mask.X + mask.Width / 2f, y + mask.Y + mask.Height / 2f) / PerTile, new Vector2(mask.Width, mask.Height) / (2f * PerTile));
        _canvas.Paint(mask, x, y, kind.Decal ? ST14Ground.Decal : ST14Ground.Thing);
        _canvas.Paint(look.Solid, x, y, ST14Ground.Solid);
        if (kind.Decal)
        {
            plan.Decals.Add(new ST14PlannedDecal(look.Id, new Vector2(x, y) / PerTile, 1));
        }
        else
        {
            var tile = new Vector2i((int) MathF.Floor(x / (float) PerTile), (int) MathF.Floor(y / (float) PerTile));
            plan.Entities.Add(new ST14PlannedEntity(look.Id, tile) { Shift = new Vector2(x, y) / PerTile - (Vector2) tile });
        }

        if (!_lying.TryGetValue(look.Id, out var spots))
            _lying[look.Id] = spots = new List<Vector2>();

        spots.Add(laid.Middle);
        return laid;
    }

    /// <summary>
    /// Puts something beside a thing, as near to it as there is room
    /// </summary>
    private Laid? PutBeside(ST14CavePlan plan, Kind kind, Laid beside, float reach, int margin = 1, float from = 0f, float to = MathF.Tau)
    {
        for (var tries = 0; tries < 5; tries++)
        {
            var angle = Between(from, to);
            var way = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            for (var distance = 0.2f; distance <= reach; distance += 0.25f)
            {
                if (Put(plan, kind, beside.Middle + way * (beside.Half + new Vector2(distance)), margin, 2) is { } laid)
                    return laid;
            }
        }

        return null;
    }

    /// <summary>
    /// A bunch: each next one beside one of those that lie there, wider than it is deep
    /// </summary>
    private int Bunch(ST14CavePlan plan, Kind kind, Vector2 at, int count, float near, float far)
    {
        var members = new List<Vector2>();
        for (var tries = 0; tries < count * 7 && members.Count < count; tries++)
        {
            var spot = at;
            if (members.Count > 0)
            {
                var angle = Between(0f, MathF.Tau);
                spot = Pick(members) + new Vector2(MathF.Cos(angle), MathF.Sin(angle) * 0.75f) * Between(near, far);
            }
            else if (tries > 0)
            {
                spot += new Vector2(Between(-1f, 1f), Between(-0.8f, 0.8f));
            }

            if (Put(plan, kind, spot, 0) is { } laid)
                members.Add(laid.Middle);
        }

        return members.Count;
    }
}
