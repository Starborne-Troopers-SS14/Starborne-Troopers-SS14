using System.Numerics;
using Robust.Client.Graphics;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    /// <summary>
    /// ST14: tiles of the world on the screen across and down, at the usual zoom. A narrow window cuts the sides of the
    /// picture off, a wide one has black bars at them
    /// </summary>
    public Vector2 TilesShown()
    {
        var picture = (Vector2) GetDrawBox().Size;
        if (picture.X <= 0 || picture.Y <= 0)
            return Vector2.Zero;

        return Vector2.Min(picture, PixelSize) / picture * ViewportSize / EyeManager.PixelsPerMeter;
    }
}
