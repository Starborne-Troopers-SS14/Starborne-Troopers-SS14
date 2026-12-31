using System.Numerics;
using Content.Client.Resources;
using Content.Client.Viewport;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Hive;

/// <summary>
/// For the player of a bug: how far the breath of the spitter gets, with waves that run through the cone the way it goes, and
/// the way of the spikes of the shard with arrows along it. Red where there is no room for the spikes. Over the cursor it says
/// how to bend that way
/// </summary>
public sealed partial class ST14GroundAimOverlay : Overlay
{
    private static readonly Color Smoke = Color.FromHex("#C6D93A");
    private static readonly Color Spikes = Color.FromHex("#ECA642");
    private static readonly Color Blocked = Color.FromHex("#E63228");
    private static readonly Color Dark = Color.FromHex("#20160C");

    private const float LineWidth = 0.05f;

    /// <summary>
    /// The waves in the cone: how many there are at once and how many times a second one runs through it
    /// </summary>
    private const int Waves = 3;
    private const float WaveSpeed = 0.55f;

    /// <summary>
    /// How far apart the arrows on the way of the spikes are, how large they are and how fast they run, in tiles
    /// </summary>
    private const float ArrowSpacing = 1.2f;
    private const float ArrowSize = 0.42f;
    private const float ArrowSpeed = 2.2f;

    /// <summary>
    /// How far over the cursor the hint ends and how far apart its lines are, in pixels
    /// </summary>
    private const float HintOver = 20f;
    private const float HintGap = 2f;

    private static readonly Color HintColor = Color.FromHex("#F4EBDD");
    private static readonly string[] Hint = ["st14-bug-spikes-hint-strike", "st14-bug-spikes-hint-bend"];

    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IResourceCache _resources = default!;

    private readonly ST14BugAimSystem _aiming;
    private Vector2[] _triangles = Array.Empty<Vector2>();
    private Font? _font;

    public override OverlaySpace Space => OverlaySpace.WorldSpace | OverlaySpace.ScreenSpace;

    public ST14GroundAimOverlay(ST14BugAimSystem aiming)
    {
        IoCManager.InjectDependencies(this);
        _aiming = aiming;
        ZIndex = 8;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (args.Space == OverlaySpace.ScreenSpace)
            return _aiming.Ground is { Kind: ST14BugAim.Spikes };

        return _aiming.Ground is { Points.Count: > 1 } aim &&
               ScalingViewport.IsTopLevel(args.Viewport.Eye) &&
               (args.Viewport.Eye is ScalingViewport.ZEye || args.MapUid == aim.Map);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_aiming.Ground is not { } aim)
            return;

        if (args.Space == OverlaySpace.ScreenSpace)
        {
            DrawHint(args.ScreenHandle, (args.ViewportControl as Control)?.UIScale ?? 1f);
            return;
        }

        var handle = args.WorldHandle;
        // worked out as it is seen from the level of the bug, the levels over it are seen higher up
        handle.SetTransform(Matrix3x2.CreateTranslation((args.Viewport.Eye?.Offset ?? Vector2.Zero) - _eye.CurrentEye.Offset));
        if (aim.Kind == ST14BugAim.Breath)
            DrawCone(handle, aim);
        else
            DrawWay(handle, aim);

        handle.SetTransform(Matrix3x2.Identity);
    }

    private void DrawHint(DrawingHandleScreen handle, float scale)
    {
        _font ??= _resources.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
        var outline = new TextOutline(1.5f * scale, Color.Black.WithAlpha(0.8f));
        var cursor = _input.MouseScreenPosition.Position;
        var bottom = cursor.Y - HintOver * scale;
        foreach (var line in Hint)
        {
            var text = Loc.GetString(line);
            var size = handle.GetDimensions(_font, text, scale);
            bottom -= size.Y;
            var at = new Vector2(MathF.Round(cursor.X - size.X / 2f), MathF.Round(bottom));
            handle.DrawString(_font, at, text, scale, Color.Black.WithAlpha(0.8f), outline);
            handle.DrawString(_font, at, text, scale, HintColor);
            bottom -= HintGap * scale;
        }
    }

    private void DrawCone(DrawingHandleWorld handle, ST14GroundAiming aim)
    {
        var points = aim.Points;
        var mouth = points[0];
        Reserve((points.Count - 2) * 3);
        for (var i = 1; i < points.Count - 1; i++)
        {
            _triangles[i * 3 - 3] = mouth;
            _triangles[i * 3 - 2] = points[i];
            _triangles[i * 3 - 1] = points[i + 1];
        }

        Fill(handle, (points.Count - 2) * 3, Smoke.WithAlpha(0.13f));
        for (var wave = 0; wave < Waves; wave++)
        {
            var part = (float) ((_timing.RealTime.TotalSeconds * WaveSpeed + wave / (double) Waves) % 1);
            var color = Smoke.WithAlpha(0.45f * MathF.Sin(part * MathF.PI));
            for (var i = 1; i < points.Count - 1; i++)
            {
                DrawLine(handle, Vector2.Lerp(mouth, points[i], part), Vector2.Lerp(mouth, points[i + 1], part), LineWidth, color);
            }
        }

        for (var i = 0; i < points.Count; i++)
        {
            var next = points[(i + 1) % points.Count];
            DrawLine(handle, points[i], next, LineWidth * 2f, Dark.WithAlpha(0.35f));
        }

        for (var i = 0; i < points.Count; i++)
        {
            DrawLine(handle, points[i], points[(i + 1) % points.Count], LineWidth, Smoke.WithAlpha(0.8f));
        }
    }

    private void DrawWay(DrawingHandleWorld handle, ST14GroundAiming aim)
    {
        var points = aim.Points;
        var color = aim.Blocked ? Blocked : Spikes;

        // the strip they hurt in
        for (var i = 0; i < points.Count - 1; i++)
        {
            var (left, right) = GetSides(points, i, aim.Width);
            var (nextLeft, nextRight) = GetSides(points, i + 1, aim.Width);
            Reserve(6);
            _triangles[0] = left;
            _triangles[1] = right;
            _triangles[2] = nextLeft;
            _triangles[3] = nextLeft;
            _triangles[4] = right;
            _triangles[5] = nextRight;
            Fill(handle, 6, color.WithAlpha(0.22f));
            DrawLine(handle, left, nextLeft, LineWidth * 2f, Dark.WithAlpha(0.35f));
            DrawLine(handle, right, nextRight, LineWidth * 2f, Dark.WithAlpha(0.35f));
            DrawLine(handle, left, nextLeft, LineWidth, color.WithAlpha(0.75f));
            DrawLine(handle, right, nextRight, LineWidth, color.WithAlpha(0.75f));
        }

        // arrows that run along it, and a large one where it ends
        var shift = (float) (_timing.RealTime.TotalSeconds * ArrowSpeed % ArrowSpacing);
        var walked = 0f;
        for (var i = 0; i < points.Count - 1; i++)
        {
            var way = points[i + 1] - points[i];
            var length = way.Length();
            if (length < 0.001f)
                continue;

            for (var at = MathF.Ceiling((walked - shift) / ArrowSpacing) * ArrowSpacing + shift; at < walked + length; at += ArrowSpacing)
            {
                DrawArrow(handle, points[i] + way * ((at - walked) / length), way / length, ArrowSize, color.WithAlpha(0.75f));
            }

            walked += length;
        }

        var last = points[^1] - points[^2];
        if (last.LengthSquared() > 0.000001f)
            DrawArrow(handle, points[^1] + last.Normalized() * ArrowSize, last.Normalized(), ArrowSize * 1.8f, color.WithAlpha(0.95f));
    }

    private static (Vector2 Left, Vector2 Right) GetSides(List<Vector2> points, int i, float width)
    {
        var way = points[Math.Min(i + 1, points.Count - 1)] - points[Math.Max(i - 1, 0)];
        if (way.LengthSquared() < 0.000001f)
            return (points[i], points[i]);

        way = way.Normalized() * width;
        return (points[i] + new Vector2(-way.Y, way.X), points[i] + new Vector2(way.Y, -way.X));
    }

    private void DrawArrow(DrawingHandleWorld handle, Vector2 tip, Vector2 way, float size, Color color)
    {
        // with a notch at its back, so it is seen which way it points
        var back = tip - way * size;
        var notch = tip - way * size * 0.55f;
        var side = new Vector2(-way.Y, way.X) * size * 0.6f;
        Reserve(6);
        _triangles[0] = tip;
        _triangles[1] = back + side;
        _triangles[2] = notch;
        _triangles[3] = tip;
        _triangles[4] = notch;
        _triangles[5] = back - side;
        Fill(handle, 6, color);
    }

    /// <summary>
    /// The engine turns the colour of triangles into light twice, that of rectangles once: here it is turned back before
    /// </summary>
    private void Fill(DrawingHandleWorld handle, int count, Color color)
    {
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _triangles.AsSpan(0, count), Color.ToSrgb(color));
    }

    private static void DrawLine(DrawingHandleWorld handle, Vector2 from, Vector2 to, float width, Color color)
    {
        var way = to - from;
        var length = way.Length();
        if (length < 0.001f)
            return;

        var middle = (from + to) / 2f;
        handle.DrawRect(new Box2Rotated(Box2.CenteredAround(middle, new Vector2(length, width)), way.ToAngle(), middle), color);
    }

    private void Reserve(int count)
    {
        if (_triangles.Length < count)
            _triangles = new Vector2[count];
    }
}
