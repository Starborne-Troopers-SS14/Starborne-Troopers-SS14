using System.Numerics;
using Content.Client._ST14.ZLevelShooting;
using Content.Client.Actions;
using Content.Client.UserInterface.Systems.Actions;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Popups;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Hive;

/// <summary>
/// Aiming the abilities of the spitter and the shard, and what they throw in the air. While the player chooses the place
/// the arc, the cone of the breath or the way of the spikes is shown, worked out the same way the server will. What the cursor
/// is on counts, whatever level it is on: the top of a wall is drawn higher up the screen than the ground behind it
/// </summary>
public sealed partial class ST14BugAimSystem : EntitySystem
{
    [Dependency] private ActionsSystem _actions = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14ArcSystem _arcs = default!;
    [Dependency] private ST14BugReserveSystem _reserve = default!;
    [Dependency] private ST14BugShotSystem _shots = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private ST14ZTargetingSystem _targeting = default!;

    /// <summary>
    /// The highest thing the cursor may be on, in levels, and how finely the line of sight is followed down from there
    /// </summary>
    private const float Highest = 2.2f;
    private const float SightStep = 0.1f;

    private readonly List<ST14PoolTile> _tiles = new();
    private ST14ArcFlightOverlay _flights = default!;
    private ST14ArcAimOverlay _aim = default!;
    private ST14GroundAimOverlay _groundAim = default!;

    /// <summary>
    /// The throw the player is aiming now
    /// </summary>
    public ST14BugAiming? Current { get; private set; }

    /// <summary>
    /// The button that chooses the place is the trigger of the bug too: from the start of the aiming until it is let go it
    /// does not shoot
    /// </summary>
    public bool HoldsFire { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<ST14ArcShotsEvent>(OnShots);
        SubscribeLocalEvent<ST14BugAimComponent, ActionTargetAttemptEvent>(OnTargetAttempt, before: new[] { typeof(ActionsSystem) });

        _flights = new ST14ArcFlightOverlay();
        _aim = new ST14ArcAimOverlay(this);
        _groundAim = new ST14GroundAimOverlay(this);
        _overlays.AddOverlay(_flights);
        _overlays.AddOverlay(_aim);
        _overlays.AddOverlay(_groundAim);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay(_flights);
        _overlays.RemoveOverlay(_aim);
        _overlays.RemoveOverlay(_groundAim);
    }

    /// <summary>
    /// Whether a click of the player shoots out of the body of their bug
    /// </summary>
    public bool Shoots()
    {
        return _player.LocalEntity is { } bug && _shots.Shoots(bug);
    }

    /// <summary>
    /// A bug that can shoot but has the button of its shot off: a click is for its claws
    /// </summary>
    public bool UsesClaws(EntityUid bug)
    {
        return TryComp<ST14BugShooterComponent>(bug, out var shooter) && !_shots.Shoots((bug, shooter));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var action = _ui.GetUIController<ActionUIController>().SelectingTargetFor;
        if (action != null)
            HoldsFire = true;
        else if (_inputSystem.CmdStates.GetState(EngineKeyFunctions.Use) != BoundKeyState.Down)
            HoldsFire = false;

        Current = null;
        Vector2? point = null;
        if (_player.LocalEntity is { } bug && _eye.PixelToMap(_input.MouseScreenPosition) is var mouse && mouse.MapId == Transform(bug).MapID)
        {
            point = mouse.Position;
            if (TryComp<ST14BugAimComponent>(action, out var aim))
                Current = GetAiming(bug, aim.Kind, mouse.Position);
        }

        UpdateGround(action, _player.LocalEntity, point);

        var now = _timing.RealTime;
        _flights.Flying.RemoveAll(flying => now >= flying.Start + flying.Time);
    }

    #region Aiming

    private ST14BugAiming? GetAiming(EntityUid bug, ST14BugAim kind, Vector2 mouse)
    {
        ST14ArcFlight flight;
        float range;
        var radius = 0f;
        switch (kind)
        {
            case ST14BugAim.Acid when TryComp<ST14AcidLobComponent>(bug, out var lob):
                flight = lob.Flight;
                range = lob.Range;
                break;
            case ST14BugAim.Shards when TryComp<ST14ShardRainComponent>(bug, out var rain):
                flight = rain.Flight;
                range = rain.Range;
                radius = rain.Spread;
                break;
            default:
                return null;
        }

        var aim = _arcs.Aim(bug, FindPoint(bug, mouse), range);
        var aiming = new ST14BugAiming
        {
            Throw = aim,
            Look = kind == ST14BugAim.Acid ? ST14ArcLook.Acid : ST14ArcLook.Shard,
            EndHeight = aim.Lands ? Over(aim.Map, aim.Landing) : aim.Height,
            Rise = flight.GetRise(Vector2.Distance(aim.Start, aim.End)),
            Radius = radius,
        };

        if (kind == ST14BugAim.Acid && aim.Lands)
        {
            _arcs.GetPool(aim, aim.End, _tiles);
            foreach (var tile in _tiles)
            {
                aiming.Tiles.Add((tile.Center, Over(aim.Map, tile.Landing), tile.Quarter));
            }
        }

        return aiming;
    }

    /// <summary>
    /// The place under the cursor, seen from above. The line of sight comes down over the ground from the south, as the eye
    /// sees it, and ends at the first thing that is as high as it is: the top of a wall, its face, or the ground
    /// </summary>
    private Vector2 FindPoint(EntityUid bug, Vector2 mouse)
    {
        if (Transform(bug).MapUid is not { } map)
            return mouse;

        var open = _zLevels.GetOpenLevelsAbove(map, _transform.GetWorldPosition(bug));
        if (open == 0)
            return mouse;

        var up = (-_eye.CurrentEye.Rotation).RotateVec(Vector2.UnitY) * ST14SharedZLevelsSystem.ZLevelOffset;
        for (var height = Highest; height > 0f; height -= SightStep)
        {
            var point = mouse - up * height;
            if (_zLevels.TryGetLanding(map, open, point, out var landing) && landing.Holder != null && Over(map, landing) >= height - SightStep)
                return point;
        }

        return mouse;
    }

    /// <summary>
    /// How high a place is over the level of the bug, in levels
    /// </summary>
    private float Over(EntityUid map, ST14Landing landing)
    {
        return _zLevels.TryGetZLevelOffset(map, landing.Map, out var offset) ? offset + landing.Height : landing.Height;
    }

    /// <summary>
    /// The player has clicked while aiming
    /// </summary>
    private void OnTargetAttempt(Entity<ST14BugAimComponent> ent, ref ActionTargetAttemptEvent args)
    {
        if (args.Handled || !TryComp<WorldTargetActionComponent>(ent, out var world))
            return;

        args.Handled = true;
        // the cursor has left the window
        if (!args.Input.Coordinates.IsValid(EntityManager))
            return;

        var user = args.User.Owner;
        var mouse = _transform.ToMapCoordinates(args.Input.Coordinates);
        if (mouse.MapId != Transform(user).MapID || !_actions.ValidateWorldTarget(user, args.Input.Coordinates, (ent, world)))
            return;

        if (ent.Comp.Kind == ST14BugAim.Shot)
        {
            args.FoundTarget = true;
            Send(ent, FindTarget(user, ent, args.Input.EntityUid, mouse), mouse.Position);
            return;
        }

        if (ent.Comp.Kind is ST14BugAim.Breath or ST14BugAim.Spikes)
        {
            // the player keeps aiming: on another side there may be room for the spikes
            if (GetGroundAiming(user, ent.Comp.Kind, mouse.Position) is not { Blocked: false } ground)
            {
                _popup.PopupCursor(Loc.GetString("st14-bug-spikes-blocked"), user);
                return;
            }

            args.FoundTarget = true;
            if (TryComp<ST14GroundSpikesComponent>(user, out var spikes) && ent.Comp.Kind == ST14BugAim.Spikes)
            {
                RaisePredictiveEvent(new ST14BendSpikesEvent(ground.Bend));
                Send(ent, null, _transform.GetWorldPosition(user) + ground.Side.ToWorldVec() * spikes.Range);
                return;
            }

            Send(ent, null, mouse.Position);
            return;
        }

        if (GetAiming(user, ent.Comp.Kind, mouse.Position) is not { } aiming)
            return;

        // the player keeps aiming: a little to the side there may be no rock in the way
        if (!aiming.Throw.Lands)
        {
            _popup.PopupCursor(Loc.GetString("st14-bug-arc-rock"), user);
            return;
        }

        args.FoundTarget = true;
        Send(ent, null, aiming.Throw.End);
    }

    /// <summary>
    /// Whom the shot is for: on another level the one under the cursor there, on this one whom it is on
    /// </summary>
    private EntityUid? FindTarget(EntityUid user, EntityUid action, EntityUid clicked, MapCoordinates mouse)
    {
        if (!TryComp<EntityTargetActionComponent>(action, out var entityTarget))
            return null;

        var target = _targeting.GetTarget(user, _eye.CurrentEye, mouse) ?? clicked;
        return target.IsValid() && _actions.ValidateEntityTarget(user, target, (action, entityTarget)) ? target : null;
    }

    private void Send(EntityUid action, EntityUid? target, Vector2 point)
    {
        if (_player.LocalEntity is not { } user || Transform(user).MapUid is not { } map)
            return;

        var coordinates = _transform.ToCoordinates(map, new MapCoordinates(point, Transform(user).MapID));
        RaisePredictiveEvent(new RequestPerformActionEvent(GetNetEntity(action), GetNetEntity(target), GetNetCoordinates(coordinates)));
    }

    #endregion

    #region Flights

    private void OnShots(ST14ArcShotsEvent ev)
    {
        if (!TryGetEntity(ev.Map, out var startMap))
            return;

        var number = 0;
        foreach (var shot in ev.Shots)
        {
            number++;
            if (!TryGetEntity(shot.Map, out var endMap))
                continue;

            _zLevels.TryGetZLevelOffset(startMap.Value, endMap.Value, out var offset);
            _flights.Flying.Add(new ST14ArcFlying
            {
                Look = ev.Look,
                Number = number,
                StartMap = startMap.Value,
                EndMap = endMap.Value,
                Offset = offset,
                From = ST14ArcFlightOverlay.GetStart(ev.Look, ev.Start, shot.End),
                To = shot.End,
                StartHeight = ev.Height,
                EndHeight = shot.Height,
                Rise = shot.Rise,
                Start = _timing.RealTime + shot.Delay,
                Time = shot.Time,
            });
        }
    }

    #endregion
}

/// <summary>
/// A throw the player is aiming, with everything the overlay needs of it
/// </summary>
public sealed class ST14BugAiming
{
    public ST14Throw Throw;
    public ST14ArcLook Look;

    /// <summary>
    /// How high the place is over the level of the bug, in levels
    /// </summary>
    public float EndHeight;

    public float Rise;

    /// <summary>
    /// How far round the place the shards come down
    /// </summary>
    public float Radius;

    /// <summary>
    /// The tiles of the pool: their middles, how high over the level of the bug they are, and their quarters
    /// </summary>
    public readonly List<(Vector2 Center, float Height, Vector2i Quarter)> Tiles = new();
}
