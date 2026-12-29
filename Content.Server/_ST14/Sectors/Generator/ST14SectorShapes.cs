using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// A shape in cells of an eighth of a tile, counted from the anchor of the thing: the bottom left corner of the tile an
/// entity stands on, the position of a decal
/// </summary>
public sealed class ST14ShapeMask
{
    /// <summary>
    /// The box around the shape
    /// </summary>
    public readonly int X;
    public readonly int Y;
    public readonly int Width;
    public readonly int Height;

    /// <summary>
    /// Every cell of the shape, from the anchor
    /// </summary>
    public readonly (int X, int Y)[] Cells;

    /// <summary>
    /// How large the shape is and where its middle is from the anchor, in tiles
    /// </summary>
    public float Area => Cells.Length / (float) (ST14SectorShapes.CellsPerTile * ST14SectorShapes.CellsPerTile);
    public Vector2 Middle => new Vector2(X + Width / 2f, Y + Height / 2f) / ST14SectorShapes.CellsPerTile;

    private readonly Dictionary<int, ST14ShapeMask> _grown = new();

    /// <param name="rows">Rows from the bottom up as hex numbers of the same length, the lowest bit is the leftmost cell</param>
    public ST14ShapeMask(int x, int y, int width, int height, string rows)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;

        var cells = new List<(int, int)>();
        var digits = (width + 3) / 4;
        for (var row = 0; row < height; row++)
        {
            var bits = Convert.ToUInt64(rows.Substring(row * digits, digits), 16);
            for (var column = 0; column < width; column++)
            {
                if ((bits >> column & 1) != 0)
                    cells.Add((x + column, y + row));
            }
        }

        Cells = cells.ToArray();
    }

    private ST14ShapeMask(HashSet<(int X, int Y)> cells)
    {
        Cells = cells.ToArray();
        if (Cells.Length == 0)
            return;

        X = Cells.Min(c => c.X);
        Y = Cells.Min(c => c.Y);
        Width = Cells.Max(c => c.X) - X + 1;
        Height = Cells.Max(c => c.Y) - Y + 1;
    }

    /// <summary>
    /// The shape with everything within <paramref name="margin"/> cells of it
    /// </summary>
    public ST14ShapeMask Grown(int margin)
    {
        if (margin <= 0)
            return this;

        lock (_grown)
        {
            if (_grown.TryGetValue(margin, out var grown))
                return grown;

            var cells = new HashSet<(int, int)>();
            foreach (var (x, y) in Cells)
            {
                for (var dy = -margin; dy <= margin; dy++)
                {
                    for (var dx = -margin; dx <= margin; dx++)
                    {
                        if (dx * dx + dy * dy <= margin * margin)
                            cells.Add((x + dx, y + dy));
                    }
                }
            }

            return _grown[margin] = new ST14ShapeMask(cells);
        }
    }
}

/// <summary>
/// What a prototype the sector generator places looks like on the ground
/// </summary>
/// <param name="Id">The entity or decal prototype</param>
/// <param name="Turn">Quarter turns counter-clockwise it is drawn with, only decals without light and shadow have any</param>
/// <param name="Drawn">Where its sprite is opaque</param>
/// <param name="Solid">Where it stops a walker, empty for what can be walked over</param>
public sealed record ST14SectorShape(string Id, int Turn, ST14ShapeMask Drawn, ST14ShapeMask Solid);

/// <summary>
/// The outlines of everything the sector generator can put on a map. The table is written by a tool from the sprites and
/// hitboxes, because a server does not load textures: run Tools/_ST14/gen_sector_shapes.py after changing one of them
/// </summary>
public static partial class ST14SectorShapes
{
    /// <summary>
    /// Cells along the side of a tile
    /// </summary>
    public const int CellsPerTile = 8;

    private static Dictionary<(string Id, int Turn), ST14SectorShape>? _byId;

    /// <summary>
    /// Built on first use: the table is in another file of this class, so a static initializer could run before it
    /// </summary>
    private static Dictionary<(string Id, int Turn), ST14SectorShape> ById => _byId ??= Table.ToDictionary(shape => (shape.Id, shape.Turn));

    public static IReadOnlyCollection<ST14SectorShape> All => ById.Values;

    public static bool TryGet(string id, [NotNullWhen(true)] out ST14SectorShape? shape)
    {
        return ById.TryGetValue((id, 0), out shape);
    }

    public static ST14SectorShape Get(string id, int turn = 0)
    {
        return ById.TryGetValue((id, turn), out var shape)
            ? shape
            : throw new ArgumentException($"{id} turned {turn} times has no shape for the sector generator, add it to Tools/_ST14/gen_sector_shapes.py");
    }
}
