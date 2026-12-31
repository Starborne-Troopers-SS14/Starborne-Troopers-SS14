using System.Numerics;
using Content.Client.UserInterface.Systems.Actions;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.Components;
using Robust.Shared.Input;

namespace Content.Client._ST14.Hive;

/// <summary>
/// Aiming what keeps to the ground: the cone of the breath and the way of the spikes. The whole way of the spikes turns after
/// the cursor. While the right button is held it goes on beginning to the same side and bends instead, so that it comes to the
/// cursor, and stays bent when the button is let go
/// </summary>
public sealed partial class ST14BugAimSystem
{
    [Dependency] private ST14BreathSystem _breath = default!;
    [Dependency] private ST14GroundReachSystem _reach = default!;

    /// <summary>
    /// The pieces the far edge of the cone is drawn in, and how long those of the way of the spikes are, in tiles
    /// </summary>
    private const int ConePieces = 22;
    private const float WayStep = 0.3f;

    /// <summary>
    /// A right click ends the aiming as everywhere else: the button was down for no longer than this, and the cursor stayed
    /// where it was, give or take so many pixels
    /// </summary>
    private static readonly TimeSpan ClickTime = TimeSpan.FromSeconds(0.25);
    private const float ClickDistance = 8f;

    /// <summary>
    /// Since when the right button is down, and where the cursor was then on the screen
    /// </summary>
    private TimeSpan? _pressed;
    private Vector2 _pressedAt;

    /// <summary>
    /// The side the cursor is on, how far from it the way of the spikes begins, in radians, and how it is bent
    /// </summary>
    private Angle? _cursor;
    private double _turned;
    private float _bend;

    /// <summary>
    /// What the player is aiming over the ground now
    /// </summary>
    public ST14GroundAiming? Ground { get; private set; }

    /// <summary>
    /// The right button goes down while an ability is aimed. True when it bends the way of the spikes and does not end the
    /// aiming
    /// </summary>
    public bool TryBend(EntityUid action)
    {
        if (!TryComp<ST14BugAimComponent>(action, out var aim) || aim.Kind != ST14BugAim.Spikes)
            return false;

        _pressed = _timing.RealTime;
        _pressedAt = _input.MouseScreenPosition.Position;
        return true;
    }

    private void UpdateGround(EntityUid? action, EntityUid? bug, Vector2? mouse)
    {
        Ground = null;
        if (!TryComp<ST14BugAimComponent>(action, out var aim) || bug is not { } user || aim.Kind is not (ST14BugAim.Breath or ST14BugAim.Spikes))
        {
            _pressed = null;
            _cursor = null;
            _turned = 0;
            _bend = 0f;
            return;
        }

        if (_pressed is { } since && _inputSystem.CmdStates.GetState(EngineKeyFunctions.UIRightClick) != BoundKeyState.Down)
        {
            _pressed = null;
            if (_timing.RealTime - since < ClickTime && Vector2.Distance(_input.MouseScreenPosition.Position, _pressedAt) < ClickDistance)
            {
                _ui.GetUIController<ActionUIController>().StopTargeting();
                return;
            }
        }

        if (mouse is { } point)
            Ground = GetGroundAiming(user, aim.Kind, point);
    }

    private ST14GroundAiming? GetGroundAiming(EntityUid bug, ST14BugAim kind, Vector2 mouse)
    {
        if (Transform(bug).MapUid is not { } map)
            return null;

        var from = _transform.GetWorldPosition(bug);
        var facing = (mouse - from).LengthSquared() > 0.01f ? (mouse - from).ToWorldAngle() : _cursor ?? _transform.GetWorldRotation(bug);
        switch (kind)
        {
            case ST14BugAim.Breath when TryComp<ST14AcidBreathComponent>(bug, out var breath):
                var cone = new ST14GroundAiming { Map = map, Kind = kind };
                _breath.GetCone((bug, breath), facing, ConePieces, cone.Points);
                return cone;

            case ST14BugAim.Spikes when TryComp<ST14GroundSpikesComponent>(bug, out var spikes):
                Bend(facing, Vector2.Distance(from, mouse), spikes);
                var side = new Angle(facing.Theta + _turned);
                var aiming = new ST14GroundAiming { Map = map, Kind = kind, Width = spikes.HitRadius, Side = side, Bend = _bend };
                if (GetHeight(bug) > 0.3f || _reach.StartSpikes(map, from, side, _bend, spikes) is not { } way)
                {
                    aiming.Blocked = true;
                    aiming.Points.Add(from);
                    aiming.Points.Add(from + side.ToWorldVec() * spikes.Start);
                    return aiming;
                }

                aiming.Points.Add(way.Head);
                while (way.Left > 0.001f)
                {
                    way = _reach.RunSpikes(map, way, WayStep);
                    aiming.Points.Add(way.Head);
                }

                return aiming;

            default:
                return null;
        }
    }

    /// <summary>
    /// The cursor has moved to another side
    /// </summary>
    private void Bend(Angle to, float distance, ST14GroundSpikesComponent spikes)
    {
        if (_pressed != null && _cursor is { } last)
        {
            // counted on and on and not from -180 to 180 degrees, or a way bent to the left would jump to the right when the
            // cursor gets behind the bug
            _turned -= Angle.ShortestDistance(last, to).Theta;

            // a piece of a circle that goes past the cursor turns twice as far on its way there as the cursor is off to the
            // side. Where it does not get that far, its end is on the side of the cursor
            var off = Math.Clamp(-_turned, -Math.PI / 2, Math.PI / 2);
            var length = Math.Abs(off) < 0.001 ? distance : distance * off / Math.Sin(off);
            var most = ST14GroundReachSystem.GetMostBend(spikes);
            _bend = (float) Math.Clamp(2 * off / Math.Clamp(length, 0.1, spikes.Range), -most, most);
        }

        _cursor = to;
    }

    private float GetHeight(EntityUid uid)
    {
        return TryComp<ST14ZPhysicsComponent>(uid, out var zPhys) ? zPhys.LocalPosition : 0f;
    }
}

/// <summary>
/// Something the player aims over the ground, with everything the overlay needs of it
/// </summary>
public sealed class ST14GroundAiming
{
    public EntityUid Map;
    public ST14BugAim Kind;

    /// <summary>
    /// For the breath the mouth and then the far edge from side to side, for the spikes the way they go
    /// </summary>
    public readonly List<Vector2> Points = new();

    /// <summary>
    /// The side the spikes begin to, how their way is bent, and how far to its sides it hurts, in tiles
    /// </summary>
    public Angle Side;
    public float Bend;
    public float Width;

    /// <summary>
    /// There is no room for it on that side
    /// </summary>
    public bool Blocked;
}
