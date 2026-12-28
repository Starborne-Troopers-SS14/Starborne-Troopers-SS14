using System.Numerics;
using Content.Shared._ST14.Supporter;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Supporter;

/// <summary>
/// The figurine of a character on the support screen: the picture it has in the game under a lamp, as large as fits with
/// a whole number of screen pixels to each of its own
/// </summary>
public sealed class ST14FigurineView : Control
{
    /// <summary>
    /// The middle of the figurine in pixels of the picture, half way between its hands and half way from the top of the
    /// helmet to the ground, and what it takes up with a little room to all sides
    /// </summary>
    private static readonly Vector2 Middle = new(31.5f, 32.5f);
    private static readonly Vector2 Taken = new(27, 36);

    /// <summary>
    /// The shadow at its feet
    /// </summary>
    private static readonly UIBox2 Shadow = new(18, 45, 45, 50);

    private static readonly Color Lamp = Color.FromHex("#F7D68C");

    private readonly IEntityManager _entMan;
    private readonly ShaderInstance _shader;
    private readonly Texture _glow;

    private ST14FigurinePicture? _wanted;
    private ST14FigurinePicture? _shown;

    public ST14FigurineView(IResourceCache cache, IEntityManager entMan, IPrototypeManager protoMan)
    {
        _entMan = entMan;
        _shader = protoMan.Index(ST14FigurineSystem.PictureShader).Instance();
        _glow = cache.GetResource<TextureResource>("/Textures/_ST14/Interface/Lobby/soft_glow.png").Texture;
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
        handle.DrawTextureRect(_glow, new UIBox2(size / 2 - light, size / 2 + light), Lamp.WithAlpha(0.16f));

        if (_shown?.Texture is not { } picture)
            return;

        handle.DrawTextureRect(_glow, Place(Shadow), Color.Black.WithAlpha(0.6f));
        handle.UseShader(_shader);
        handle.DrawTextureRect(picture, Place(UIBox2.FromDimensions(Vector2.Zero, ST14FigurineSystem.PictureSize)));
        handle.UseShader(null);
    }
}
