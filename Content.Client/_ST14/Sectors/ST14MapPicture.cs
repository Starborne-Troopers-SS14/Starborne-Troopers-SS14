using System.Linq;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// The picture of one sector on the battle map. It is painted square by square and only where something has changed, so a
/// frame never takes long for it. Beside the full one there are two smaller ones: seen from afar the thin lines of the full
/// one would flicker
/// </summary>
internal sealed class ST14MapPicture : IDisposable
{
    /// <summary>
    /// Paints a part of the sector, given in tiles, row by row from its top left corner
    /// </summary>
    public delegate void Brush(int left, int bottom, Vector2i size, Rgba32[] pixels);

    /// <summary>
    /// Tiles along the side of a square, and squares along the side of a sector
    /// </summary>
    private const int Square = 16;
    private const int Squares = (ST14SectorGeometry.Size + Square - 1) / Square;

    /// <summary>
    /// Every next picture is half as large
    /// </summary>
    private const int Pictures = 3;

    public static readonly TextureLoadParameters Smooth = new()
    {
        SampleParameters = new TextureSampleParameters { Filter = true },
        Srgb = true,
    };

    /// <summary>
    /// All the squares from the middle of the sector outwards
    /// </summary>
    private static readonly int[] FromTheMiddle = Enumerable.Range(0, Squares * Squares).OrderBy(square =>
    {
        var (x, y) = (square % Squares - Squares / 2, square / Squares - Squares / 2);
        return x * x + y * y;
    }).ToArray();

    private readonly Brush _brush;
    private readonly OwnedTexture[] _pictures = new OwnedTexture[Pictures];

    /// <summary>
    /// The pixels of one square for each of the pictures
    /// </summary>
    private readonly Rgba32[][] _pixels = new Rgba32[Pictures][];

    /// <summary>
    /// The squares that have to be painted anew, each once
    /// </summary>
    private readonly Queue<int> _stale = new();
    private readonly bool[] _isStale = new bool[Squares * Squares];

    public ST14MapPicture(IClyde clyde, string name, Brush brush)
    {
        _brush = brush;
        for (var i = 0; i < Pictures; i++)
        {
            var side = Square * ST14MapBrush.Scale >> i;
            _pixels[i] = new Rgba32[side * side];
            var size = new Vector2i(ST14SectorGeometry.Size, ST14SectorGeometry.Size) * ST14MapBrush.Scale / (1 << i);
            _pictures[i] = clyde.CreateBlankTexture<Rgba32>(size, $"{name}-{i}", Smooth);

            // it comes with whatever was in the memory before
            _pictures[i].SetSubImage(Vector2i.Zero, size, new ReadOnlySpan<Rgba32>(new Rgba32[size.X * size.Y]));
        }
    }

    /// <summary>
    /// There is nothing left to paint
    /// </summary>
    public bool Finished => _stale.Count == 0;

    /// <summary>
    /// The picture that fits so many pixels of the screen for a tile
    /// </summary>
    public Texture For(float zoom)
    {
        var picture = 0;
        while (picture < Pictures - 1 && zoom * (1 << picture) < ST14MapBrush.Scale * 0.6f)
        {
            picture++;
        }

        return _pictures[picture];
    }

    public void OutdateAll()
    {
        foreach (var square in FromTheMiddle)
        {
            Outdate(square);
        }
    }

    /// <summary>
    /// A tile has changed, and with it everything within <paramref name="reach"/> tiles may look different
    /// </summary>
    public void Outdate(int x, int y, int reach)
    {
        const int last = ST14SectorGeometry.Size - 1;
        for (var row = Math.Max(0, y - reach) / Square; row <= Math.Min(last, y + reach) / Square; row++)
        {
            for (var column = Math.Max(0, x - reach) / Square; column <= Math.Min(last, x + reach) / Square; column++)
            {
                Outdate(row * Squares + column);
            }
        }
    }

    private void Outdate(int square)
    {
        if (_isStale[square])
            return;

        _isStale[square] = true;
        _stale.Enqueue(square);
    }

    /// <summary>
    /// Paints the next square, false when there is none
    /// </summary>
    public bool PaintNext()
    {
        if (!_stale.TryDequeue(out var square))
            return false;

        _isStale[square] = false;
        var (left, bottom) = (square % Squares * Square, square / Squares * Square);
        var tiles = new Vector2i(Math.Min(Square, ST14SectorGeometry.Size - left), Math.Min(Square, ST14SectorGeometry.Size - bottom));
        _brush(left, bottom, tiles, _pixels[0]);

        // rows of a picture go down, rows of a map go up
        var corner = new Vector2i(left, ST14SectorGeometry.Size - bottom - tiles.Y) * ST14MapBrush.Scale;
        var size = tiles * ST14MapBrush.Scale;
        for (var i = 0; i < Pictures; i++)
        {
            if (i > 0)
            {
                Shrink(_pixels[i - 1], size, _pixels[i]);
                (corner, size) = (corner / 2, size / 2);
            }

            _pictures[i].SetSubImage(corner, size, new ReadOnlySpan<Rgba32>(_pixels[i], 0, size.X * size.Y));
        }

        return true;
    }

    /// <summary>
    /// Makes one pixel of every four, see-through ones do not count for its colour
    /// </summary>
    private static void Shrink(Rgba32[] from, Vector2i size, Rgba32[] to)
    {
        for (var y = 0; y < size.Y / 2; y++)
        {
            for (var x = 0; x < size.X / 2; x++)
            {
                var (r, g, b, alpha) = (0, 0, 0, 0);
                for (var i = 0; i < 4; i++)
                {
                    var pixel = from[(y * 2 + i / 2) * size.X + x * 2 + i % 2];
                    r += pixel.R * pixel.A;
                    g += pixel.G * pixel.A;
                    b += pixel.B * pixel.A;
                    alpha += pixel.A;
                }

                to[y * (size.X / 2) + x] = alpha == 0 ? default : new Rgba32((byte) (r / alpha), (byte) (g / alpha), (byte) (b / alpha), (byte) (alpha / 4));
            }
        }
    }

    public void Dispose()
    {
        foreach (var picture in _pictures)
        {
            picture.Dispose();
        }
    }
}
