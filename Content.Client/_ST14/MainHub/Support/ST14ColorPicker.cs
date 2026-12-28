using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using static Content.Client.Stylesheets.StylesheetHelpers;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// Any colour at all: a field for one hue with the strip of all hues beside it, ready colours that read well, the number
/// of the colour and the way back to the plain one
/// </summary>
public sealed class ST14ColorPicker : Control
{
    public static readonly Vector2 PickerSize = new(416, 442);

    private static readonly Color[] Ready =
    {
        Color.FromHex("#F7D68C"), Color.FromHex("#FFB03A"), Color.FromHex("#FF7A4D"), Color.FromHex("#FF5C6C"),
        Color.FromHex("#FF7AC6"), Color.FromHex("#C58CFF"), Color.FromHex("#8C9CFF"), Color.FromHex("#5CBFE6"),
        Color.FromHex("#4FE0D0"), Color.FromHex("#7CE0B4"), Color.FromHex("#7CE07C"), Color.FromHex("#C4E85A"),
        Color.FromHex("#E8D44F"), Color.FromHex("#C9A27A"), Color.FromHex("#C9D4E0"), Color.FromHex("#FFFFFF"),
    };

    private readonly ST14ColorField _field;
    private readonly ST14ColorField _strip;
    private readonly ST14ReadyColors _ready;
    private readonly ST14ColorTile _shown;
    private readonly ST14SupportInput _number;
    private Color _color;

    /// <summary>
    /// The picked colour, null for the plain one
    /// </summary>
    public event Action<Color?>? OnPicked;

    public ST14ColorPicker(IResourceCache cache, IPrototypeManager protoMan, Color? color, Color plain)
    {
        var canvas = new ST14CanvasLayout();
        AddChild(canvas);

        _field = new ST14ColorField(protoMan, false);
        _strip = new ST14ColorField(protoMan, true);
        _field.OnMoved += () => Pick(FromFields(), true);
        _strip.OnMoved += () =>
        {
            _field.Hue = _strip.At.Y;
            Pick(FromFields(), true);
        };
        Put(canvas, _field, 0, 0, 352, 236);
        Put(canvas, _strip, 368, 0, 48, 236);

        _ready = new ST14ReadyColors(cache, Ready);
        _ready.OnPicked += picked => Pick(picked, false);
        Put(canvas, _ready, 0, 256, 416, 96);

        _shown = new ST14ColorTile(cache);
        Put(canvas, _shown, 0, 382, 56, 54);
        _number = new ST14SupportInput(cache, ST14HubFont.TextSemiBold, 21, text => text.Length <= 7);
        _number.Edit.OnTextChanged += args =>
        {
            if (Read(args.Text) is { } typed)
                Pick(typed, false, false);
        };
        _number.Edit.OnFocusExit += _ => _number.Edit.Text = Number(_color);
        Put(canvas, _number, 68, 382, 178, 54);

        var reset = new ST14SupportButton(cache, Loc.GetString("st14-support-reset"), false, 14) { FontSize = 18 };
        reset.OnPressed += _ =>
        {
            Show(plain);
            OnPicked?.Invoke(null);
        };
        Put(canvas, reset, 258, 382, 158, 54);

        Show(color ?? plain);
    }

    private static void Put(ST14CanvasLayout canvas, Control control, float x, float y, float width, float height)
    {
        canvas.AddAt(control, Vector2.Zero, new Vector2(x, y), new Vector2(width, height), Vector2.Zero);
    }

    private Color FromFields()
    {
        return Color.FromHsv(new Vector4(_strip.At.Y, _field.At.X, 1 - _field.At.Y, 1));
    }

    private void Pick(Color color, bool fromFields, bool writeNumber = true)
    {
        Show(color, fromFields, writeNumber);
        OnPicked?.Invoke(color);
    }

    private void Show(Color color, bool fromFields = false, bool writeNumber = true)
    {
        _color = color;
        _shown.Color = color;
        _ready.Picked = color;
        if (writeNumber)
            _number.Edit.Text = Number(color);

        if (fromFields)
            return;

        // grey has no hue of its own, the strip stays where it is
        var hsv = Color.ToHsv(color);
        if (hsv.Y > 0.001f)
            _strip.At = new Vector2(0.5f, hsv.X);
        _field.Hue = _strip.At.Y;
        _field.At = new Vector2(hsv.Y, 1 - hsv.Z);
    }

    /// <summary>
    /// The way a colour is written everywhere, without its opacity
    /// </summary>
    public static string Number(Color color)
    {
        return color.WithAlpha(1f).ToHex()[..7];
    }

    private static Color? Read(string text)
    {
        text = text.Trim();
        if (!text.StartsWith('#'))
            text = "#" + text;
        return text.Length is 4 or 7 && Color.TryFromHex(text, out var color) ? color.WithAlpha(1f) : null;
    }
}

/// <summary>
/// The field of one hue or the strip of all of them, with a handle that follows the mouse while it is held
/// </summary>
public sealed class ST14ColorField : Control
{
    private static readonly ProtoId<ShaderPrototype> FieldShader = "ST14SupportColor";

    private readonly ShaderInstance _shader;
    private readonly bool _strip;
    private bool _held;

    public float Hue;

    /// <summary>
    /// Where the handle is, 0 to 1 from the top left
    /// </summary>
    public Vector2 At;

    public event Action? OnMoved;

    public ST14ColorField(IPrototypeManager protoMan, bool strip)
    {
        _shader = protoMan.Index(FieldShader).InstanceUnique();
        _strip = strip;
        MouseFilter = MouseFilterMode.Stop;
        DefaultCursorShape = CursorShape.Crosshair;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _shader.Dispose();
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _held = true;
        Move(args.RelativePosition);
        args.Handle();
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function == EngineKeyFunctions.UIClick)
            _held = false;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (_held)
            Move(args.RelativePosition);
    }

    private void Move(Vector2 to)
    {
        if (Width <= 0 || Height <= 0)
            return;

        At = Vector2.Clamp(to / Size, Vector2.Zero, Vector2.One);
        // the ends of the strip are the same red
        if (_strip)
            At.Y = MathF.Min(At.Y, 0.999f);
        OnMoved?.Invoke();
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        _shader.SetParameter("hue", _strip ? -1f : Hue);
        handle.UseShader(_shader);
        handle.DrawTextureRect(Texture.White, PixelSizeBox);
        handle.UseShader(null);
        handle.DrawRect(PixelSizeBox, ST14SupportArt.Faint(Color.White, 0.3f), false);

        var at = (At * PixelSize).Rounded();
        if (_strip)
        {
            var half = MathF.Round(4 * scale);
            var bar = new UIBox2(-half, at.Y - half, PixelSize.X + half, at.Y + half);
            Frame(handle, bar, MathF.Max(1, MathF.Round(4 * scale)), Color.Black.WithAlpha(0.7f));
            Frame(handle, bar, MathF.Max(1, MathF.Round(2.4f * scale)), Color.White);
            return;
        }

        var radius = 10 * scale;
        for (var ring = 0f; ring < 4 * scale; ring += 0.5f)
        {
            handle.DrawCircle(at, radius - ring, ring < 1 * scale ? Color.Black.WithAlpha(0.5f) : Color.White, false);
        }
    }

    private static void Frame(DrawingHandleScreen handle, UIBox2 box, float thick, Color color)
    {
        handle.DrawRect(new UIBox2(box.Left, box.Top, box.Right, box.Top + thick), color);
        handle.DrawRect(new UIBox2(box.Left, box.Bottom - thick, box.Right, box.Bottom), color);
        handle.DrawRect(new UIBox2(box.Left, box.Top + thick, box.Left + thick, box.Bottom - thick), color);
        handle.DrawRect(new UIBox2(box.Right - thick, box.Top + thick, box.Right, box.Bottom - thick), color);
    }
}

/// <summary>
/// Two rows of colours, the picked one has a ring around it
/// </summary>
public sealed class ST14ReadyColors : Control
{
    private const int Columns = 8;
    private const float Side = 43;

    private readonly StyleBoxTexture _tile;
    private readonly Color[] _colors;
    private int _over = -1;

    public Color Picked;

    public event Action<Color>? OnPicked;

    public ST14ReadyColors(IResourceCache cache, Color[] colors)
    {
        _tile = ST14SupportArt.TileBox(cache);
        _colors = colors;
        MouseFilter = MouseFilterMode.Stop;
        DefaultCursorShape = CursorShape.Hand;
    }

    private Vector2 Step(Vector2 size)
    {
        return new Vector2((size.X - Side) / (Columns - 1), size.Y - Side);
    }

    private int Under(Vector2 position)
    {
        var unit = ST14SupportArt.ScaleOf(this) / UIScale;
        var at = position / unit;
        var step = Step(Size / unit);
        var (column, row) = ((int) (at.X / step.X), (int) (at.Y / step.Y));
        var inside = at.X >= 0 && at.Y >= 0 && at.X - column * step.X < Side && at.Y - row * step.Y < Side;
        var index = row * Columns + column;
        return inside && column < Columns && index < _colors.Length ? index : -1;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        _over = Under(args.RelativePosition);
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _over = -1;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick || Under(args.RelativePosition) is not (>= 0 and var index))
            return;

        UserInterfaceManager.GetUIController<ST14HubSoundController>().Play(ST14HubSound.Click);
        OnPicked?.Invoke(_colors[index]);
        args.Handle();
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var step = Step(PixelSize / scale);
        for (var i = 0; i < _colors.Length; i++)
        {
            var (x, y) = (i % Columns * step.X, i / Columns * step.Y);
            if (_colors[i].ToHex() == Picked.WithAlpha(1f).ToHex())
            {
                Tile(handle, scale, x, y, -5, ST14SupportArt.Gold);
                Tile(handle, scale, x, y, -2.5f, Color.FromHex("#12141A"));
            }

            Tile(handle, scale, x, y, i == _over ? -1.5f : 0, _colors[i]);
        }
    }

    private void Tile(DrawingHandleScreen handle, float scale, float x, float y, float inset, Color color)
    {
        _tile.Modulate = color;
        _tile.Draw(handle, ST14SupportArt.Box(scale, x + inset, y + inset, Side - inset * 2, Side - inset * 2), scale);
    }
}

/// <summary>
/// A colour, as large as its box
/// </summary>
public sealed class ST14ColorTile : Control
{
    private readonly StyleBoxTexture _tile;

    public Color Color
    {
        set => _tile.Modulate = value;
    }

    public ST14ColorTile(IResourceCache cache)
    {
        _tile = ST14SupportArt.TileBox(cache);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        _tile.Draw(handle, PixelSizeBox, ST14SupportArt.ScaleOf(this));
    }
}

/// <summary>
/// A text field in the look of the menu, its letters follow the canvas
/// </summary>
public sealed class ST14SupportInput : Control
{
    private readonly IResourceCache _cache;
    private readonly ST14HubFont _font;
    private readonly float _size;
    private int _points;

    public readonly LineEdit Edit;

    /// <summary>
    /// What <paramref name="valid"/> turns down cannot be typed
    /// </summary>
    public ST14SupportInput(IResourceCache cache, ST14HubFont font, float size, Func<string, bool> valid)
    {
        _cache = cache;
        _font = font;
        _size = size;
        Edit = new LineEdit { IsValid = valid };
        Edit.OnTextEntered += _ => Edit.ReleaseKeyboardFocus();
        AddChild(Edit);
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        UpdateFont();
        return base.MeasureOverride(availableSize);
    }

    private void UpdateFont()
    {
        var points = Math.Max(6, (int) MathF.Round(_size * ST14SupportArt.ScaleOf(this) / UIScale * 0.75f));
        if (points == _points)
            return;

        _points = points;
        var box = new StyleBoxEmpty();
        box.SetContentMarginOverride(StyleBox.Margin.Horizontal, 16 * ST14SupportArt.ScaleOf(this) / UIScale);
        var field = E<LineEdit>()
            .Prop(LineEdit.StylePropertyStyleBox, box)
            .Prop(LineEdit.StylePropertySelectionColor, ST14SupportArt.Gold.WithAlpha(0.35f))
            .Prop(LineEdit.StylePropertyCursorColor, ST14SupportArt.Gold)
            .Prop("font", ST14HubStyle.Font(_cache, _font, points))
            .Prop("font-color", Color.White);
        var hint = E<LineEdit>().Pseudo(LineEdit.StylePseudoClassPlaceholder).Prop("font-color", ST14SupportArt.Dim.WithAlpha(0.8f));
        Edit.Stylesheet = new Stylesheet(new StyleRule[] { field, hint });
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var edge = MathF.Max(1, MathF.Round(1.3f * ST14SupportArt.ScaleOf(this)));
        var box = PixelSizeBox;
        handle.DrawRect(box, ST14SupportArt.Faint(ST14SupportArt.Gold, Edit.HasKeyboardFocus() ? 0.95f : 0.5f));
        handle.DrawRect(new UIBox2(box.Left + edge, box.Top + edge, box.Right - edge, box.Bottom - edge), Color.FromHex("#0B0C10"));
    }
}
