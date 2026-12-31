using System.Numerics;
using System.Text;
using Content.Client._ST14.MainHub.Galaxy;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.MainHub.Support;

public enum ST14TextAlign : byte
{
    Left,
    Center,
    Right,
}

/// <summary>
/// Pictures and colours of the support menu and the way its parts are drawn. The frames, plates and leather are those of the
/// main menu and the lobby, only everything here is laid out in units of the 1920x1080 canvas and drawn with the scale of the
/// canvas, so the menu keeps its proportions in any window. Its own pictures come from Tools/_ST14/gen_support_art.py
/// </summary>
public static class ST14SupportArt
{
    private const string Dir = "/Textures/_ST14/Interface/Support/";
    private const string ShadowPath = "/Textures/_ST14/Interface/Lobby/soft_glow.png";
    private const string StandPath = "/Textures/_ST14/Interface/Lobby/pedestal.png";

    private static readonly ProtoId<ShaderPrototype> GlowShader = "ST14SupportGlow";

    // from the smallest, there are no mipmaps
    private static readonly int[] EmblemWidths = { 200, 400, 800 };
    private static readonly int[] IconWidths = { 32, 64 };

    /// <summary>
    /// Width of an emblem to its height
    /// </summary>
    public const float EmblemRatio = 1.6f;

    /// <summary>
    /// How much of the width of its picture the emblem of a tier takes up, the rest is empty on both sides
    /// </summary>
    public static readonly float[] EmblemWidth = { 0.50f, 0.50f, 0.50f, 0.76f, 0.98f };

    public static readonly Color Text = Color.FromHex("#F1EAD8");
    public static readonly Color Body = Color.FromHex("#CFC5AA");
    public static readonly Color Dim = Color.FromHex("#A69C80");
    public static readonly Color Gold = ST14HubStyle.GoldLight;
    public static readonly Color Good = Color.FromHex("#A3E08F");

    /// <summary>
    /// The light on the rim of the stand of a soldier
    /// </summary>
    public static readonly Color Rim = new(0.36f, 0.75f, 0.9f);

    /// <summary>
    /// Black glass of the fields and lists of the lobby
    /// </summary>
    public static readonly Color Field = Color.FromHex("#0E0D0B");

    public static Texture Tex(IResourceCache cache, string name)
    {
        return cache.GetResource<TextureResource>($"{Dir}{name}.png").Texture;
    }

    /// <summary>
    /// A thin veil of a colour over the dark menu. The client mixes colours by the light they give, there a little opacity
    /// goes a long way: this takes the one it would have on paper
    /// </summary>
    public static Color Faint(Color color, float opacity)
    {
        return color.WithAlpha(MathF.Pow(opacity, 2.2f));
    }

    /// <summary>
    /// The shader of <see cref="DrawGlow"/>
    /// </summary>
    public static ShaderInstance Glow(IPrototypeManager protoMan)
    {
        return protoMan.Index(GlowShader).Instance();
    }

    /// <summary>
    /// A soft round light that fills a box in pixels, its opacity is how bright it is
    /// </summary>
    public static void DrawGlow(this DrawingHandleScreen handle, ShaderInstance glow, UIBox2 box, Color color)
    {
        handle.UseShader(glow);
        handle.DrawTextureRect(Texture.White, box, color);
        handle.UseShader(null);
    }

    /// <summary>
    /// A soft shadow on the ground
    /// </summary>
    public static void DrawShadow(this DrawingHandleScreen handle, IResourceCache cache, UIBox2 box, float strength)
    {
        handle.DrawTextureRect(cache.GetResource<TextureResource>(ShadowPath).Texture, box, Color.Black.WithAlpha(strength));
    }

    public static Texture Emblem(IResourceCache cache, int tier, float width)
    {
        return Tex(cache, $"tier_{tier}_{Fitting(EmblemWidths, width)}");
    }

    public static Texture Icon(IResourceCache cache, string name, float width)
    {
        return Tex(cache, $"icon_{name}_{Fitting(IconWidths, width)}");
    }

    private static int Fitting(int[] widths, float width)
    {
        foreach (var has in widths)
        {
            if (has >= width)
                return has;
        }

        return widths[^1];
    }

    #region Frames

    // All of them are drawn with ScaleOf. The metal ends on the edge of the box they are drawn in, the shadow lies outside

    /// <summary>
    /// The window of the main menu and the lobby, cast in the metal of a tier if there is one
    /// </summary>
    public static StyleBoxTexture Window(IResourceCache cache, int tier = 0)
    {
        var box = ST14HubStyle.Patch(cache, "window_style.png", 88, 93, 94, 49);
        if (tier > 0)
            box.Texture = Tex(cache, $"window_{tier}");

        (box.ExpandMarginLeft, box.ExpandMarginTop, box.ExpandMarginRight, box.ExpandMarginBottom) = (3, 2, 6, 2);
        return box;
    }

    /// <summary>
    /// The metal plate with a cut corner of every button there
    /// </summary>
    public static StyleBoxTexture Plate(IResourceCache cache, float size = 0.5f)
    {
        var box = ST14HubStyle.MainButton(cache, Color.White);
        box.TextureScale = new Vector2(size);
        (box.ExpandMarginLeft, box.ExpandMarginTop) = (6 * size, 4 * size);
        (box.ExpandMarginRight, box.ExpandMarginBottom) = (12 * size, 12 * size);
        return box;
    }

    /// <summary>
    /// The leather plate of the lists and icons, a hot one has a golden light inside its edge
    /// </summary>
    public static StyleBoxTexture Leather(IResourceCache cache, bool hot = false, float size = 0.5f)
    {
        var box = ST14HqArt.Tile(cache, hot);
        box.TextureScale = new Vector2(size);
        return box;
    }

    /// <summary>
    /// The thin silver frame around the pictures of the mode selection, the picture goes over its middle
    /// </summary>
    public static StyleBoxTexture PictureFrame(IResourceCache cache)
    {
        var box = new StyleBoxTexture { Texture = ST14HubStyle.WarTex(cache, "card_frame.png"), TextureScale = new Vector2(0.5f) };
        box.SetPatchMargin(StyleBox.Margin.All, 8);
        return box;
    }

    /// <summary>
    /// A small plate without two of its corners in any colour, to pick one
    /// </summary>
    public static StyleBoxTexture Chip(IResourceCache cache)
    {
        var box = new StyleBoxTexture { Texture = Tex(cache, "chip"), TextureScale = new Vector2(0.5f) };
        box.SetPatchMargin(StyleBox.Margin.All, 18);
        return box;
    }

    /// <summary>
    /// The lit stand of the soldier in the lobby: a disc with a light rim, its middle and width are in pixels
    /// </summary>
    public static void DrawStand(this DrawingHandleScreen handle, IResourceCache cache, ShaderInstance glow, Vector2 middle, float width, Color rim)
    {
        var half = new Vector2(width / 2, width / 8);
        var disc = cache.GetResource<TextureResource>(StandPath).Texture;
        handle.DrawGlow(glow, new UIBox2(middle - half * 1.5f, middle + half * 1.5f), rim.WithAlpha(0.22f));
        handle.DrawTextureRect(disc, new UIBox2(middle - half, middle + half), Color.White.WithAlpha(0.9f));
        handle.DrawTextureRect(disc, new UIBox2(middle - half, middle + half), rim.WithAlpha(0.45f));
    }

    /// <summary>
    /// Black glass with a thin gold edge, like the text fields of the lobby
    /// </summary>
    public static void DrawField(this DrawingHandleScreen handle, UIBox2 box, float scale, float gold = 0.35f)
    {
        var edge = MathF.Max(1, MathF.Round(1.2f * scale));
        handle.DrawRect(box, Color.InterpolateBetween(Field, ST14HubStyle.Gold, gold));
        handle.DrawRect(new UIBox2(box.Left + edge, box.Top + edge, box.Right - edge, box.Bottom - edge), Field);
    }

    #endregion

    /// <summary>
    /// Screen pixels to a unit of the canvas the control lies on
    /// </summary>
    public static float ScaleOf(Control control)
    {
        for (var parent = control.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is ST14CanvasLayout canvas)
                return canvas.CanvasScale * control.UIScale;
        }

        return control.UIScale;
    }

    /// <summary>
    /// Goes towards a value fast at first and then slower, the same at any frame rate
    /// </summary>
    public static float Approach(float value, float target, float seconds, float speed = 12f)
    {
        var next = value + (target - value) * (1f - MathF.Exp(-speed * seconds));
        return MathF.Abs(target - next) < 0.002f ? target : next;
    }

    public static Color Brighter(Color color, float by)
    {
        return new Color(MathF.Min(1f, color.R * by), MathF.Min(1f, color.G * by), MathF.Min(1f, color.B * by), color.A);
    }

    #region Text

    /// <summary>
    /// The font whose letters are a number of canvas units high, smaller when the text is wider than the room it has
    /// </summary>
    private static Font FontFor(Control on, IResourceCache cache, ST14HubFont font, float size, float scale, string text, float room)
    {
        // fonts are measured in points, 72 to 96 pixels
        var points = Math.Max(6, (int) MathF.Round(size * scale / on.UIScale * 0.75f));
        var result = ST14HubStyle.Font(cache, font, points);
        while (room > 0 && points > 6 && WidthOf(result, text, on.UIScale) > room * scale)
        {
            points--;
            result = ST14HubStyle.Font(cache, font, points);
        }

        return result;
    }

    private static float WidthOf(Font font, string text, float uiScale)
    {
        var width = 0f;
        foreach (var rune in text.EnumerateRunes())
        {
            if (font.TryGetCharMetrics(rune, uiScale, out var metrics))
                width += metrics.Advance;
        }

        return width;
    }

    /// <summary>
    /// Width of a line of text in canvas units
    /// </summary>
    public static float MeasureLine(Control on, IResourceCache cache, ST14HubFont font, float size, string text)
    {
        var scale = ScaleOf(on);
        return scale <= 0 ? 0 : WidthOf(FontFor(on, cache, font, size, scale, text, 0), text, on.UIScale) / scale;
    }

    /// <summary>
    /// Draws a line of text at a point in canvas units, its capitals centred on the height of the point. The text gets smaller
    /// when it is wider than <paramref name="room"/>. With an outline it stands out from metal, like all text on the plates of
    /// the main menu. Returns the width it takes up in canvas units
    /// </summary>
    public static float DrawLine(this DrawingHandleScreen handle, Control on, IResourceCache cache, ST14HubFont font, float size, string text,
        Vector2 at, Color color, ST14TextAlign align = ST14TextAlign.Left, float room = 0, bool outline = false)
    {
        var scale = ScaleOf(on);
        if (text.Length == 0 || scale <= 0)
            return 0;

        var drawn = FontFor(on, cache, font, size, scale, text, room);
        var width = WidthOf(drawn, text, on.UIScale);
        var capital = drawn.TryGetCharMetrics(new Rune('H'), on.UIScale, out var metrics) ? metrics.BearingY : drawn.GetAscent(on.UIScale) * 0.7f;
        var left = align switch
        {
            ST14TextAlign.Center => at.X * scale - width / 2,
            ST14TextAlign.Right => at.X * scale - width,
            _ => at.X * scale,
        };

        // whole pixels keep the letters sharp
        var baseline = MathF.Round(at.Y * scale + capital / 2f);
        TextOutline? dark = outline ? new TextOutline(MathF.Max(1, 1.5f * scale / on.UIScale), ST14HubStyle.TextShadow) : null;
        handle.DrawString(drawn, new Vector2(MathF.Round(left), baseline - drawn.GetAscent(on.UIScale)), text, on.UIScale, color, dark);
        return width / scale;
    }

    /// <summary>
    /// Breaks a text into lines that fit a width in canvas units. The last word does not stay alone on its line if the
    /// others can be made a little shorter
    /// </summary>
    public static List<string> Wrap(Control on, IResourceCache cache, ST14HubFont font, float size, string text, float width)
    {
        var lines = Break(on, cache, font, size, text, width);
        for (var narrower = width * 0.95f; lines.Count > 1 && !lines[^1].Contains(' ') && narrower > width * 0.7f; narrower -= width * 0.05f)
        {
            var other = Break(on, cache, font, size, text, narrower);
            if (other.Count > lines.Count)
                break;

            lines = other;
        }

        return lines;
    }

    private static List<string> Break(Control on, IResourceCache cache, ST14HubFont font, float size, string text, float width)
    {
        var lines = new List<string>();
        var line = string.Empty;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && MeasureLine(on, cache, font, size, longer) > width)
            {
                lines.Add(line);
                line = word;
                continue;
            }

            line = longer;
        }

        if (line.Length > 0)
            lines.Add(line);
        return lines;
    }

    #endregion

    /// <summary>
    /// Draws an icon centred on a point in canvas units
    /// </summary>
    public static void DrawIcon(this DrawingHandleScreen handle, Control on, IResourceCache cache, string name, Vector2 at, float size, Color color)
    {
        var scale = ScaleOf(on);
        var side = MathF.Round(size * scale);
        var corner = (at * scale - new Vector2(side / 2)).Rounded();
        handle.DrawTextureRect(Icon(cache, name, side), UIBox2.FromDimensions(corner, new Vector2(side)), color);
    }

    /// <summary>
    /// A box in canvas units as pixels of the control
    /// </summary>
    public static UIBox2 Box(float scale, float x, float y, float width, float height)
    {
        return new UIBox2(MathF.Round(x * scale), MathF.Round(y * scale), MathF.Round((x + width) * scale), MathF.Round((y + height) * scale));
    }
}
