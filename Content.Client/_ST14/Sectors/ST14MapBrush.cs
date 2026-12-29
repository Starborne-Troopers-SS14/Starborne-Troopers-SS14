using System.Numerics;
using Content.Shared._ST14.Sectors;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// What both maps of a sector are painted with, the one of its ground and the one of its caves: the same grain, the same
/// soft hills, the same light outline
/// </summary>
internal static class ST14MapBrush
{
    /// <summary>
    /// Pixels of a picture along the side of a tile: a tunnel is only a few tiles wide
    /// </summary>
    public const int Scale = 2;

    /// <summary>
    /// The outline of rock in light brass
    /// </summary>
    public static readonly Vector3 Rim = new(214, 184, 128);

    /// <summary>
    /// Tiles from one line of the grid of the map to the next
    /// </summary>
    public const int Grid = 10;

    /// <summary>
    /// Tiles over which the edge of a sector sinks into the dark
    /// </summary>
    private const float Edge = 12f;

    public static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            var h = (uint) (x * 374761393 + y * 668265263 + seed * 982451653);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float) 0xFFFFFF;
        }
    }

    private static float Noise(Vector2 at, int seed)
    {
        var x = (int) MathF.Floor(at.X);
        var y = (int) MathF.Floor(at.Y);
        var fx = at.X - x;
        var fy = at.Y - y;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);

        var bottom = float.Lerp(Hash(x, y, seed), Hash(x + 1, y, seed), fx);
        var top = float.Lerp(Hash(x, y + 1, seed), Hash(x + 1, y + 1, seed), fx);
        return float.Lerp(bottom, top, fy);
    }

    /// <summary>
    /// Soft hills from 0 to 1, others for every seed
    /// </summary>
    public static float Relief(Vector2 tile, int seed)
    {
        return Noise(tile / 34f, seed) * 0.7f + Noise(tile / 11f, seed + 7) * 0.3f;
    }

    /// <summary>
    /// How far a point of a sector is from its border, in tiles
    /// </summary>
    public static float EdgeDistance(Vector2 tile)
    {
        const float sin = 0.8660254f;
        var local = Vector2.Abs(tile - ST14SectorGeometry.Center);
        return ST14SectorGeometry.Apothem - MathF.Max(local.X, local.X * 0.5f + local.Y * sin);
    }

    /// <summary>
    /// How light the map is so far from the border
    /// </summary>
    public static float EdgeLight(float distance)
    {
        return 0.6f + 0.4f * Math.Clamp(distance / Edge, 0f, 1f);
    }

    public static Rgba32 Pixel(Vector3 color, float alpha = 1f)
    {
        color = Vector3.Clamp(color, Vector3.Zero, new Vector3(255));
        return new Rgba32((byte) color.X, (byte) color.Y, (byte) color.Z, (byte) (alpha * 255));
    }
}
