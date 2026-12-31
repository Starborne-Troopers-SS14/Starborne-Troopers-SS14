using System.Numerics;
using Content.Client._ST14.MainHub.Support;
using Content.Shared._ST14.Supporter;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Supporter;

/// <summary>
/// The figurine of a character on the support screen: the picture it has in the game under a lamp, on the stand of the lobby,
/// as large as fits with a whole number of screen pixels to each of its own
/// </summary>
public sealed class ST14FigurineView : Control
{
    /// <summary>
    /// The middle of the figurine in pixels of the picture, half way between its hands and half way from the top of the
    /// helmet to the ground, and what it takes up with a little room to all sides
    /// </summary>
    private static readonly Vector2 Middle = new(31.5f, 32.5f);
    private static readonly Vector2 Taken = new(27, 38);

    /// <summary>
    /// The shadow at its feet
    /// </summary>
    private static readonly UIBox2 Shadow = new(18, 45, 45, 50);

    /// <summary>
    /// The head and shoulders
    /// </summary>
    private static readonly UIBox2 Portrait = new(21, 14, 42, 35);

    private readonly IResourceCache _cache;
    private readonly IEntityManager _entMan;
    private readonly ShaderInstance _shader;
    private readonly ShaderInstance _glow;

    private ST14FigurinePicture? _wanted;
    private ST14FigurinePicture? _shown;

    public ST14FigurineView(IResourceCache cache, IEntityManager entMan, IPrototypeManager protoMan)
    {
        _cache = cache;
        _entMan = entMan;
        _shader = protoMan.Index(ST14FigurineSystem.PictureShader).Instance();
        _glow = ST14SupportArt.Glow(protoMan);
        RectClipContent = true;
    }

    /// <summary>
    /// Null shows the bare wooden dummy
    /// </summary>
    public void SetLook(ST14FigurineLook? look)
    {
        _wanted = _entMan.System<ST14FigurineSystem>().GetPicture(look);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        // the last one stays until the next is drawn, nothing flickers when another character is picked
        if (_wanted?.Texture != null)
            _shown = _wanted;

        var size = (Vector2) PixelSize;
        var zoom = MathF.Max(1f, MathF.Floor(MathF.Min(size.X / Taken.X, size.Y / Taken.Y)));
        var corner = (size / 2 - Middle * zoom).Rounded();

        UIBox2 Place(UIBox2 box)
        {
            return new UIBox2(corner + box.TopLeft * zoom, corner + box.BottomRight * zoom);
        }

        // the light of the lamp around the figurine
        var light = new Vector2(MathF.Min(size.X, size.Y) / 2);
        handle.DrawGlow(_glow, new UIBox2(size / 2 - light, size / 2 + light), ST14SupportArt.Gold.WithAlpha(0.15f));
        handle.DrawStand(_cache, _glow, Place(Shadow).Center, 30 * zoom, ST14SupportArt.Rim);

        if (_shown?.Texture is not { } picture)
            return;

        handle.DrawShadow(_cache, Place(Shadow), 0.6f);
        handle.UseShader(_shader);
        handle.DrawTextureRect(picture, Place(UIBox2.FromDimensions(Vector2.Zero, ST14FigurineSystem.PictureSize)));
        handle.UseShader(null);
    }

    /// <summary>
    /// The head and shoulders in the middle of a box in pixels, nothing until the picture is there
    /// </summary>
    public static void DrawPortrait(DrawingHandleScreen handle, ShaderInstance shader, ST14FigurinePicture? picture, UIBox2 room)
    {
        if (picture?.Texture is not { } texture)
            return;

        var zoom = MathF.Max(1f, MathF.Floor(MathF.Min(room.Width / Portrait.Width, room.Height / Portrait.Height)));
        var corner = (room.Center - Portrait.Size * zoom / 2).Rounded();
        handle.UseShader(shader);
        handle.DrawTextureRectRegion(texture, UIBox2.FromDimensions(corner, Portrait.Size * zoom), Portrait);
        handle.UseShader(null);
    }
}
