using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// Paints the caves: cold pale floor cut into dark hatched rock, so nobody takes them for the sand above. The faces of
/// the walls stand over the floor like they do in the game, chasms are black with a glowing rim
/// </summary>
public sealed partial class ST14BattleMapClientSystem
{
    /// <summary>
    /// Pixels of the picture along the side of a tile: a tunnel is only a few tiles wide
    /// </summary>
    internal const int CaveScale = 2;

    /// <summary>
    /// How far from a tile the picture depends on it: a wall is drawn darker towards its foot
    /// </summary>
    private const int CaveReach = 5;

    /// <summary>
    /// Tiles over which the edge of the sector sinks into the dark
    /// </summary>
    private const float CaveEdge = 12f;

    private static readonly Vector3 CaveRockDark = new(46, 42, 42);
    private static readonly Vector3 CaveRockLight = new(70, 64, 62);
    private static readonly Vector3 CaveFaceTop = new(116, 101, 88);
    private static readonly Vector3 CaveFaceFoot = new(72, 61, 56);
    private static readonly Vector3 CaveFloorDark = new(126, 129, 122);
    private static readonly Vector3 CaveFloorLight = new(164, 163, 151);
    private static readonly Vector3 CaveExit = new(236, 224, 184);
    private static readonly Vector3 ChasmDark = new(9, 6, 9);
    private static readonly Vector3 ChasmLine = new(78, 25, 20);
    private static readonly Vector3 ChasmRim = new(226, 96, 54);
    private static readonly Vector3 UnseenBack = new(20, 22, 25);
    private static readonly Vector3 UnseenLine = new(66, 74, 84);

    private static readonly Vector2[] EdgeNormals = Enumerable.Range(0, 6).Select(ST14SectorGeometry.EdgeNormal).ToArray();

    private readonly Dictionary<ST14UndergroundTile, Texture> _caveSamples = new();
    private Texture? _unseenLines;

    /// <summary>
    /// Slanted lines without a seam, white to be tinted: they mean that nobody has been there
    /// </summary>
    public Texture UnseenLines()
    {
        if (_unseenLines != null)
            return _unseenLines;

        const int size = 24, period = 12;
        using var image = new Image<Rgba32>(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                // two pixels wide with soft edges
                var alpha = ((x + y) % period) switch { 1 or 2 => 1f, 0 or 3 => 0.4f, _ => 0f };
                image[x, y] = new Rgba32(255, 255, 255, (byte) (alpha * 255));
            }
        }

        return _unseenLines = Texture.LoadFromImage(image, "st14-battle-map-unseen", new TextureLoadParameters
        {
            SampleParameters = new TextureSampleParameters { Filter = true, WrapMode = TextureWrapMode.Repeat },
            Srgb = true,
        });
    }

    /// <summary>
    /// A bit of the map with nothing but one kind of tile on it, for the legend
    /// </summary>
    public Texture CaveSample(ST14UndergroundTile tile)
    {
        if (_caveSamples.TryGetValue(tile, out var known))
            return known;

        // in the middle of the sector and between two lines of the grid
        const int from = 171, across = 8;
        var sheet = new ST14UndergroundSheet();
        for (var y = from - CaveReach; y < from + across + CaveReach; y++)
        {
            for (var x = from - CaveReach; x < from + across + CaveReach; x++)
            {
                sheet.Set(ST14UndergroundSheet.At(x, y), tile);
            }
        }

        const int size = across * CaveScale;
        var pixels = new Rgba32[size * size];
        PaintCaves(sheet, 0, from, from, new Vector2i(across, across), pixels);
        using var image = new Image<Rgba32>(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                image[x, y] = tile != ST14UndergroundTile.Unknown ? pixels[y * size + x] : Pixel((x + y) % (size / 2) < size / 8 ? UnseenLine : UnseenBack);
            }
        }

        return _caveSamples[tile] = Texture.LoadFromImage(image, $"st14-battle-map-caves-{tile}", Smooth);
    }

    /// <summary>
    /// Paints a part of the level under a sector, row by row from its top left corner. What nobody has seen stays
    /// see-through
    /// </summary>
    internal static void PaintCaves(ST14UndergroundSheet sheet, int cell, int left, int bottom, Vector2i size, Rgba32[] pixels)
    {
        var width = size.X * CaveScale;
        for (var y = 0; y < size.Y; y++)
        {
            for (var x = 0; x < size.X; x++)
            {
                PaintTile(sheet, cell, left + x, bottom + y, pixels, ((size.Y - y) * CaveScale - 1) * width + x * CaveScale, width);
            }
        }
    }

    /// <param name="corner">The lower left pixel of the tile</param>
    private static void PaintTile(ST14UndergroundSheet sheet, int cell, int x, int y, Rgba32[] pixels, int corner, int width)
    {
        var tile = sheet.Get(x, y);
        var middle = new Vector2(x + 0.5f, y + 0.5f);
        var depth = tile == ST14UndergroundTile.Unknown ? 0f : CaveEdgeDistance(middle);

        // the same for all of the tile: the light, and what lies around it
        var light = 0.6f + 0.4f * Math.Clamp(depth / CaveEdge, 0f, 1f);
        var alpha = IsAtTheEnd(sheet, x, y) ? 0.5f : 1f;
        var color = tile switch
        {
            ST14UndergroundTile.Rock => Vector3.Lerp(CaveRockDark, CaveRockLight, Relief(middle, cell)),
            ST14UndergroundTile.Floor => Vector3.Lerp(CaveFloorDark, CaveFloorLight, Relief(middle, cell)) * FloorShade(sheet, x, y),
            ST14UndergroundTile.Exit => CaveExit,
            _ => Vector3.Zero,
        };

        for (var sy = 0; sy < CaveScale; sy++)
        {
            for (var sx = 0; sx < CaveScale; sx++)
            {
                ref var pixel = ref pixels[corner - sy * width + sx];
                var (px, py) = (x * CaveScale + sx, y * CaveScale + sy);
                if (tile == ST14UndergroundTile.Unknown || depth < 1f && CaveEdgeDistance(new Vector2(px + 0.5f, py + 0.5f) / CaveScale) < 0f)
                {
                    pixel = default;
                    continue;
                }

                var beside = sheet.Get(x + (sx == 0 ? -1 : 1), y);
                var over = sheet.Get(x, y + (sy == 0 ? -1 : 1));
                var grain = 1f + (Hash(px, py, cell) - 0.5f) * 0.07f;
                pixel = Pixel(CavePixel(sheet, tile, color, x, y, px, py, beside, over, cell) * grain * light, alpha);
            }
        }
    }

    private static Vector3 CavePixel(ST14UndergroundSheet sheet, ST14UndergroundTile tile, Vector3 color, int x, int y, int px, int py,
        ST14UndergroundTile beside, ST14UndergroundTile over, int cell)
    {
        switch (tile)
        {
            case ST14UndergroundTile.Rock:
                // hatched like the rock of the surface, its border drawn in light brass
                if ((px - py & 7) < 2)
                    color *= 0.72f;

                return IsHollow(beside) || IsHollow(over) ? Vector3.Lerp(color, Rim, 0.7f) : color;

            case ST14UndergroundTile.Wall:
                return Vector3.Lerp(CaveFaceTop, CaveFaceFoot, FaceDepth(sheet, x, y, py % CaveScale)) * (1f + (Hash(px, 0, cell) - 0.5f) * 0.14f);

            case ST14UndergroundTile.Chasm:
                return IsWalkable(beside) || IsWalkable(over) ? ChasmRim : (px + py) % 6 < 2 ? ChasmLine : ChasmDark;

            case ST14UndergroundTile.Floor:
                // the grid of the map, every ten tiles like above
                return px % (10 * CaveScale) == 0 || py % (10 * CaveScale) == 0 ? color * 0.88f : color;

            default:
                return color;
        }
    }

    /// <summary>
    /// How far a point of a sector is from its border, in tiles
    /// </summary>
    private static float CaveEdgeDistance(Vector2 tile)
    {
        var local = tile - ST14SectorGeometry.Center;
        var far = 0f;
        foreach (var normal in EdgeNormals)
        {
            far = MathF.Max(far, Vector2.Dot(local, normal));
        }

        return ST14SectorGeometry.Apothem - far;
    }

    private static bool IsHollow(ST14UndergroundTile tile)
    {
        return tile is not (ST14UndergroundTile.Rock or ST14UndergroundTile.Unknown);
    }

    private static bool IsWalkable(ST14UndergroundTile tile)
    {
        return tile is ST14UndergroundTile.Floor or ST14UndergroundTile.Exit;
    }

    /// <summary>
    /// Whether nothing is known on one side of a tile: what has been seen ends softly
    /// </summary>
    private static bool IsAtTheEnd(ST14UndergroundSheet sheet, int x, int y)
    {
        return sheet.Get(x - 1, y) == ST14UndergroundTile.Unknown || sheet.Get(x + 1, y) == ST14UndergroundTile.Unknown ||
               sheet.Get(x, y - 1) == ST14UndergroundTile.Unknown || sheet.Get(x, y + 1) == ST14UndergroundTile.Unknown;
    }

    /// <summary>
    /// How far down the face of a wall a pixel is, 0 at the rim of the rock and 1 at the foot
    /// </summary>
    private static float FaceDepth(ST14UndergroundSheet sheet, int x, int y, int sy)
    {
        const float highest = 4f;
        for (var up = 1; up <= CaveReach; up++)
        {
            if (sheet.Get(x, y + up) == ST14UndergroundTile.Rock)
                return Math.Clamp((up - (sy + 0.5f) / CaveScale) / highest, 0f, 1f);
        }

        // a ledge, it leans against nothing
        return 0.35f;
    }

    /// <summary>
    /// The floor is darker beside the walls
    /// </summary>
    private static float FloorShade(ST14UndergroundSheet sheet, int x, int y)
    {
        var near = 0;
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (sheet.Get(x + dx, y + dy) is ST14UndergroundTile.Rock or ST14UndergroundTile.Wall)
                    near++;
            }
        }

        return 1f - 0.3f * Math.Min(near, 4) / 4f;
    }
}
