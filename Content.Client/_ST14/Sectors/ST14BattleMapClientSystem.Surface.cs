using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// The ground of the sectors: asked from the server when a sector is first shown, painted over the next frames
/// </summary>
public sealed partial class ST14BattleMapClientSystem
{
    private readonly Dictionary<int, ST14MapPicture> _surfaces = new();
    private readonly HashSet<int> _asked = new();
    private Texture? _hillSample;
    private Texture? _rockSample;

    private void InitializeSurface()
    {
        SubscribeNetworkEvent<ST14BattleMapTerrainEvent>(OnTerrain);
    }

    private void ClearSurface()
    {
        foreach (var picture in _surfaces.Values)
        {
            picture.Dispose();
        }

        _surfaces.Clear();
        _asked.Clear();
    }

    /// <summary>
    /// The ground of a sector for a map that shows a tile <paramref name="zoom"/> pixels wide, null as long as nothing is
    /// known of it
    /// </summary>
    public Texture? SurfacePicture(int cell, float zoom)
    {
        if (_surfaces.TryGetValue(cell, out var picture))
            return picture.For(zoom);

        if (_asked.Add(cell))
            RaiseNetworkEvent(new ST14BattleMapTerrainRequestEvent(cell));

        return null;
    }

    /// <summary>
    /// The picture of the ground of a sector has no gaps
    /// </summary>
    public bool IsSurfaceFinished(int cell)
    {
        return _surfaces.TryGetValue(cell, out var picture) && picture.Finished;
    }

    private void OnTerrain(ST14BattleMapTerrainEvent ev)
    {
        if (ev.Round != _round || ST14SurfaceSheet.Unpack(ev.Ground) is not { } sheet)
            return;

        if (_surfaces.Remove(ev.Cell, out var old))
            old.Dispose();

        var picture = new ST14MapPicture(_clyde, $"st14-battle-map-{ev.Cell}", new ST14SurfacePainter(sheet, ev.Dark, ev.Cell).Paint);
        picture.OutdateAll();
        _surfaces[ev.Cell] = picture;
        Changed?.Invoke();
    }

    /// <summary>
    /// A bit of the map with a mountain on it, for the legend
    /// </summary>
    public Texture HillSample()
    {
        return _hillSample ??= SurfaceSample("hill", (_, y) => y switch
        {
            < 5 => ST14SurfaceCell.Ground,
            < 11 => ST14SurfaceCell.Face,
            < 13 => ST14SurfaceCell.Rim,
            _ => ST14SurfaceCell.Top,
        });
    }

    /// <summary>
    /// The same with a rock
    /// </summary>
    public Texture RockSample()
    {
        // how far it reaches to either side of the middle, row by row from the bottom
        var widths = new[] { 5, 6, 5, 4, 2 };
        return _rockSample ??= SurfaceSample("rock", (x, y) =>
            y >= 4 && y - 4 < widths.Length && Math.Abs(x - 7) < widths[y - 4] ? ST14SurfaceCell.Solid : ST14SurfaceCell.Ground);
    }

    /// <summary>
    /// Paints a few tiles in the middle of a sector and between two lines of the grid
    /// </summary>
    /// <param name="cellAt">What is there, by the cells from the lower left corner of the sample</param>
    private static Texture SurfaceSample(string name, Func<int, int, ST14SurfaceCell> cellAt)
    {
        const int from = 171, across = 8, around = 12;
        const int size = across * Scale;
        var sheet = new ST14SurfaceSheet();
        for (var y = -around; y < size + around; y++)
        {
            for (var x = -around; x < size + around; x++)
            {
                sheet[(from * ST14SurfaceSheet.PerTile + y) * ST14SurfaceSheet.Side + from * ST14SurfaceSheet.PerTile + x] = cellAt(x, y);
            }
        }

        var pixels = new Rgba32[size * size];
        new ST14SurfacePainter(sheet, 0f, 0).Paint(from, from, new Vector2i(across, across), pixels);
        return Sample(name, pixels, size);
    }
}
