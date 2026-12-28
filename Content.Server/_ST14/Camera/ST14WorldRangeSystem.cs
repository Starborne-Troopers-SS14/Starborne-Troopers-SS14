using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.Movement.Systems;
using Content.Shared._ST14.Camera;
using Content.Shared._ST14.CCVar;
using Content.Shared.Camera;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.GameStates;
using Robust.Shared.Player;

namespace Content.Server._ST14.Camera;

/// <summary>
/// Loads the world around every player as far as their screen needs. The engine sends everybody the same square around
/// their body, less than a wide screen shows: rocks and walls appeared and vanished in sight. Each client asks for the
/// range that fits its screen and options (<see cref="ST14WorldRangeRequestEvent"/>), here it becomes the scale of the
/// loaded square, on top of what a scope or binoculars add
/// </summary>
public sealed partial class ST14WorldRangeSystem : EntitySystem
{
    /// <summary>
    /// The map is sent in square pieces of this many tiles
    /// </summary>
    private const float Piece = ChunkEntitySystem.ChunkSize;

    /// <summary>
    /// Tiles from the middle of a sector to its corners and a little more
    /// </summary>
    private const float WholeSector = 200f;

    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private ContentEyeSystem _contentEye = default!;

    private readonly Dictionary<ICommonSession, float> _asked = new();

    private float _furthest;
    private float _square;
    private float _prioritySquare;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<ST14WorldRangeRequestEvent>(OnRequest);
        SubscribeNetworkEvent<SharedContentEyeSystem.RequestPvsScaleEvent>(OnAdminScale, after: new[] { typeof(ContentEyeSystem) });
        SubscribeLocalEvent<PlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<ActorComponent, GetEyePvsScaleEvent>(OnGetScale);
        SubscribeLocalEvent<ActorComponent, BlindnessChangedEvent>(OnBlindnessChanged);

        Subs.CVar(_cfg, ST14CVars.WorldRangeFurthest, value => Change(ref _furthest, value), true);
        // like the engine: a square is never smaller than a piece of the map, the priority one never smaller than the other
        Subs.CVar(_cfg, CVars.NetMaxUpdateRange, value => Change(ref _square, MathF.Max(Piece, value)), true);
        Subs.CVar(_cfg, CVars.NetPvsPriorityRange, value => Change(ref _prioritySquare, value), true);

        _players.PlayerStatusChanged += OnStatusChanged;
        _admins.OnPermsChanged += OnPermsChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _players.PlayerStatusChanged -= OnStatusChanged;
        _admins.OnPermsChanged -= OnPermsChanged;
    }

    /// <summary>
    /// Tiles around the camera of a player everything is loaded in, as they asked for it and the server allows it. The
    /// limit is for players: admins and mappers zoom out until they see the whole sector
    /// </summary>
    public float RangeOf(ICommonSession session)
    {
        var most = _admins.HasAdminFlag(session, SharedContentEyeSystem.EyeFlag) ? WholeSector : _furthest;
        return Math.Min(_asked.GetValueOrDefault(session), most);
    }

    /// <summary>
    /// How much larger than the usual one the loaded square has to be, so that everything within
    /// <paramref name="tiles"/> of its middle is loaded for sure. A piece of the map is sent whole while its middle is no
    /// further than half the square and half a piece, and no piece is sent that lies outside of the priority square
    /// </summary>
    public float ScaleFor(float tiles)
    {
        var whole = (tiles + Piece / 2) / ((_square + Piece) / 2);
        var reached = tiles / (MathF.Max(_square, _prioritySquare) / 2);
        return MathF.Max(1f, MathF.Max(whole, reached));
    }

    private void OnRequest(ST14WorldRangeRequestEvent ev, EntitySessionEventArgs args)
    {
        if (!float.IsFinite(ev.Tiles))
            return;

        _asked[args.SenderSession] = MathF.Max(0f, ev.Tiles);
        Apply(args.SenderSession);
    }

    /// <summary>
    /// The zoom command of the admins sets the scale by itself: it may load more than the range, never less
    /// </summary>
    private void OnAdminScale(SharedContentEyeSystem.RequestPvsScaleEvent ev, EntitySessionEventArgs args)
    {
        if (TryComp<EyeComponent>(args.SenderSession.AttachedEntity, out var eye) && eye.PvsScale < ScaleFor(RangeOf(args.SenderSession)))
            Apply(args.SenderSession);
    }

    private void OnAttached(PlayerAttachedEvent ev)
    {
        Apply(ev.Player);
    }

    private void OnGetScale(Entity<ActorComponent> ent, ref GetEyePvsScaleEvent args)
    {
        args.Scale += ScaleFor(RangeOf(ent.Comp.PlayerSession)) - 1f;
    }

    /// <summary>
    /// The blind are sent the least there is, they get their range back with their sight
    /// </summary>
    private void OnBlindnessChanged(Entity<ActorComponent> ent, ref BlindnessChangedEvent args)
    {
        Apply(ent.Comp.PlayerSession);
    }

    private void OnStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus == SessionStatus.Disconnected)
            _asked.Remove(args.Session);
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        Apply(args.Player);
    }

    private void Change(ref float setting, float value)
    {
        setting = value;
        foreach (var session in _asked.Keys)
        {
            Apply(session);
        }
    }

    private void Apply(ICommonSession session)
    {
        if (session.AttachedEntity is { } body && TryComp<ContentEyeComponent>(body, out var contentEye) && TryComp<EyeComponent>(body, out var eye))
            _contentEye.UpdatePvsScale(body, contentEye, eye);
    }
}
