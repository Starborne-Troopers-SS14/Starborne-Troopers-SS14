using System.Numerics;
using Content.Shared._ST14.Caves;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Caves;

/// <summary>
/// The eyes need a moment at the mouth of a cave: the other level comes up out of the dark instead of jumping in
/// </summary>
public sealed partial class ST14CavePassageVisualsSystem : EntitySystem
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(0.45);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;

    private readonly ST14CavePassageOverlay _overlay = new();
    private TimeSpan _since;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14CavePassedEvent>(OnPassed);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
    }

    private void OnPassed(ref ST14CavePassedEvent args)
    {
        // the same step is predicted again and again until the server has caught up with it
        if (!_timing.IsFirstTimePredicted || _player.LocalEntity == null)
            return;

        _since = _timing.RealTime;
        _overlays.AddOverlay(_overlay);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!_overlays.HasOverlay<ST14CavePassageOverlay>())
            return;

        var left = 1f - (float) ((_timing.RealTime - _since) / Length);
        if (left <= 0f)
        {
            _overlays.RemoveOverlay(_overlay);
            return;
        }

        _overlay.Darkness = left * left;
    }
}

public sealed class ST14CavePassageOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    /// <summary>
    /// 1 is black
    /// </summary>
    public float Darkness;

    protected override void Draw(in OverlayDrawArgs args)
    {
        args.ScreenHandle.DrawRect(args.ViewportBounds, Color.Black.WithAlpha(Darkness));
    }
}
