namespace Content.Shared._ST14.Sectors;

/// <summary>
/// What a cell of the ground of a sector is on the battle map
/// </summary>
public enum ST14SurfaceCell : byte
{
    /// <summary>
    /// The sector does not reach there
    /// </summary>
    Nothing,

    Ground,

    /// <summary>
    /// High ground. It falls away from the edge of a cliff in three steps, the highest one lies against it
    /// </summary>
    Slope,
    Rise,
    Height,

    /// <summary>
    /// The top of a hill with cliffs all round it, nobody gets up there
    /// </summary>
    Top,

    /// <summary>
    /// The edge of a cliff. From behind there is no more to see of it
    /// </summary>
    Rim,

    /// <summary>
    /// The sheer side of a cliff
    /// </summary>
    Face,

    /// <summary>
    /// Whatever else stops a soldier: a rock, a cactus, a wall. The map does not say what it is
    /// </summary>
    Solid,
}

/// <summary>
/// What small things the ground is covered with. The map takes its colours from them
/// </summary>
public enum ST14SurfaceCover : byte
{
    /// <summary>
    /// Dunes
    /// </summary>
    Drift,
    Crack,

    /// <summary>
    /// Bare rock, rubble and boulders
    /// </summary>
    Stone,
    Green,
}

/// <summary>
/// The ground of a sector on the battle map: what every quarter of a tile is, and how much of everything small lies in
/// every square of the grid of the map. The server reads it off the sector once, every client paints its map from it
/// </summary>
public sealed class ST14SurfaceSheet
{
    /// <summary>
    /// Cells along the side of a tile, and along the side of a sector
    /// </summary>
    public const int PerTile = 2;
    public const int Side = ST14SectorGeometry.Size * PerTile;

    /// <summary>
    /// Tiles along the side of a square, and squares along the side of a sector
    /// </summary>
    public const int SquareTiles = 10;
    public const int Squares = (ST14SectorGeometry.Size + SquareTiles - 1) / SquareTiles;
    public const int Covers = (int) ST14SurfaceCover.Green + 1;

    /// <summary>
    /// The largest share of a square that is told apart from all of it, and in how many steps the shares are kept
    /// </summary>
    private const float MostCover = 0.5f;
    private const int CoverSteps = 15;

    private readonly ST14SurfaceCell[] _cells = new ST14SurfaceCell[Side * Side];
    private readonly byte[] _cover = new byte[Squares * Squares * Covers];

    public ST14SurfaceCell this[int at]
    {
        get => _cells[at];
        set => _cells[at] = value;
    }

    public ST14SurfaceCell Get(int x, int y)
    {
        return (uint) x < Side && (uint) y < Side ? _cells[y * Side + x] : ST14SurfaceCell.Nothing;
    }

    /// <summary>
    /// The share of a square something covers, from 0 to 1
    /// </summary>
    public float GetCover(int x, int y, ST14SurfaceCover cover)
    {
        var step = _cover[(y * Squares + x) * Covers + (int) cover];
        return MostCover * step * step / (CoverSteps * CoverSteps);
    }

    /// <summary>
    /// There is little of most things, so the steps are finer for the small shares
    /// </summary>
    public void SetCover(int x, int y, ST14SurfaceCover cover, float share)
    {
        var step = MathF.Round(MathF.Sqrt(Math.Clamp(share / MostCover, 0f, 1f)) * CoverSteps);
        _cover[(y * Squares + x) * Covers + (int) cover] = (byte) step;
    }

    #region Packing

    // cells of one kind in a row are one byte: the kind in its lower half, how many of them follow the first in the upper
    // one. Should that be full, the rest of the number comes after it, seven bits in a byte
    private const int KindBits = 4;
    private const int KindMask = (1 << KindBits) - 1;
    private const int LongRun = 15;

    /// <summary>
    /// The sheet in as few bytes as it takes: the cells row by row from the bottom left, then the squares
    /// </summary>
    public byte[] Pack()
    {
        var data = new List<byte>();
        for (var at = 0; at < _cells.Length;)
        {
            var from = at;
            var cell = _cells[at];
            while (at < _cells.Length && _cells[at] == cell)
            {
                at++;
            }

            var more = at - from - 1;
            data.Add((byte) ((int) cell | Math.Min(more, LongRun) << KindBits));
            if (more < LongRun)
                continue;

            for (more -= LongRun; more > 0x7F; more >>= 7)
            {
                data.Add((byte) (more & 0x7F | 0x80));
            }

            data.Add((byte) more);
        }

        for (var i = 0; i < _cover.Length; i += 2)
        {
            data.Add((byte) (_cover[i] | _cover[i + 1] << 4));
        }

        return data.ToArray();
    }

    /// <summary>
    /// The sheet that was packed into these bytes, null when it was none
    /// </summary>
    public static ST14SurfaceSheet? Unpack(byte[] data)
    {
        var sheet = new ST14SurfaceSheet();
        var read = 0;
        for (var at = 0; at < sheet._cells.Length;)
        {
            if (read >= data.Length)
                return null;

            var cell = (ST14SurfaceCell) (data[read] & KindMask);
            var more = data[read++] >> KindBits;
            for (var shift = 0; more >= LongRun; shift += 7)
            {
                if (read >= data.Length || shift > 21)
                    return null;

                more += (data[read] & 0x7F) << shift;
                if (data[read++] <= 0x7F)
                    break;
            }

            if (cell > ST14SurfaceCell.Solid || more >= sheet._cells.Length - at)
                return null;

            Array.Fill(sheet._cells, cell, at, more + 1);
            at += more + 1;
        }

        if (data.Length - read != sheet._cover.Length / 2)
            return null;

        for (var i = 0; i < sheet._cover.Length; i += 2)
        {
            sheet._cover[i] = (byte) (data[read] & 0xF);
            sheet._cover[i + 1] = (byte) (data[read++] >> 4);
        }

        return sheet;
    }

    #endregion
}
