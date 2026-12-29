using System.Numerics;
using Content.Shared._ST14.Sectors;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// Paints the ground of one sector like the caves under it, only warm where those are cold: calm sand in the colour of what
/// lies on it, mountains cut out of it with their faces to the viewer, everything else that stops a soldier as small heaps
/// </summary>
internal sealed class ST14SurfacePainter
{
    /// <summary>
    /// Pixels of the picture along the side of a tile: every cell of the sheet is one
    /// </summary>
    private const int Scale = ST14SurfaceSheet.PerTile;

    /// <summary>
    /// The colour of bare sand
    /// </summary>
    private static readonly Vector3 Sand = new(188, 156, 108);

    /// <summary>
    /// What covers the ground, by <see cref="ST14SurfaceCover"/>: the colour it gives the map, the share of a usual sector it
    /// covers, how fast the colour of a whole sector turns when there is more of it than usual, and the same for a place in
    /// the sector against the rest of it
    /// </summary>
    private static readonly (Vector3 Color, float Usual, float Turn, float Tinge)[] Covers =
    {
        (new Vector3(212, 183, 126), 0.069f, 1.1f, 0.055f), // dunes
        (new Vector3(198, 132, 78), 0.052f, 1.6f, 0.045f), // cracks
        (new Vector3(150, 144, 132), 0.091f, 3.2f, 0.08f), // stone
        (new Vector3(152, 151, 95), 0.047f, 1.7f, 0.075f), // green
    };

    /// <summary>
    /// The same for tar and holes, those only count for the whole sector
    /// </summary>
    private static readonly (Vector3 Color, float Usual, float Turn) Dark = (new Vector3(98, 78, 62), 0.0017f, 0.62f);

    private static readonly Vector3 HighGround = new(222, 194, 148);
    private static readonly Vector3 TopDark = new(126, 101, 78);
    private static readonly Vector3 TopLight = new(144, 117, 91);
    private static readonly Vector3 RimLight = new(236, 209, 156);
    private static readonly Vector3 RimDark = new(92, 68, 53);
    private static readonly Vector3 FaceTop = new(124, 94, 71);
    private static readonly Vector3 FaceFoot = new(76, 56, 45);
    private static readonly Vector3 SolidLight = new(150, 122, 96);
    private static readonly Vector3 Solid = new(104, 81, 65);
    private static readonly Vector3 SolidDark = new(74, 56, 46);

    /// <summary>
    /// Cells from the rim down to where a face is darkest, and from its foot to the end of its shadow
    /// </summary>
    private const int FaceDepth = 9;
    private const int Shadow = 5;

    /// <summary>
    /// Cells to either side a face is compared with to see which way it is turned
    /// </summary>
    private const int Aside = 2;

    private readonly ST14SurfaceSheet _sheet;
    private readonly int _seed;

    /// <summary>
    /// The colour of the sector, and what every square of it adds to that
    /// </summary>
    private readonly Vector3 _color;
    private readonly Vector3[] _tinges = new Vector3[ST14SurfaceSheet.Squares * ST14SurfaceSheet.Squares];

    // by column, for the row being painted: how far down a face it is, and how far below the foot of one
    private int[] _down = [];
    private int[] _below = [];
    private Vector3[] _ground = [];

    public ST14SurfacePainter(ST14SurfaceSheet sheet, float dark, int seed)
    {
        _sheet = sheet;
        _seed = seed;

        var shares = new float[Covers.Length];
        const float squares = 2f * 1.7320508f * ST14SectorGeometry.Apothem * ST14SectorGeometry.Apothem / (ST14SurfaceSheet.SquareTiles * ST14SurfaceSheet.SquareTiles);
        for (var i = 0; i < _tinges.Length * Covers.Length; i++)
        {
            shares[i % Covers.Length] += CoverOf(i / Covers.Length, i % Covers.Length) / squares;
        }

        _color = Mix(shares, dark);
        for (var i = 0; i < _tinges.Length; i++)
        {
            for (var cover = 0; cover < Covers.Length; cover++)
            {
                var more = (CoverOf(i, cover) - shares[cover]) / Covers[cover].Usual;
                _tinges[i] += (Covers[cover].Color - Sand) * (MathF.Min(more, 4f) * Covers[cover].Tinge);
            }
        }
    }

    private float CoverOf(int square, int cover)
    {
        return _sheet.GetCover(square % ST14SurfaceSheet.Squares, square / ST14SurfaceSheet.Squares, (ST14SurfaceCover) cover);
    }

    /// <summary>
    /// The colour of a sector by what there is more of than anywhere else
    /// </summary>
    private static Vector3 Mix(float[] shares, float dark)
    {
        var (color, whole) = (Vector3.Zero, 0f);
        for (var i = 0; i < shares.Length; i++)
        {
            Add(Covers[i].Color, (shares[i] / Covers[i].Usual - 1f) * Covers[i].Turn);
        }

        Add(Dark.Color, (dark / Dark.Usual - 1f) * Dark.Turn);
        return whole > 1f ? color / whole : color + Sand * (1f - whole);

        void Add(Vector3 what, float much)
        {
            if (much <= 0f)
                return;

            color += what * much;
            whole += much;
        }
    }

    /// <summary>
    /// Paints a part of the sector, given in tiles, row by row from its top left corner
    /// </summary>
    public void Paint(int left, int bottom, Vector2i size, Rgba32[] pixels)
    {
        var (width, height) = (size.X * Scale, size.Y * Scale);
        var (fromX, topY) = (left * Scale, (bottom + size.Y) * Scale - 1);
        if (_down.Length < width + 2 * Aside)
        {
            _down = new int[width + 2 * Aside];
            _below = new int[width + 2 * Aside];
            _ground = new Vector3[size.X];
        }

        // what comes down into this part from above it
        Array.Clear(_down);
        Array.Fill(_below, Shadow);
        for (var y = topY + FaceDepth; y > topY; y--)
        {
            GoDown(fromX, y, width);
        }

        for (var row = 0; row < height; row++)
        {
            var y = topY - row;
            GoDown(fromX, y, width);
            if (row % Scale == 0)
                MixGround(left, y / Scale, size.X);

            for (var x = 0; x < width; x++)
            {
                pixels[row * width + x] = PixelAt(x, fromX + x, y);
            }
        }
    }

    /// <summary>
    /// Goes on to the row below
    /// </summary>
    private void GoDown(int fromX, int y, int width)
    {
        // the light comes from the upper left, so a shadow drifts to the right on its way
        var drift = y % 2 == 0 ? 1 : 0;
        for (var i = width + 2 * Aside - 1; i >= 0; i--)
        {
            var isFace = _sheet.Get(fromX + i - Aside, y) == ST14SurfaceCell.Face;
            _below[i] = isFace ? 0 : Math.Min(Shadow, _below[Math.Max(0, i - drift)] + 1);
            _down[i] = isFace ? Math.Min(FaceDepth, _down[i] + 1) : 0;
        }
    }

    /// <summary>
    /// The colour of the open ground for a row of tiles
    /// </summary>
    private void MixGround(int left, int y, int count)
    {
        var fy = (y + 0.5f) / ST14SurfaceSheet.SquareTiles;
        var row = (int) fy;
        var (below, beside, above) = Weights(fy - row);
        for (var i = 0; i < count; i++)
        {
            var tile = new Vector2(left + i + 0.5f, y + 0.5f);
            var fx = tile.X / ST14SurfaceSheet.SquareTiles;
            var column = (int) fx;
            var (west, middle, east) = Weights(fx - column);

            // a smooth curve through the squares around
            var color = _color + Line(row - 1) * below + Line(row) * beside + Line(row + 1) * above;
            _ground[i] = color * (0.95f + 0.1f * ST14MapBrush.Relief(tile, _seed));

            Vector3 Line(int square)
            {
                return Tinge(column - 1, square) * west + Tinge(column, square) * middle + Tinge(column + 1, square) * east;
            }
        }
    }

    private static (float, float, float) Weights(float at)
    {
        return (0.5f * (1f - at) * (1f - at), 0.5f + at * (1f - at), 0.5f * at * at);
    }

    private Vector3 Tinge(int x, int y)
    {
        return _tinges[Math.Clamp(y, 0, ST14SurfaceSheet.Squares - 1) * ST14SurfaceSheet.Squares + Math.Clamp(x, 0, ST14SurfaceSheet.Squares - 1)];
    }

    /// <param name="column">Which one of the part being painted</param>
    private Rgba32 PixelAt(int column, int x, int y)
    {
        var cell = _sheet.Get(x, y);
        var depth = cell == ST14SurfaceCell.Nothing ? -1f : ST14MapBrush.EdgeDistance(new Vector2(x + 0.5f, y + 0.5f) / Scale);
        if (depth < 0f)
            return default;

        var color = cell switch
        {
            ST14SurfaceCell.Top => TopAt(x, y),
            ST14SurfaceCell.Rim => IsLowBeside(x, y) ? RimDark : RimLight,
            ST14SurfaceCell.Face => FaceAt(column, x),
            ST14SurfaceCell.Solid => SolidAt(x, y),
            _ => GroundAt(cell, column, x, y),
        };

        var grain = 0.978f + 0.044f * ST14MapBrush.Hash(x, y, _seed);
        return ST14MapBrush.Pixel(color * grain * ST14MapBrush.EdgeLight(depth));
    }

    /// <summary>
    /// Hatched like the rock around the caves
    /// </summary>
    private Vector3 TopAt(int x, int y)
    {
        var color = Vector3.Lerp(TopDark, TopLight, ST14MapBrush.Relief(new Vector2(x, y) / Scale, _seed));
        return (x - y & 7) < 2 ? color * 0.84f : color;
    }

    /// <summary>
    /// Darker towards the foot, with cracks from top to bottom. Turned to the south-west a face has more light than turned to
    /// the south-east
    /// </summary>
    private Vector3 FaceAt(int column, int x)
    {
        var (left, here, right) = (_down[column], _down[column + Aside], _down[column + 2 * Aside]);
        var turn = left > 0 && right > 0 ? Math.Clamp(right - left, -4, 4) : 0;
        return Vector3.Lerp(FaceTop, FaceFoot, here / (float) FaceDepth) * (0.9f + 0.2f * ST14MapBrush.Hash(x, 0, _seed)) * (1f - 0.03f * turn);
    }

    /// <summary>
    /// A heap with the light on top of it
    /// </summary>
    private Vector3 SolidAt(int x, int y)
    {
        var above = _sheet.Get(x, y + 1) == ST14SurfaceCell.Solid;
        var below = _sheet.Get(x, y - 1) == ST14SurfaceCell.Solid;
        return above == below ? Solid : below ? SolidLight : SolidDark;
    }

    private Vector3 GroundAt(ST14SurfaceCell cell, int column, int x, int y)
    {
        var color = _ground[column / Scale];
        if (cell != ST14SurfaceCell.Ground)
        {
            color = Vector3.Lerp(color, HighGround, (cell - ST14SurfaceCell.Ground) / 6f);

            // the line of height at the edge of the step
            if (IsLower(x + 1, y, cell) || IsLower(x - 1, y, cell) || IsLower(x, y + 1, cell) || IsLower(x, y - 1, cell))
                color *= 0.88f;
        }

        if (_below[column + Aside] < Shadow)
            color *= 0.64f + 0.36f * (_below[column + Aside] - 1) / Shadow;

        if (_sheet.Get(x, y + 1) == ST14SurfaceCell.Solid)
            color *= 0.8f;
        else if (_sheet.Get(x - 1, y) == ST14SurfaceCell.Solid)
            color *= 0.88f;

        const int grid = ST14MapBrush.Grid * Scale;
        return x % grid == 0 || y % grid == 0 ? color * 0.92f : color;
    }

    private bool IsLower(int x, int y, ST14SurfaceCell than)
    {
        var cell = _sheet.Get(x, y);
        return cell != ST14SurfaceCell.Nothing && cell < than;
    }

    /// <summary>
    /// Whether a cliff falls off right beside this part of its edge
    /// </summary>
    private bool IsLowBeside(int x, int y)
    {
        return IsLower(x + 1, y, ST14SurfaceCell.Rise) || IsLower(x - 1, y, ST14SurfaceCell.Rise) ||
               IsLower(x, y + 1, ST14SurfaceCell.Rise) || IsLower(x, y - 1, ST14SurfaceCell.Rise);
    }
}
