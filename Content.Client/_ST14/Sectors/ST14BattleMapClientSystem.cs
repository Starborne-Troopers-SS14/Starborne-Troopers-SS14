using System.Diagnostics;
using System.Numerics;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;
using Robust.Client.Player;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// Keeps what the server sent for the battle map: the state of the side and the pictures of the sectors seen so far
/// </summary>
public sealed partial class ST14BattleMapClientSystem : EntitySystem
{
    /// <summary>
    /// Pixels of a picture along the side of a tile
    /// </summary>
    private const int Scale = ST14MapBrush.Scale;

    /// <summary>
    /// How long a frame may go on painting the pictures: a quick computer is done sooner, a slow one does not stutter
    /// </summary>
    private static readonly TimeSpan PaintTime = TimeSpan.FromMilliseconds(3);

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly Stopwatch _painting = new();
    private int _round = -1;
    private ST14GalaxyFaction? _wantedSide;

    public ST14BattleMapStateEvent? State { get; private set; }

    /// <summary>
    /// What moves on the map, null until the server sent it for this round
    /// </summary>
    public ST14BattleMapLiveEvent? Live { get; private set; }

    /// <summary>
    /// The squads of the side, kept whether the map is open or not
    /// </summary>
    public ST14SquadStateEvent? Squads { get; private set; }

    public event Action? SquadsChanged;

    public event Action? Changed;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<ST14BattleMapStateEvent>(OnState);
        SubscribeNetworkEvent<ST14BattleMapLiveEvent>(OnLive);
        SubscribeNetworkEvent<ST14SquadStateEvent>(OnSquads);
        InitializeSurface();
        InitializeUnderground();
    }

    public void Request(ST14GalaxyFaction? side = null)
    {
        _wantedSide = side ?? _wantedSide;
        RaiseNetworkEvent(new ST14BattleMapRequestEvent(_wantedSide));
    }

    public void Closed()
    {
        RaiseNetworkEvent(new ST14BattleMapClosedEvent());
    }

    public void RequestSquads()
    {
        RaiseNetworkEvent(new ST14SquadRequestEvent());
    }

    public void AnswerInvite(bool accept)
    {
        RaiseNetworkEvent(new ST14SquadInviteAnswerEvent(accept));
    }

    public void CreateSquad()
    {
        RaiseNetworkEvent(new ST14SquadCreateEvent());
    }

    public void JoinSquad(int id)
    {
        RaiseNetworkEvent(new ST14SquadJoinEvent(id));
    }

    public void LeaveSquad()
    {
        RaiseNetworkEvent(new ST14SquadLeaveEvent());
    }

    public void AddMark(ST14GalaxyFaction side, ST14BattleMark mark)
    {
        RaiseNetworkEvent(new ST14BattleMarkAddEvent(side, mark));
    }

    /// <summary>
    /// Removes one mark, or all of them with -1
    /// </summary>
    public void RemoveMark(ST14GalaxyFaction side, int index)
    {
        RaiseNetworkEvent(new ST14BattleMarkRemoveEvent(side, index));
    }

    /// <summary>
    /// Where the player stands in the tiles of their sector, null without a body on a grid
    /// </summary>
    public Vector2? OwnPosition()
    {
        if (_player.LocalEntity is not { } body || Transform(body).GridUid is not { } grid)
            return null;

        return Vector2.Transform(_transform.GetWorldPosition(body), _transform.GetInvWorldMatrix(grid));
    }

    /// <summary>
    /// The map the body is on: the sector of the player changes with it
    /// </summary>
    public EntityUid? OwnMap()
    {
        return _player.LocalEntity is { } body ? Transform(body).MapUid : null;
    }

    private void OnState(ST14BattleMapStateEvent ev)
    {
        if (ev.Round != _round)
        {
            _round = ev.Round;
            _wantedSide = null;
            ClearSurface();
            ClearUnderground();
            Live = null;
        }

        State = ev;
        Changed?.Invoke();
    }

    private void OnSquads(ST14SquadStateEvent ev)
    {
        Squads = ev;
        SquadsChanged?.Invoke();
    }

    private void OnLive(ST14BattleMapLiveEvent ev)
    {
        if (ev.Round != _round)
            return;

        Live = ev;
        Changed?.Invoke();
    }

    /// <summary>
    /// Goes on painting the pictures, a few squares a frame. The sector of the player comes first
    /// </summary>
    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _painting.Restart();
        PaintSector(State?.Here ?? -1);
        foreach (var cell in _surfaces.Keys)
        {
            PaintSector(cell);
        }

        foreach (var cell in _charts.Keys)
        {
            PaintSector(cell);
        }
    }

    private void PaintSector(int cell)
    {
        if (_surfaces.TryGetValue(cell, out var ground))
            Paint(ground);

        if (_charts.TryGetValue(cell, out var chart) && chart.Picture is { } caves)
            Paint(caves);
    }

    private void Paint(ST14MapPicture picture)
    {
        while (_painting.Elapsed < PaintTime && picture.PaintNext())
        {
        }
    }
}
