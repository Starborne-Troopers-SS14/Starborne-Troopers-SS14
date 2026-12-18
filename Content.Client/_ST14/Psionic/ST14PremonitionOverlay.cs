using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Psionic;

/// <summary>
/// The premonition of the psionic: a violet glow swells at the edge of the screen on the side the bug comes from
/// </summary>
public sealed partial class ST14PremonitionOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IEyeManager _eye = default!;

    private static readonly Color BugColor = Color.FromHex("#B05CFF");

    private const int Rings = 14;

    private readonly ST14PsionicClientSystem _system;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public ST14PremonitionOverlay()
    {
        IoCManager.InjectDependencies(this);
        _system = _entities.System<ST14PsionicClientSystem>();
        ZIndex = 40;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _system.Warnings.Count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var center = (Vector2) bounds.Center;
        var half = new Vector2(bounds.Width, bounds.Height) / 2f;
        var size = MathF.Min(bounds.Width, bounds.Height);
        var now = _timing.RealTime;
        var total = (float) ST14PsionicClientSystem.WarningTime.TotalSeconds;

        foreach (var (direction, start) in _system.Warnings)
        {
            var age = (float) (now - start).TotalSeconds;
            if (age < 0f || age > total)
                continue;

            // world to screen: the eye may turn, and the screen counts y down
            var screen = (_eye.CurrentEye.Rotation).RotateVec(direction);
            screen = new Vector2(screen.X, -screen.Y);
            if (screen.LengthSquared() < 0.0001f)
                continue;

            screen = Vector2.Normalize(screen);

            // where the line from the middle leaves the screen
            var reach = MathF.Min(
                MathF.Abs(screen.X) > 0.0001f ? half.X / MathF.Abs(screen.X) : float.MaxValue,
                MathF.Abs(screen.Y) > 0.0001f ? half.Y / MathF.Abs(screen.Y) : float.MaxValue);
            var edge = center + screen * reach;

            // swells fast and fades slow
            var strength = MathF.Min(age / 0.12f, 1f) * (1f - age / total);
            var color = BugColor;
            var radius = size * 0.32f;
            for (var i = Rings; i >= 1; i--)
            {
                var part = i / (float) Rings;
                handle.DrawCircle(edge, radius * part, color.WithAlpha(strength * 0.07f));
            }
        }
    }
}
