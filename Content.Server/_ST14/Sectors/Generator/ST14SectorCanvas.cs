using Content.Shared._ST14.Sectors;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// What is already on a cell of the ground, and what must not come there
/// </summary>
[Flags]
public enum ST14Ground : byte
{
    None = 0,

    /// <summary>
    /// Outside the hexagon or in the storm
    /// </summary>
    Outside = 1 << 0,

    /// <summary>
    /// The sprite of a rock, a wall, a pit or a big plant
    /// </summary>
    Thing = 1 << 1,

    /// <summary>
    /// A decal
    /// </summary>
    Decal = 1 << 2,

    /// <summary>
    /// Nobody walks here
    /// </summary>
    Solid = 1 << 3,

    /// <summary>
    /// Low grass: a fern or a reed may grow out of it
    /// </summary>
    Grass = 1 << 4,

    /// <summary>
    /// Kept open: no rocks, cliffs or pits
    /// </summary>
    Open = 1 << 5,

    /// <summary>
    /// Kept bare: no decals
    /// </summary>
    Bare = 1 << 6,

    /// <summary>
    /// Cracked ground: the thin ends of two cracks may run into each other
    /// </summary>
    Cracked = 1 << 7,
}

/// <summary>
/// The ground of a sector in cells of an eighth of a tile. Things are tried on it by their real outline, so they come to
/// lie side by side like the pieces a mapper lays by hand
/// </summary>
public sealed class ST14SectorCanvas
{
    public const int PerTile = ST14SectorShapes.CellsPerTile;
    public const int Side = ST14SectorGeometry.Size * PerTile;

    private readonly ST14Ground[] _cells = new ST14Ground[Side * Side];

    public ST14Ground this[int x, int y] => (uint) x < Side && (uint) y < Side ? _cells[y * Side + x] : ST14Ground.Outside;

    /// <summary>
    /// The outline put at an anchor (in cells) covers nothing of <paramref name="avoid"/>
    /// </summary>
    public bool Fits(ST14ShapeMask mask, int x, int y, ST14Ground avoid)
    {
        if (x + mask.X < 0 || y + mask.Y < 0 || x + mask.X + mask.Width > Side || y + mask.Y + mask.Height > Side)
            return false;

        foreach (var (dx, dy) in mask.Cells)
        {
            if ((_cells[(y + dy) * Side + x + dx] & avoid) != 0)
                return false;
        }

        return true;
    }

    /// <summary>
    /// The share of the outline that lies on <paramref name="what"/>
    /// </summary>
    public float Overlap(ST14ShapeMask mask, int x, int y, ST14Ground what)
    {
        var count = 0;
        foreach (var (dx, dy) in mask.Cells)
        {
            if ((this[x + dx, y + dy] & what) != 0)
                count++;
        }

        return count / (float) Math.Max(1, mask.Cells.Length);
    }

    public void Paint(ST14ShapeMask mask, int x, int y, ST14Ground what)
    {
        foreach (var (dx, dy) in mask.Cells)
        {
            Paint(x + dx, y + dy, what);
        }
    }

    public void Paint(int x, int y, ST14Ground what)
    {
        if ((uint) x < Side && (uint) y < Side)
            _cells[y * Side + x] |= what;
    }

    public void Wipe(ST14Ground what)
    {
        for (var i = 0; i < _cells.Length; i++)
        {
            _cells[i] &= ~what;
        }
    }

    public void PaintTile(int x, int y, ST14Ground what)
    {
        for (var cy = y * PerTile; cy < (y + 1) * PerTile; cy++)
        {
            for (var cx = x * PerTile; cx < (x + 1) * PerTile; cx++)
            {
                Paint(cx, cy, what);
            }
        }
    }

    /// <summary>
    /// Paints a disc, in tiles
    /// </summary>
    public void PaintDisc(float x, float y, float radius, ST14Ground what)
    {
        var r = radius * PerTile;
        var cx = x * PerTile;
        var cy = y * PerTile;
        for (var j = (int) MathF.Floor(cy - r); j <= cy + r; j++)
        {
            for (var i = (int) MathF.Floor(cx - r); i <= cx + r; i++)
            {
                var dx = i + 0.5f - cx;
                var dy = j + 0.5f - cy;
                if (dx * dx + dy * dy <= r * r)
                    Paint(i, j, what);
            }
        }
    }
}
