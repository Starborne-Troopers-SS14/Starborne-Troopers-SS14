using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Graphics;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// Something that lies askew. Turned letters get ragged edges on the screen, so it is painted straight into a picture of its
/// own, twice as large, and only the picture is turned
/// </summary>
public abstract partial class ST14Askew : Control
{
    private const int Finer = 2;

    [Dependency] private IClyde _clyde = default!;

    protected readonly IResourceCache Cache;
    private readonly float _degrees;
    private readonly Color _ground;
    private IRenderTexture? _picture;
    private float _paintedAt;

    /// <summary>
    /// The angle is clockwise, the ground is the colour that its edges fade into
    /// </summary>
    protected ST14Askew(IResourceCache cache, float degrees, Color ground)
    {
        IoCManager.InjectDependencies(this);
        Cache = cache;
        _degrees = degrees;
        _ground = ground.WithAlpha(0);
    }

    /// <summary>
    /// How large it is in canvas units, its middle is the middle of the control
    /// </summary>
    protected abstract Vector2 Painted { get; }

    /// <summary>
    /// Paints it from the corner of the picture, the scale is pixels to a canvas unit
    /// </summary>
    protected abstract void Paint(DrawingHandleScreen handle, float scale);

    /// <summary>
    /// It says something else now
    /// </summary>
    protected void Repaint()
    {
        _paintedAt = 0;
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        _picture?.Dispose();
        _picture = null;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var size = (Vector2i) (Painted * scale * Finer).Ceiled();
        if (_picture == null || _picture.Size != size)
        {
            _picture?.Dispose();
            _picture = _clyde.CreateRenderTarget(size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
                new TextureSampleParameters { Filter = true }, nameof(ST14Askew));
            _paintedAt = 0;
        }

        var transform = handle.GetTransform();
        if (_paintedAt != scale)
        {
            _paintedAt = scale;
            // it may just be coming up, the picture is for later as well
            var modulate = handle.Modulate;
            handle.Modulate = Color.White;
            handle.RenderInRenderTarget(_picture, () =>
            {
                handle.SetTransform(Matrix3x2.Identity);
                Paint(handle, scale * Finer);
            }, _ground);
            handle.Modulate = modulate;
        }

        var half = (Vector2) size / Finer / 2;
        handle.SetTransform(Matrix3x2.CreateRotation(MathF.PI * _degrees / 180f) * Matrix3x2.CreateTranslation((Vector2) PixelSize / 2) * transform);
        handle.DrawTextureRect(_picture.Texture, new UIBox2(-half, half));
        handle.SetTransform(transform);
    }
}

/// <summary>
/// A golden slogan a little askew, like those over the pictures of the settings
/// </summary>
public sealed class ST14Slogan : ST14Askew
{
    private readonly float _size;
    private string _text = string.Empty;

    /// <summary>
    /// The size of its letters is in points, like that of the slogans in the scenes
    /// </summary>
    public ST14Slogan(IResourceCache cache, float size, float degrees) : base(cache, degrees, Color.Black)
    {
        _size = size;
    }

    public string Text
    {
        set
        {
            _text = value;
            Repaint();
        }
    }

    protected override Vector2 Painted => new(1500, _size * 2.2f);

    protected override void Paint(DrawingHandleScreen handle, float scale)
    {
        // a longer translation gets smaller letters
        var room = Painted * scale;
        var size = Math.Max(8, (int) MathF.Round(_size * scale));
        var width = handle.GetDimensions(ST14HubStyle.Font(Cache, ST14HubFont.Slogan, size), _text, 1f).X;
        if (width > room.X * 0.96f)
            size = Math.Max(8, (int) (size * room.X * 0.96f / width));

        var font = ST14HubStyle.Font(Cache, ST14HubFont.Slogan, size);
        ST14HubStyle.DrawSlogan(handle, font, size, _text, (room - handle.GetDimensions(font, _text, 1f)) / 2);
    }
}

/// <summary>
/// A slanted band across a poster with a word in large letters and one in small ones after it. The poster cuts its ends off
/// </summary>
public sealed class ST14PosterBand : ST14Askew
{
    // what is left empty above and below it, there its edges get soft
    private const float Empty = 2;

    private readonly Color _color;
    private readonly float _height;
    private readonly float _size;
    private string _large = string.Empty;
    private string _small = string.Empty;

    /// <summary>
    /// The height and the size of the letters are in canvas units
    /// </summary>
    public ST14PosterBand(IResourceCache cache, Color color, float height, float size, float degrees) : base(cache, degrees, color)
    {
        _color = color;
        _height = height;
        _size = size;
    }

    public void Say(string large, string small = "")
    {
        (_large, _small) = (large, small);
        Repaint();
    }

    protected override Vector2 Painted => new(ST14TierPoster.PosterSize.X + 40, _height + Empty * 2);

    protected override void Paint(DrawingHandleScreen handle, float scale)
    {
        // light along the upper edge, dark along the lower one
        var size = Painted;
        var edge = 2 * scale;
        var band = ST14SupportArt.Box(scale, 0, Empty, size.X, _height);
        handle.DrawRect(band, _color);
        handle.DrawRect(new UIBox2(band.Left, band.Top, band.Right, band.Top + edge), ST14SupportArt.Brighter(_color, 1.35f));
        handle.DrawRect(new UIBox2(band.Left, band.Bottom - edge, band.Right, band.Bottom), ST14SupportArt.Brighter(_color, 0.55f));

        // both words stand on one line and are centred together, fonts are measured in points
        var points = _size * scale * 0.75f;
        var large = ST14HubStyle.Font(Cache, ST14HubFont.TextBlack, Math.Max(6, (int) MathF.Round(points)));
        var small = ST14HubStyle.Font(Cache, ST14HubFont.TextBold, Math.Max(6, (int) MathF.Round(points * 0.56f)));
        var width = handle.GetDimensions(large, _large, 1f).X;
        var gap = _small.Length > 0 ? 12 * scale : 0;
        var left = (size.X * scale - width - gap - handle.GetDimensions(small, _small, 1f).X) / 2;
        var line = (size.Y / 2 + _size * 0.35f) * scale;
        foreach (var (off, color) in new[] { (2 * scale, ST14HubStyle.TextShadow), (0f, Color.White) })
        {
            handle.DrawString(large, new Vector2(left + off, line + off - large.GetAscent(1f)), _large, 1f, color);
            handle.DrawString(small, new Vector2(left + width + gap + off, line + off - small.GetAscent(1f)), _small, 1f, color);
        }
    }
}
