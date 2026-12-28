using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// Sheets on top of each other, their corners keep their size on the canvas whatever the size of the sheet
/// </summary>
public sealed class ST14Sheet : Control
{
    private readonly StyleBoxTexture[] _layers;

    public ST14Sheet(params StyleBoxTexture[] layers)
    {
        _layers = layers;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        foreach (var layer in _layers)
        {
            layer.Draw(handle, PixelSizeBox, scale);
        }
    }
}

/// <summary>
/// A line over the whole width that fades out towards both ends
/// </summary>
public sealed class ST14FadingLine : Control
{
    private readonly StyleBoxTexture _box;

    public Color Color
    {
        set => _box.Modulate = value;
    }

    public ST14FadingLine(IResourceCache cache)
    {
        _box = new StyleBoxTexture { Texture = ST14SupportArt.Tex(cache, "fade"), TextureScale = new Vector2(2) };
        _box.SetPatchMargin(StyleBox.Margin.Horizontal, 180);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        _box.Draw(handle, PixelSizeBox, ST14SupportArt.ScaleOf(this));
    }
}

/// <summary>
/// Text of the support menu: a line in the middle of its box from top to bottom, or a paragraph that begins at the top
/// </summary>
public sealed class ST14SupportText : Control
{
    private const float LineHeight = 1.42f;

    private readonly IResourceCache _cache;
    private readonly ST14HubFont _font;
    private readonly float _size;
    private string _text;
    private List<string>? _lines;
    private int _wrappedAt;

    public Color Color = ST14SupportArt.Text;
    public ST14TextAlign Align;
    public bool Paragraph;

    public ST14SupportText(IResourceCache cache, ST14HubFont font, float size, string text = "")
    {
        _cache = cache;
        _font = font;
        _size = size;
        _text = text;
    }

    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            _lines = null;
        }
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0 || _text.Length == 0)
            return;

        var size = PixelSize / scale;
        var x = Align switch
        {
            ST14TextAlign.Center => size.X / 2,
            ST14TextAlign.Right => size.X,
            _ => 0f,
        };

        if (!Paragraph)
        {
            handle.DrawLine(this, _cache, _font, _size, _text, new Vector2(x, size.Y / 2), Color, Align, size.X);
            return;
        }

        if (_lines == null || _wrappedAt != PixelSize.X)
        {
            _wrappedAt = PixelSize.X;
            _lines = ST14SupportArt.Wrap(this, _cache, _font, _size, _text, size.X);
        }

        for (var i = 0; i < _lines.Count; i++)
        {
            handle.DrawLine(this, _cache, _font, _size, _lines[i], new Vector2(x, _size * LineHeight * (i + 0.5f)), Color, Align);
        }
    }
}

/// <summary>
/// Plate with a cut corner and a line of text, with an icon beside it if it has one
/// </summary>
public sealed class ST14SupportButton : ContainerButton
{
    private const float EndRoom = 14;
    private const float IconGap = 12;

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _plate;
    private float _lit;

    public string Text;
    public string? Icon;
    public bool IconFirst;
    public float FontSize = 20;
    public Color Tint;
    public Color TextColor;
    public ST14HubSound PressSound = ST14HubSound.Click;

    public ST14SupportButton(IResourceCache cache, string text, bool strong, float cut = 16)
    {
        _cache = cache;
        _plate = ST14SupportArt.Sheet(cache, "plate", cut);
        Text = text;
        Tint = strong ? ST14SupportArt.Orange : ST14SupportArt.Quiet;
        TextColor = strong ? ST14SupportArt.OnOrange : Color.White;
        MuteSounds = true;
        StyleBoxOverride = new StyleBoxEmpty();
        DefaultCursorShape = CursorShape.Hand;
        OnPressed += _ => Sounds.Play(PressSound);
    }

    private ST14HubSoundController Sounds => UserInterfaceManager.GetUIController<ST14HubSoundController>();

    protected override void MouseEntered()
    {
        base.MouseEntered();
        Sounds.Play(ST14HubSound.Hover);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _lit = ST14SupportArt.Approach(_lit, IsHovered ? 1 : 0, args.DeltaSeconds);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var pressed = DrawMode == DrawModeEnum.Pressed;
        _plate.Modulate = ST14SupportArt.Brighter(Tint, (1 + 0.18f * _lit) * (pressed ? 0.85f : 1));
        _plate.Draw(handle, PixelSizeBox, scale);

        // the text and its icon are centred together
        var size = PixelSize / scale;
        var icon = Icon == null ? 0 : FontSize * 1.1f;
        var gap = Icon == null || Text.Length == 0 ? 0 : IconGap;
        var room = size.X - EndRoom * 2 - icon - gap;
        var width = MathF.Min(room, ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextBold, FontSize, Text));
        var left = (size.X - width - icon - gap) / 2;
        var middle = size.Y / 2 + (pressed ? 1 : 0);

        if (Icon != null)
            handle.DrawIcon(this, _cache, Icon, new Vector2(IconFirst ? left + icon / 2 : left + width + gap + icon / 2, middle), icon, TextColor);
        handle.DrawLine(this, _cache, ST14HubFont.TextBold, FontSize, Text, new Vector2(IconFirst ? left + icon + gap : left, middle), TextColor,
            room: room);
    }
}

/// <summary>
/// One of the pages in the header, gold when it is open
/// </summary>
public sealed class ST14SupportTab : ContainerButton
{
    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _plate;
    private readonly string _text;
    private float _lit;
    private float _on;

    public bool Selected;

    public ST14SupportTab(IResourceCache cache, string text)
    {
        _cache = cache;
        _plate = ST14SupportArt.Sheet(cache, "tab", 14);
        _text = text;
        MuteSounds = true;
        StyleBoxOverride = new StyleBoxEmpty();
        DefaultCursorShape = CursorShape.Hand;
        OnPressed += _ => Sounds.Play(ST14HubSound.Tab);
    }

    private ST14HubSoundController Sounds => UserInterfaceManager.GetUIController<ST14HubSoundController>();

    protected override void MouseEntered()
    {
        base.MouseEntered();
        if (!Selected)
            Sounds.Play(ST14HubSound.Hover);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _lit = ST14SupportArt.Approach(_lit, IsHovered ? 1 : 0, args.DeltaSeconds);
        _on = ST14SupportArt.Approach(_on, Selected ? 1 : 0, args.DeltaSeconds, 14);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        _plate.Modulate = Color.InterpolateBetween(ST14SupportArt.Faint(Color.White, 0.14f + 0.08f * _lit), ST14SupportArt.Gold, _on);
        _plate.Draw(handle, PixelSizeBox, scale);

        var size = PixelSize / scale;
        var color = Color.InterpolateBetween(Color.InterpolateBetween(ST14SupportArt.Dim, ST14SupportArt.Text, _lit), ST14SupportArt.OnOrange, _on);
        handle.DrawLine(this, _cache, ST14HubFont.TextBold, 19, _text, size / 2, color, ST14TextAlign.Center, size.X - 28);
    }
}

/// <summary>
/// The emblem of a sponsorship. A band of light runs over it now and then, and beams turn behind it while it is lit
/// </summary>
public sealed class ST14Emblem : Control
{
    private static readonly ProtoId<ShaderPrototype> ShineShader = "ST14SupportShine";
    private const float Period = 7.5f;
    private const float Sweep = 1.15f;

    private readonly IResourceCache _cache;
    private readonly ShaderInstance _shader;
    private float _time;
    private float _turn;

    public int Tier;

    /// <summary>
    /// 0 to 1, how much it stands out
    /// </summary>
    public float Lit;

    public ST14Emblem(IResourceCache cache, IPrototypeManager protoMan, int tier)
    {
        _cache = cache;
        _shader = protoMan.Index(ShineShader).InstanceUnique();
        Tier = tier;
        // one after another in a row of them
        _time = Period - 1.2f - tier * 0.28f;
    }

    /// <summary>
    /// The light runs over it right away
    /// </summary>
    public void Shine()
    {
        if (_time > Sweep)
            _time = 0;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _shader.Dispose();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _time = (_time + args.DeltaSeconds) % Period;
        _turn = (_turn + args.DeltaSeconds * 0.16f) % MathF.Tau;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var middle = PixelSize / 2f;
        var width = MathF.Min(PixelSize.X, PixelSize.Y * ST14SupportArt.EmblemRatio);
        if (width <= 0)
            return;

        if (Lit > 0.01f)
        {
            var reach = width * 0.62f;
            var transform = handle.GetTransform();
            handle.SetTransform(Matrix3x2.CreateRotation(_turn) * Matrix3x2.CreateTranslation(middle) * transform);
            handle.DrawTextureRect(ST14SupportArt.Tex(_cache, "beams"), new UIBox2(-reach, -reach, reach, reach),
                ST14SupporterTiers.Colors[Tier].WithAlpha(0.13f * Lit));
            handle.SetTransform(transform);
        }

        var drawn = new Vector2(width, width / ST14SupportArt.EmblemRatio) * (1 + 0.04f * Lit);
        var corner = (middle - drawn / 2).Rounded();
        // without a subscription there is nothing to shine
        _shader.SetParameter("at", Tier > 0 && _time < Sweep ? -0.2f + 1.4f * _time / Sweep : -1f);
        handle.UseShader(_shader);
        handle.DrawTextureRect(ST14SupportArt.Emblem(_cache, Tier, drawn.X), UIBox2.FromDimensions(corner, drawn.Rounded()));
        handle.UseShader(null);
    }
}

/// <summary>
/// The level of the player at the end of the header, the emblem on the right with its visible edge on the edge of the box
/// </summary>
public sealed class ST14TierStatus : Control
{
    private const float EmblemHeight = 92;
    private const float Gap = 18;

    private readonly IResourceCache _cache;
    private readonly ST14CanvasLayout _canvas = new();
    private readonly ST14Emblem _emblem;
    private readonly string _caption = Loc.GetString("st14-support-status");
    private readonly string _none = Loc.GetString("st14-support-status-none");
    private int _tier;

    public ST14TierStatus(IResourceCache cache, IPrototypeManager protoMan)
    {
        _cache = cache;
        _emblem = new ST14Emblem(cache, protoMan, 0);
        _canvas.AddAt(_emblem, new Vector2(1, 0.5f), Vector2.Zero, new Vector2(EmblemHeight * ST14SupportArt.EmblemRatio, EmblemHeight));
        AddChild(_canvas);
        SetTier(0);
    }

    private float Taken => EmblemHeight * ST14SupportArt.EmblemRatio * ST14SupportArt.EmblemWidth[_tier];

    public void SetTier(int tier)
    {
        _tier = tier;
        _emblem.Tier = tier;
        _emblem.Shine();
        _canvas.MoveTo(_emblem, new Vector2(-Taken / 2, 0));
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var size = PixelSize / scale;
        var right = size.X - Taken - Gap;
        handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 16, _caption, new Vector2(right, size.Y / 2 - 17), ST14SupportArt.Dim,
            ST14TextAlign.Right, right);
        if (_tier > 0)
        {
            handle.DrawLine(this, _cache, ST14HubFont.Black, 24, ST14SupporterTiers.NameOf(_tier), new Vector2(right, size.Y / 2 + 11),
                ST14SupporterTiers.Colors[_tier], ST14TextAlign.Right, right);
            return;
        }

        handle.DrawLine(this, _cache, ST14HubFont.TextBold, 23, _none, new Vector2(right, size.Y / 2 + 11), ST14SupportArt.Text,
            ST14TextAlign.Right, right);
    }
}

/// <summary>
/// The way to a sponsorship in three numbered steps
/// </summary>
public sealed class ST14SupportSteps : Control
{
    private const float Ring = 34;
    private const float Gap = 34;

    private readonly IResourceCache _cache;
    private readonly string[] _steps;

    public ST14SupportSteps(IResourceCache cache, params string[] steps)
    {
        _cache = cache;
        _steps = steps;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var size = PixelSize / scale;
        var text = 18f;
        // a longer translation gets smaller letters, all steps alike
        while (text > 10 && Length(text) > size.X)
        {
            text -= 1;
        }

        var x = 0f;
        var y = size.Y / 2;
        for (var i = 0; i < _steps.Length; i++)
        {
            handle.DrawTextureRect(ST14SupportArt.Tex(_cache, "ring"), ST14SupportArt.Box(scale, x, y - Ring / 2, Ring, Ring), ST14SupportArt.Orange);
            handle.DrawLine(this, _cache, ST14HubFont.Black, 15, $"{i + 1}", new Vector2(x + Ring / 2, y), ST14SupportArt.Orange, ST14TextAlign.Center);
            x += Ring + 12;
            x += handle.DrawLine(this, _cache, ST14HubFont.TextMedium, text, _steps[i], new Vector2(x, y), ST14SupportArt.Text) + Gap;
        }
    }

    private float Length(float text)
    {
        var length = -Gap;
        foreach (var step in _steps)
        {
            length += Ring + 12 + ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextMedium, text, step) + Gap;
        }

        return length;
    }
}
