using Content.Shared._ST14.Psionic;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Psionic;

/// <summary>
/// The overload on the psionic's own screen: the edges darken and breathe, thin bands of interference run across
/// the picture; with visions a violet pulse joins them, and while the shadow walks the dark closes in
/// </summary>
public sealed partial class ST14PsiOverloadOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;

    private const int Steps = 18;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public ST14PsiOverloadOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = 39;
    }

    private bool TryGet(out ST14PsionicComponent comp)
    {
        comp = default!;
        return _entities.TryGetComponent(_player.LocalEntity, out ST14PsionicComponent? found) &&
               (comp = found).Overload >= 1f - 0.0001f;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return TryGet(out _);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!TryGet(out var comp))
            return;

        var handle = args.ScreenHandle;
        var box = args.ViewportBounds;
        var time = (float) _timing.RealTime.TotalSeconds;
        var stage = (int) MathF.Floor(comp.Overload + 0.0001f);

        // dark edges that breathe; deeper with every stage
        var depth = comp.ShadowActive ? 0.34f : 0.12f + 0.08f * (stage - 1);
        var breath = 0.75f + 0.25f * MathF.Sin(time * (comp.ShadowActive ? 3.2f : 1.4f));
        var edge = MathF.Min(box.Width, box.Height) * depth;
        var tint = stage >= 2 && !comp.ShadowActive
            ? Color.FromHex("#2A0F3A")
            : Color.Black;

        for (var i = 0; i < Steps; i++)
        {
            var inset = edge * i / Steps;
            var alpha = 0.06f * breath * (1f - i / (float) Steps);
            var color = tint.WithAlpha(alpha);
            handle.DrawRect(new UIBox2(box.Left, box.Top + inset, box.Left + edge - inset, box.Bottom - inset), color);
            handle.DrawRect(new UIBox2(box.Right - edge + inset, box.Top + inset, box.Right, box.Bottom - inset), color);
            handle.DrawRect(new UIBox2(box.Left + edge - inset, box.Top, box.Right - edge + inset, box.Top + edge - inset), color);
            handle.DrawRect(new UIBox2(box.Left + edge - inset, box.Bottom - edge + inset, box.Right - edge + inset, box.Bottom), color);
        }

        // interference: a few thin bands slide down the screen, now and then one flashes brighter
        var bands = 2 + stage * 2;
        for (var i = 0; i < bands; i++)
        {
            var speed = 40f + i * 23f;
            var y = box.Top + (time * speed + i * 211f) % box.Height;
            var height = 2f + (i % 3) * 2f;
            var flash = MathF.Max(0f, MathF.Sin(time * (2.3f + i) + i)) * 0.05f;
            handle.DrawRect(new UIBox2(box.Left, y, box.Right, y + height), Color.White.WithAlpha(0.015f * stage + flash));
        }

        // visions: a violet pulse over the whole picture
        if (stage >= 2 && !comp.ShadowActive)
        {
            var pulse = MathF.Max(0f, MathF.Sin(time * 0.9f)) * 0.06f;
            handle.DrawRect(box, Color.FromHex("#6A2CFF").WithAlpha(pulse));
        }
    }
}
