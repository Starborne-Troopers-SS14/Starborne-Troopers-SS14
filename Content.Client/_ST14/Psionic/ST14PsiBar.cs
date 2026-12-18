using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Psionic;

/// <summary>
/// The psi points over the hands, centred on the screen like the bar under them, and under the points the overload in
/// three equal segments. The third throbs while the shadow walks
/// </summary>
public sealed partial class ST14PsiBar : Control
{
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>
    /// Hands row top over the bottom of the screen (as in ST14HudLayout) plus a gap
    /// </summary>
    private const float Bottom = 5 + 64 + 2 + 8;

    private const float BarWidth = 228;
    private const float PointsHeight = 6;
    private const float Gap = 3;
    private const float OverloadHeight = 5;
    private const float SegmentGap = 4;

    private static readonly Color Back = Color.Black.WithAlpha(0.55f);
    private static readonly Color PointsColor = Color.FromHex("#9C6BFF");
    private static readonly Color OverloadColor = Color.FromHex("#E0503C");
    private static readonly Color ShadowColor = Color.FromHex("#FF2A2A");

    public float Points;
    public float Overload;
    public bool Shadow;

    public ST14PsiBar()
    {
        IoCManager.InjectDependencies(this);
        MouseFilter = MouseFilterMode.Ignore;
        SetSize = new Vector2(BarWidth, PointsHeight + Gap + OverloadHeight);
    }

    /// <summary>
    /// Centred over the hands, once it is on a screen
    /// </summary>
    public void Place()
    {
        LayoutContainer.SetAnchorPreset(this, LayoutContainer.LayoutPreset.CenterBottom);
        LayoutContainer.SetGrowHorizontal(this, LayoutContainer.GrowDirection.Both);
        LayoutContainer.SetGrowVertical(this, LayoutContainer.GrowDirection.Begin);
        LayoutContainer.SetMarginLeft(this, -BarWidth / 2);
        LayoutContainer.SetMarginRight(this, BarWidth / 2);
        LayoutContainer.SetMarginBottom(this, -Bottom);
        LayoutContainer.SetMarginTop(this, -Bottom - PointsHeight - Gap - OverloadHeight);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = UIScale;
        var width = PixelSize.X;
        var points = PointsHeight * scale;
        var gap = Gap * scale;
        var overload = OverloadHeight * scale;

        handle.DrawRect(new UIBox2(0, 0, width, points), Back);
        handle.DrawRect(new UIBox2(0, 0, width * Math.Clamp(Points, 0f, 1f), points), PointsColor);

        var segmentGap = SegmentGap * scale;
        var segment = (width - segmentGap * 2) / 3f;
        var top = points + gap;
        var throb = 0.65f + 0.35f * MathF.Sin((float) _timing.RealTime.TotalSeconds * 8f);
        for (var i = 0; i < 3; i++)
        {
            var left = i * (segment + segmentGap);
            handle.DrawRect(new UIBox2(left, top, left + segment, top + overload), Back);

            var fill = Math.Clamp(Overload - i, 0f, 1f);
            if (fill <= 0f)
                continue;

            var color = i == 2 && Shadow ? ShadowColor.WithAlpha(throb) : OverloadColor;
            handle.DrawRect(new UIBox2(left, top, left + segment * fill, top + overload), color);
        }
    }
}
