using System.Linq;
using System.Numerics;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// The drawings everything small on the ground of a sector is made of, and which of them belong together
/// </summary>
internal static class ST14SectorLooks
{
    // the later ones are drawn over the earlier ones
    private const int SandLayer = 0;
    private const int TrackLayer = 1;
    private const int StoneLayer = 2;
    private const int GrassLayer = 3;
    private const int PlantLayer = 4;

    private const int PerTile = ST14SectorShapes.CellsPerTile;

    /// <summary>
    /// What a drawing stands for
    /// </summary>
    public enum Thing : byte
    {
        Dune,
        Crack,
        Track,
        Slab,
        Flat,
        Stone,
        Patch,
        Mound,
        Tuft,
        Reed,
        Fern,
        SmallFern,
        Bush,
        Cactus,
        Rock,
        Pit,
    }

    /// <summary>
    /// A drawing the way it is laid
    /// </summary>
    /// <param name="Turn">Quarter turns counter-clockwise</param>
    public readonly record struct Look(string Id, int Turn, ST14ShapeMask Mask);

    /// <summary>
    /// Drawings of the same thing, any of them can take the place of another
    /// </summary>
    public sealed class Kind
    {
        public readonly Thing Thing;
        public readonly int Layer;
        public readonly Look[] Looks;

        /// <summary>
        /// The same drawing never comes nearer to itself than this, in tiles
        /// </summary>
        public readonly float Apart;

        /// <summary>
        /// No more of them than this gather within <see cref="Crowd"/> tiles. About as many as on a map laid by hand:
        /// however different the drawings, a heap of the same thing looks the same
        /// </summary>
        public readonly int Most;

        /// <summary>
        /// And no more than this of one and the same drawing within <see cref="Sight"/> tiles, whichever way it is turned
        /// </summary>
        public readonly int Copies;

        public Kind(Thing thing, int layer, float apart, int most, int copies, IEnumerable<string> ids, params int[] turns)
        {
            Thing = thing;
            Layer = layer;
            Apart = apart;
            Most = most;
            Copies = copies;
            Looks = ids.SelectMany(id => turns.Prepend(0).Select(turn => new Look(id, turn, ST14SectorShapes.Get(id, turn).Drawn))).ToArray();
        }
    }

    /// <summary>
    /// How far around a place the things of one kind and the copies of one drawing are counted, in tiles. The second is
    /// about what a player has on the screen
    /// </summary>
    public const float Crowd = 4.5f;
    public const float Sight = 8f;

    public static readonly Kind Dunes = new(Thing.Dune, SandLayer, 5.5f, 15, 4, Numbered("_ST14FloorDecalDune", 1, 10), 2);
    public static readonly Kind Cracks = new(Thing.Crack, SandLayer, 5f, 6, 4, Numbered("_ST14FloorDecalCrack", 1, 3), 1, 2, 3);
    public static readonly Kind Slabs = new(Thing.Slab, StoneLayer, 7f, 2, 2, Numbered("_ST14FloorDecalFlatRock", 1, 2));
    public static readonly Kind Flats = new(Thing.Flat, StoneLayer, 4f, 6, 4, Numbered("_ST14FloorDecalFlatRock", 3, 5));
    public static readonly Kind Stones = new(Thing.Stone, StoneLayer, 2.2f, 18, 6, Numbered("_ST14SmallRockDecal", 1, 10));
    public static readonly Kind Patches = new(Thing.Patch, GrassLayer, 3.2f, 6, 4, Numbered("_ST14VegetationGrassPatch", 1, 3));
    public static readonly Kind Mounds = new(Thing.Mound, PlantLayer, 3.2f, 8, 3,
        Numbered("_ST14VegetationGrassMound", 1, 4).Concat(["_ST14VegetationGrassPatch4", "_ST14VegetationShrub2", "_ST14VegetationShrub3"]));
    public static readonly Kind Tufts = new(Thing.Tuft, PlantLayer, 2.6f, 11, 4, Numbered("_ST14VegetationGrassPiece", 1, 7));
    public static readonly Kind Reeds = new(Thing.Reed, PlantLayer, 1.5f, 10, 5, Numbered("_ST14VegetationReeds", 1, 4));
    public static readonly Kind Ferns = new(Thing.Fern, PlantLayer, 3.6f, 3, 2, ["_ST14VegetationFernGreen", "_ST14VegetationFernRed"]);
    public static readonly Kind SmallFerns = new(Thing.SmallFern, PlantLayer, 3.6f, 3, 2, ["_ST14VegetationSmallFernGreen", "_ST14VegetationSmallFernRed"]);
    public static readonly Kind Bushes = new(Thing.Bush, PlantLayer, 9f, 1, 1, ["_ST14VegetationShrub1"]);

    private static string[] Numbered(string prefix, int first, int count)
    {
        return Enumerable.Range(first, count).Select(i => prefix + i).ToArray();
    }

    /// <summary>
    /// What lies against what and how many of it, read off a map laid by hand: a stone at the edge of a slab, a mound
    /// beside the reeds, grass with ferns growing out of it. Hardly anything there lies on its own
    /// </summary>
    public static readonly Dictionary<Thing, (Kind Kind, float Count)[]> Company = new()
    {
        [Thing.Slab] = [(Flats, 0.9f), (Stones, 2.6f), (Dunes, 0.3f), (Cracks, 0.2f), (Tufts, 0.2f), (Mounds, 0.16f), (Reeds, 0.16f)],
        [Thing.Flat] = [(Stones, 1.2f), (Dunes, 0.2f), (Flats, 0.12f), (Tufts, 0.18f), (Reeds, 0.1f)],
        [Thing.Crack] = [(Stones, 0.5f), (Dunes, 0.35f), (Flats, 0.15f), (Tufts, 0.08f)],
        [Thing.Dune] = [(Stones, 0.45f), (Flats, 0.12f), (Mounds, 0.14f), (Reeds, 0.1f), (Tufts, 0.05f)],
        [Thing.Stone] = [(Stones, 0.25f), (Mounds, 0.1f), (Reeds, 0.12f)],
        [Thing.Patch] = [(Mounds, 1f), (Reeds, 0.8f), (Stones, 0.8f), (Tufts, 0.4f), (SmallFerns, 0.5f), (Flats, 0.3f)],
        [Thing.Mound] = [(Reeds, 0.55f), (Tufts, 0.45f), (Stones, 0.5f), (Mounds, 0.2f), (SmallFerns, 0.06f)],
        [Thing.Tuft] = [(Mounds, 0.4f), (Tufts, 0.45f), (Reeds, 0.45f)],
        [Thing.Reed] = [(Mounds, 0.4f), (Reeds, 0.5f), (Tufts, 0.35f), (Stones, 0.35f)],
        [Thing.Rock] = [(Slabs, 0.24f), (Flats, 1.1f), (Stones, 2.4f), (Mounds, 0.25f), (Reeds, 0.2f), (SmallFerns, 0.12f)],
    };

    #region Drifts

    /// <summary>
    /// The tips of a drift against its middle: one drift goes on where the last one ends, so together they make one long
    /// wave
    /// </summary>
    public static readonly (Look Look, Vector2 West, Vector2 East, float Lead)[] DriftTips = Dunes.Looks.Select(look =>
    {
        var (west, east) = (Tip(look.Mask, look.Mask.X, 2), Tip(look.Mask, look.Mask.X + look.Mask.Width - 2, 2));
        var way = east - west;
        return (look, west, east, MathF.Atan2(way.Y, way.X));
    }).ToArray();

    private static Vector2 Tip(ST14ShapeMask mask, int from, int columns)
    {
        var sum = Vector2.Zero;
        var count = 0;
        foreach (var (x, y) in mask.Cells)
        {
            if (x < from || x >= from + columns)
                continue;

            sum += new Vector2(x + 0.5f, y + 0.5f);
            count++;
        }

        return (sum / count - new Vector2(mask.X + mask.Width / 2f, mask.Y + mask.Height / 2f)) / PerTile;
    }

    #endregion

    #region Footprints

    /// <summary>
    /// Where the steps leave a decal, in pixels from its bottom left corner, and which way they head there, in degrees
    /// </summary>
    private readonly record struct TrackEnd(float X, float Y, float Angle);

    private static readonly (string Id, float Weight, TrackEnd[] Ends)[] TrackKinds =
    {
        ("_ST14FloorDecalFootprint1", 0.25f, [new(33, 35, 180), new(119, 15, -30), new(83, 70, 90), new(83, 5, -100)]),
        ("_ST14FloorDecalFootprint2", 0.55f, [new(38, 68, 160), new(98, 76, 85), new(104, 2, -87), new(115, 39, 10)]),
        ("_ST14FloorDecalFootprint3", 0.7f, [new(14, 34, 178), new(85, 76, 95), new(137, 29, 30), new(139, 4, -12)]),
        ("_ST14FloorDecalFootprint4", 0.7f, [new(18, 75, 165), new(137, 66, 55), new(137, 44, 25), new(33, 5, 185), new(104, 2, -87)]),
        ("_ST14FloorDecalFootprint5", 1f, [new(25, 70, 165), new(129, 8, -25)]),
        ("_ST14FloorDecalFootprint6", 0.9f, [new(29, 56, 150), new(38, 25, 192), new(122, 42, 8), new(125, 33, 12), new(116, 19, -60)]),
        ("_ST14FloorDecalFootprint7", 1f, [new(18, 39, 190), new(136, 28, -20)]),
        ("_ST14FloorDecalFootprint8", 0.8f, [new(57, 51, 165), new(47, 26, 212), new(90, 46, 5), new(106, 31, 0)]),
    };

    private const float PixelsPerTile = 32f;

    /// <summary>
    /// The middle of the frame footprints are drawn in, in pixels: they are turned round that
    /// </summary>
    private const float TrackMiddleX = 77f;
    private const float TrackMiddleY = 38.5f;

    public static readonly Kind Tracks = new(Thing.Track, TrackLayer, 6f, 9, 3, TrackKinds.Select(t => t.Id), 1, 2, 3);

    /// <summary>
    /// The ends of every look of <see cref="Tracks"/>, in tiles from its corner and in radians, turned with it
    /// </summary>
    public static readonly (Vector2 At, float Angle)[][] TrackEnds = Tracks.Looks.Select(look =>
        TrackKinds.First(t => t.Id == look.Id).Ends.Select(end =>
        {
            var (x, y) = (end.X - TrackMiddleX, end.Y - TrackMiddleY);
            (x, y) = look.Turn switch
            {
                1 => (-y, x),
                2 => (-x, -y),
                3 => (y, -x),
                _ => (x, y),
            };
            return (new Vector2(x + TrackMiddleX, y + TrackMiddleY) / PixelsPerTile, (end.Angle + 90f * look.Turn) * MathF.PI / 180f);
        }).ToArray()).ToArray();

    public static readonly float[] TrackWeights = Tracks.Looks.Select(look => TrackKinds.First(t => t.Id == look.Id).Weight).ToArray();

    #endregion
}
