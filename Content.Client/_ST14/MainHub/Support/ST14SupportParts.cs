using System.Linq;
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// A window of the main menu and the lobby with its name in the header. What is in it goes on its canvas, in units from the
/// corner of the frame
/// </summary>
public sealed class ST14SupportWindow : Control
{
    /// <summary>
    /// Where the leather begins under the header, and how far it stays off the other edges
    /// </summary>
    public const float Header = 40;
    public const float Edge = 8;

    private const float TitleLine = 20.5f;

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _frame;

    public readonly ST14CanvasLayout Canvas = new();
    public string Title = string.Empty;

    public ST14SupportWindow(IResourceCache cache, string title = "")
    {
        _cache = cache;
        _frame = ST14SupportArt.Window(cache);
        Title = title;
        AddChild(Canvas);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        _frame.Draw(handle, PixelSizeBox, scale);
        DrawTitle(handle, this, _cache, ST14HubFont.TextSemiBold, Title, PixelSize.X / scale, ST14SupportArt.Gold);
    }

    /// <summary>
    /// The name in the header of a window as wide as told, between its cut corner and the slots on the right
    /// </summary>
    public static void DrawTitle(DrawingHandleScreen handle, Control on, IResourceCache cache, ST14HubFont font, string title, float width, Color color,
        bool outline = false)
    {
        handle.DrawLine(on, cache, font, 27, title, new Vector2(width / 2, TitleLine), color, ST14TextAlign.Center, width - 116, outline: outline);
    }
}

/// <summary>
/// Text of the support menu: a line in the middle of its box from top to bottom, or a paragraph that begins at the top
/// </summary>
public sealed class ST14SupportText : Control
{
    private const float LineHeight = 1.38f;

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
/// A plate of the main menu with a line of text, with an icon beside it if it has one. The quiet ones are of leather with
/// gold letters, like the small buttons of the lobby
/// </summary>
public sealed class ST14SupportButton : ContainerButton
{
    private const float EndRoom = 14;
    private const float IconGap = 12;

    // the cut corner of the metal is not a part of the room for the text
    private const float Corner = 8;

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _plate;
    private readonly bool _quiet;
    private float _lit;

    public string Text;
    public string? Icon;
    public float FontSize = 26;
    public Color Tint = Color.White;

    public ST14SupportButton(IResourceCache cache, string text, bool quiet = false, float corner = 0.5f)
    {
        _cache = cache;
        _quiet = quiet;
        _plate = quiet ? ST14SupportArt.Leather(cache, size: corner) : ST14SupportArt.Plate(cache, corner);
        Text = text;
        MuteSounds = true;
        StyleBoxOverride = new StyleBoxEmpty();
        DefaultCursorShape = CursorShape.Hand;
        OnPressed += _ => Sounds.Play(ST14HubSound.Click);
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
        _plate.Modulate = ST14SupportArt.Brighter(Tint, (_quiet ? 0.84f + 0.16f * _lit : 1 + 0.18f * _lit) * (pressed ? 0.8f : 1));
        _plate.Draw(handle, PixelSizeBox, scale);

        // the text and its icon are centred together
        var size = PixelSize / scale;
        var font = _quiet ? ST14HubFont.TextMedium : ST14HubFont.Regular;
        var color = _quiet ? Color.InterpolateBetween(ST14HubStyle.Gold, ST14SupportArt.Gold, _lit) : Color.White;
        var icon = Icon == null ? 0 : FontSize;
        var gap = Icon == null || Text.Length == 0 ? 0 : IconGap;
        var right = size.X - (_quiet ? 0 : Corner);
        var room = right - EndRoom * 2 - icon - gap;
        var width = MathF.Min(room, ST14SupportArt.MeasureLine(this, _cache, font, FontSize, Text));
        var left = (right - width - icon - gap) / 2;
        var middle = size.Y / 2 + (pressed ? 1 : 0);

        handle.DrawLine(this, _cache, font, FontSize, Text, new Vector2(left, middle), color, room: room, outline: !_quiet);
        if (Icon != null)
            handle.DrawIcon(this, _cache, Icon, new Vector2(left + width + gap + icon / 2, middle), icon, color);
    }
}

/// <summary>
/// The emblem of a sponsorship. A band of light runs over it now and then, and it comes forward a little while it is lit
/// </summary>
public sealed class ST14Emblem : Control
{
    private static readonly ProtoId<ShaderPrototype> ShineShader = "ST14SupportShine";
    private const float Period = 7.5f;
    private const float Sweep = 1.15f;

    private readonly IResourceCache _cache;
    private readonly ShaderInstance _shader;
    private float _time;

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
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var width = MathF.Min(PixelSize.X, PixelSize.Y * ST14SupportArt.EmblemRatio);
        if (width <= 0)
            return;

        var drawn = new Vector2(width, width / ST14SupportArt.EmblemRatio) * (1 + 0.04f * Lit);
        var corner = ((Vector2) PixelSize / 2f - drawn / 2).Rounded();
        // without a subscription there is nothing to shine
        _shader.SetParameter("at", Tier > 0 && _time < Sweep ? -0.2f + 1.4f * _time / Sweep : -1f);
        handle.UseShader(_shader);
        handle.DrawTextureRect(ST14SupportArt.Emblem(_cache, Tier, drawn.X), UIBox2.FromDimensions(corner, drawn.Rounded()));
        handle.UseShader(null);
    }
}

/// <summary>
/// The level of the player at the end of the news band, its emblem over the band like the seal at the other end. The visible
/// edge of the emblem is the right edge of the box
/// </summary>
public sealed class ST14TierStatus : Control
{
    private const float EmblemHeight = 84;
    private const float Gap = 16;
    private const float TextSize = 26;

    private readonly IResourceCache _cache;
    private readonly ST14CanvasLayout _canvas = new();
    private readonly ST14Emblem _emblem;
    private readonly string _caption = Loc.GetString("st14-support-status").ToUpperInvariant();
    private readonly string _none = Loc.GetString("st14-support-status-none").ToUpperInvariant();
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
        var name = _tier > 0 ? ST14SupporterTiers.NameOf(_tier) : _none;
        right -= handle.DrawLine(this, _cache, ST14HubFont.SemiBold, TextSize, name, new Vector2(right, size.Y / 2), Color.White, ST14TextAlign.Right,
            right * 0.6f, outline: true);
        right -= 12;
        handle.DrawLine(this, _cache, ST14HubFont.Regular, TextSize, _caption, new Vector2(right, size.Y / 2), ST14HubStyle.News, ST14TextAlign.Right, right);
    }
}

/// <summary>
/// The way to a sponsorship in three numbered steps side by side, each on two lines beside its leather tile
/// </summary>
public sealed class ST14SupportSteps : Control
{
    private const float Tile = 48;
    private const float Gap = 12;
    private const float TextSize = 17;
    private const float LineHeight = 21;

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _tile;
    private readonly string[] _steps;
    private readonly (string[] Lines, float Width)[] _texts;
    private float _size;
    private int _laidOutAt;

    public ST14SupportSteps(IResourceCache cache, params string[] steps)
    {
        _cache = cache;
        _tile = ST14SupportArt.Leather(cache, size: 0.4f);
        _steps = steps;
        _texts = new (string[], float)[steps.Length];
    }

    /// <summary>
    /// The texts take as much room as they need, what is left goes between the steps. A longer translation gets smaller
    /// letters, all steps alike
    /// </summary>
    private void LayOut(float width)
    {
        _size = TextSize + 1;
        float taken;
        do
        {
            _size--;
            taken = _steps.Length * (Tile + Gap * 2) - Gap;
            for (var i = 0; i < _steps.Length; i++)
            {
                _texts[i] = InTwo(_steps[i]);
                taken += _texts[i].Width;
            }
        } while (taken > width && _size > 9);
    }

    /// <summary>
    /// Breaks a text into the two lines that are the closest to each other in width
    /// </summary>
    private (string[], float) InTwo(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var best = (Lines: new[] { text }, Width: ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextMedium, _size, text));
        for (var i = 1; i < words.Length; i++)
        {
            var lines = new[] { string.Join(' ', words[..i]), string.Join(' ', words[i..]) };
            var width = lines.Max(l => ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextMedium, _size, l));
            if (width < best.Width)
                best = (lines, width);
        }

        return best;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var size = PixelSize / scale;
        if (_laidOutAt != PixelSize.X)
        {
            _laidOutAt = PixelSize.X;
            LayOut(size.X);
        }

        var between = (size.X - _texts.Sum(t => Tile + Gap + t.Width)) / Math.Max(1, _steps.Length - 1);
        var x = 0f;
        for (var i = 0; i < _steps.Length; i++)
        {
            _tile.Draw(handle, ST14SupportArt.Box(scale, x, (size.Y - Tile) / 2, Tile, Tile), scale);
            handle.DrawLine(this, _cache, ST14HubFont.Bold, 22, $"{i + 1}", new Vector2(x + Tile / 2, size.Y / 2), ST14SupportArt.Gold, ST14TextAlign.Center);

            var (lines, width) = _texts[i];
            for (var l = 0; l < lines.Length; l++)
            {
                handle.DrawLine(this, _cache, ST14HubFont.TextMedium, _size, lines[l],
                    new Vector2(x + Tile + Gap, size.Y / 2 + (l - (lines.Length - 1) / 2f) * LineHeight), ST14SupportArt.Text);
            }

            x += Tile + Gap + width + between;
        }
    }
}
