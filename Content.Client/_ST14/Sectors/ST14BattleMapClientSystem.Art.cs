using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// The pictures of the battle map that are the same for every sector: the hatching of the ones seen only from afar and the
/// shade at the edges of the view
/// </summary>
public sealed partial class ST14BattleMapClientSystem
{
    private Texture? _hatch;
    private Texture? _vignette;

    /// <summary>
    /// The shape of a sector filled with slanted lines, white to be tinted with the colour of its owner
    /// </summary>
    public Texture Hatch()
    {
        if (_hatch != null)
            return _hatch;

        const int size = 256;
        using var image = new Image<Rgba32>(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var tile = (new Vector2(x, size - 1 - y) + new Vector2(0.5f)) / size * ST14SectorGeometry.Size;
                var distance = ST14MapBrush.EdgeDistance(tile);
                if (distance < 0f)
                    continue;

                var edge = Math.Clamp(distance / 14f, 0f, 1f);
                var stripe = (x + y) % 12 < 3;
                var alpha = (stripe ? 0.16f : 0.04f) + (1f - edge) * 0.22f;
                image[x, y] = new Rgba32(255, 255, 255, (byte) (alpha * 255));
            }
        }

        _hatch = Texture.LoadFromImage(image, "st14-battle-map-hatch", ST14MapPicture.Smooth);
        return _hatch;
    }

    /// <summary>
    /// Black growing at the corners, laid over the whole view
    /// </summary>
    public Texture Vignette()
    {
        if (_vignette != null)
            return _vignette;

        const int size = 64;
        using var image = new Image<Rgba32>(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var at = (new Vector2(x, y) + new Vector2(0.5f)) / size * 2 - Vector2.One;
                var far = Math.Clamp((at.Length() - 0.55f) / 0.85f, 0f, 1f);
                image[x, y] = new Rgba32(0, 0, 0, (byte) (far * far * 200));
            }
        }

        _vignette = Texture.LoadFromImage(image, "st14-battle-map-vignette", ST14MapPicture.Smooth);
        return _vignette;
    }
}
