using System.Numerics;
using Content.Client.Viewport;
using Content.Shared._ST14.Camera;
using Content.Shared._ST14.CCVar;
using Content.Shared.Movement.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Client._ST14.Camera;

/// <summary>
/// Asks the server to load the world as far around the camera as the screen shows it, and as much further as the player
/// picked in the graphics options. Asks anew when the window, the zoom or the option changes
/// </summary>
public sealed partial class ST14WorldRangeSystem : EntitySystem
{
    [Dependency] private IClientNetManager _net = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IPlayerManager _player = default!;

    /// <summary>
    /// Seconds between two looks at the screen: a window pulled larger by its edge does not ask at every pixel
    /// </summary>
    private const float Pause = 0.25f;

    private float _wait;
    private float? _asked;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnAttached);
    }

    /// <summary>
    /// Another body, maybe on another server: what was asked for before is worth nothing
    /// </summary>
    private void OnAttached(LocalPlayerAttachedEvent ev)
    {
        _asked = null;
        _wait = 0f;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // a replay has bodies too, but nobody to ask
        _wait -= frameTime;
        if (_wait > 0f || !_net.IsConnected || _player.LocalEntity is not { } body)
            return;

        _wait = Pause;
        var tiles = Needed(body);
        if (tiles == null || tiles == _asked)
            return;

        _asked = tiles;
        RaiseNetworkEvent(new ST14WorldRangeRequestEvent(tiles.Value));
    }

    /// <summary>
    /// Tiles to load to every side of the camera, null as long as there is no game on the screen
    /// </summary>
    private float? Needed(EntityUid body)
    {
        var level = (ST14WorldRangeLevel) _cfg.GetCVar(ST14CVars.WorldRange);
        if (level == ST14WorldRangeLevel.Economy)
            return 0f;

        // the camera glides to a new zoom, what it is going to show can be loaded meanwhile
        var zoom = Vector2.One;
        if (TryComp<ContentEyeComponent>(body, out var eye))
            zoom = Vector2.Max(zoom, eye.TargetZoom);

        if (_eye.MainViewport is not ScalingViewport screen || screen.TilesShown() is not { X: > 0, Y: > 0 } shown)
            return null;

        return MathF.Ceiling(Needed(shown * zoom, _eye.CurrentEye.Rotation, level));
    }

    /// <summary>
    /// Tiles to load to every side of a camera that shows <paramref name="shown"/> tiles across and down
    /// </summary>
    public static float Needed(Vector2 shown, Angle turned, ST14WorldRangeLevel level)
    {
        // the sides of the world the turned screen fits into: things are drawn upright in the world, not on the screen
        var (sin, cos) = ((float) Math.Abs(Math.Sin(turned)), (float) Math.Abs(Math.Cos(turned)));
        var across = shown.X * cos + shown.Y * sin;
        var up = shown.X * sin + shown.Y * cos;

        return MathF.Max(across / 2 + ST14WorldRange.DrawnAside, up / 2 + ST14WorldRange.DrawnUp) + ST14WorldRange.Ahead(level);
    }
}
