using System.Numerics;
using Content.Client.Resources;
using Content.Shared._ST14.Hive.Components;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._ST14.Hive;

/// <summary>
/// What a bug has left to spend and, under it, how much of its plates is whole: two bars of one size in the middle of the
/// bottom of the screen, in the look of the bar of the psionics. Each says what it is and how much there is of it
/// </summary>
public sealed partial class ST14BugReserveBar : Control
{
    [Dependency] private IResourceCache _resources = default!;

    /// <summary>
    /// The bugs have no hands and no row of slots, the bars stand near the edge
    /// </summary>
    private const float Bottom = 12;

    private const float BarWidth = 228;
    private const float BarHeight = 18;
    private const float Gap = 4;

    /// <summary>
    /// Seen on the black edge of the screen as well, or a bar that is half empty would look out of the middle there
    /// </summary>
    private static readonly Color Back = Color.FromHex("#3A332C").WithAlpha(0.9f);
    private static readonly Color TextColor = Color.FromHex("#F4EBDD");
    private static readonly Color ArmorColor = Color.FromHex("#5E7D86");

    private Font? _font;

    public ST14BugReserve? Reserve;
    public float ReserveAmount;
    public float ReserveMax;
    public bool Armored;
    public float ArmorAmount;
    public float ArmorMax;

    public ST14BugReserveBar()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = MouseFilterMode.Ignore;
        SetSize = new Vector2(BarWidth, BarHeight * 2 + Gap);
    }

    /// <summary>
    /// In the middle of the bottom edge, once it is on a screen
    /// </summary>
    public void Place()
    {
        LayoutContainer.SetAnchorPreset(this, LayoutContainer.LayoutPreset.CenterBottom);
        LayoutContainer.SetGrowHorizontal(this, LayoutContainer.GrowDirection.Both);
        LayoutContainer.SetGrowVertical(this, LayoutContainer.GrowDirection.Begin);
        LayoutContainer.SetMarginLeft(this, -BarWidth / 2);
        LayoutContainer.SetMarginRight(this, BarWidth / 2);
        LayoutContainer.SetMarginBottom(this, -Bottom);
        LayoutContainer.SetMarginTop(this, -Bottom - BarHeight * 2 - Gap);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        // from the bottom up, so a bug without plates has its only bar at the edge
        var bottom = (float) PixelSize.Y;
        if (Armored)
            DrawBar(handle, ref bottom, "armor", ArmorAmount, ArmorMax, ArmorColor);

        if (Reserve is { } reserve)
            DrawBar(handle, ref bottom, reserve.ToString().ToLowerInvariant(), ReserveAmount, ReserveMax, GetColor(reserve));
    }

    private void DrawBar(DrawingHandleScreen handle, ref float bottom, string name, float amount, float max, Color color)
    {
        var top = bottom - MathF.Round(BarHeight * UIScale);
        var bar = new UIBox2(0f, top, PixelSize.X, bottom);
        bottom = top - MathF.Round(Gap * UIScale);

        handle.DrawRect(bar, Back);
        handle.DrawRect(new UIBox2(bar.Left, bar.Top, bar.Left + bar.Width * Math.Clamp(amount / MathF.Max(1f, max), 0f, 1f), bar.Bottom), color);

        _font ??= _resources.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 10);
        var text = Loc.GetString("st14-bug-bar", ("name", Loc.GetString($"st14-bug-bar-{name}")), ("amount", (int) MathF.Floor(amount + 0.001f)), ("max", (int) max));
        var size = handle.GetDimensions(_font, text, UIScale);
        var at = new Vector2(MathF.Round(bar.Center.X - size.X / 2f), MathF.Round(bar.Center.Y - size.Y / 2f));
        handle.DrawString(_font, at + new Vector2(1f, 1f), text, UIScale, Color.Black.WithAlpha(0.85f));
        handle.DrawString(_font, at, text, UIScale, TextColor);
    }

    private static Color GetColor(ST14BugReserve reserve)
    {
        return reserve switch
        {
            ST14BugReserve.Acid => Color.FromHex("#7C9423"),
            ST14BugReserve.Neuro => Color.FromHex("#AC4478"),
            ST14BugReserve.Shards => Color.FromHex("#5B57C8"),
            _ => Color.FromHex("#B06F2A"),
        };
    }
}
