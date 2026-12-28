using System.Numerics;
using System.Text;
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
/// Pictures and colours of the support menu and the way its parts are drawn: everything is laid out in units of the
/// 1920x1080 canvas and drawn with the scale of the canvas, so the menu keeps its proportions in any window. The pictures
/// come from Tools/_ST14/gen_support_art.py
/// </summary>
public static class ST14SupportArt
{
    private const string Dir = "/Textures/_ST14/Interface/Support/";
    private const string ShadowPath = "/Textures/_ST14/Interface/Lobby/soft_glow.png";

    private static readonly ProtoId<ShaderPrototype> GlowShader = "ST14SupportGlow";

    // pixels of a sheet: its cut corner, and how far from its edge the part that stretches begins
    private const float CornerPixels = 48;
    private const float PatchPixels = 56;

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
    public static readonly float[] EmblemWidth = { 0.40f, 0.40f, 0.40f, 0.66f, 0.94f };

    public static readonly Color Text = Color.FromHex("#F1EAD8");
    public static readonly Color Body = Color.FromHex("#B9B19E");
    public static readonly Color Dim = Color.FromHex("#938D7D");
    public static readonly Color Gold = Color.FromHex("#F7D68C");
    public static readonly Color Orange = Color.FromHex("#FFB445");
    public static readonly Color OnOrange = Color.FromHex("#221304");
    public static readonly Color Quiet = Color.FromHex("#444956");
    public static readonly Color Good = Color.FromHex("#A3E08F");
    public static readonly Color Tile = Color.FromHex("#262A34");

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
    /// The shader of <see cref="DrawGlow"/>: a round light, or one that fades out to the right
    /// </summary>
    public static ShaderInstance Glow(IPrototypeManager protoMan, bool side = false)
    {
        var shader = protoMan.Index(GlowShader).InstanceUnique();
        shader.SetParameter("side", side);
        return shader;
    }

    /// <summary>
    /// A soft light that fills a box in pixels, its opacity is how bright it is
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

    /// <summary>
    /// A sheet whose cut corners are <paramref name="cut"/> canvas units wide. It is drawn with <see cref="ScaleOf"/>
    /// </summary>
    public static StyleBoxTexture Sheet(IResourceCache cache, string name, float cut, Color? tint = null)
    {
        var box = new StyleBoxTexture
        {
            Texture = Tex(cache, name),
            TextureScale = new Vector2(cut / CornerPixels),
            Modulate = tint ?? Color.White,
        };
        box.SetPatchMargin(StyleBox.Margin.All, PatchPixels);
        return box;
    }

    /// <summary>
    /// A small plate with round corners, for icons and colours
    /// </summary>
    public static StyleBoxTexture TileBox(IResourceCache cache, Color? tint = null)
    {
        var box = new StyleBoxTexture { Texture = Tex(cache, "tile"), TextureScale = new Vector2(0.5f), Modulate = tint ?? Color.White };
        box.SetPatchMargin(StyleBox.Margin.All, 10);
        return box;
    }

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
    /// Draws a line of text at a point in canvas units, its capitals centred on the height of the point or standing on it.
    /// The text gets smaller when it is wider than <paramref name="room"/>. Returns the width it takes up in canvas units
    /// </summary>
    public static float DrawLine(this DrawingHandleScreen handle, Control on, IResourceCache cache, ST14HubFont font, float size, string text,
        Vector2 at, Color color, ST14TextAlign align = ST14TextAlign.Left, float room = 0, bool onBaseline = false)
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
        var baseline = MathF.Round(at.Y * scale + (onBaseline ? 0 : capital / 2f));
        handle.DrawString(drawn, new Vector2(MathF.Round(left), baseline - drawn.GetAscent(on.UIScale)), text, on.UIScale, color);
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
