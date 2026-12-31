using System.Numerics;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.GameTicking;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._ST14.Hive;

/// <summary>
/// Things thrown high up. They are no bodies: the clients draw them on their way, and when they come down the server looks
/// who is there. So nothing on the way stops them, only the rock of a cave, see <see cref="ST14ArcSystem"/>
/// </summary>
public sealed partial class ST14BugAbilitySystem
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private SharedGunSystem _guns = default!;
    [Dependency] private ST14ArcSystem _arcs = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;

    /// <summary>
    /// How far away a flight is seen, in tiles
    /// </summary>
    private const float FlightSight = 24f;

    /// <summary>
    /// What is in the air, when it comes down and what happens then
    /// </summary>
    private readonly List<(TimeSpan Land, Action Fall)> _flights = new();

    private readonly List<EntityUid> _hit = new();

    private void InitializeArcs()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _flights.Clear());
    }

    private void UpdateArcs(TimeSpan now)
    {
        for (var i = 0; i < _flights.Count; i++)
        {
            var (land, fall) = _flights[i];
            if (now < land)
                continue;

            _flights.RemoveAt(i--);
            fall();
        }
    }

    /// <summary>
    /// Shows what was thrown to everybody who can see it
    /// </summary>
    private void ShowFlights(ST14ArcLook look, ST14Throw from, List<ST14ArcShot> shots)
    {
        var filter = Filter.Empty();
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is not { } viewer ||
                !TryComp(viewer, out TransformComponent? xform) ||
                xform.MapUid is not { } map ||
                map != from.Map && !_zLevels.TryGetZLevelOffset(map, from.Map, out _))
                continue;

            var position = _transform.GetWorldPosition(xform);
            if (Vector2.Distance(position, from.Start) <= FlightSight || Vector2.Distance(position, from.End) <= FlightSight)
                filter.AddPlayer(session);
        }

        if (filter.Count == 0)
            return;

        RaiseNetworkEvent(new ST14ArcShotsEvent
        {
            Look = look,
            Map = GetNetEntity(from.Map),
            Start = from.Start,
            Height = from.Height,
            Shots = shots,
        }, filter);
    }

    /// <summary>
    /// The living troopers and whoever else is not of the hive at a place, the nearest first
    /// </summary>
    private List<EntityUid> FindVictims(EntityUid map, float? height, Vector2 point, float radius)
    {
        _hit.Clear();
        if (TerminatingOrDeleted(map))
            return _hit;

        _victims.Clear();
        _lookup.GetEntitiesInRange(new MapCoordinates(point, Transform(map).MapID), radius, _victims);
        foreach (var victim in _victims)
        {
            if (!_hive.IsHive(victim) &&
                !_mobState.IsDead(victim) &&
                (height == null || _arcs.IsAt(victim, height.Value)) &&
                Distance(victim) <= radius)
                _hit.Add(victim);
        }

        _hit.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
        return _hit;

        float Distance(EntityUid uid)
        {
            return Vector2.Distance(_transform.GetWorldPosition(uid), point);
        }
    }

    private bool IsWalking(EntityUid uid)
    {
        return TryComp<InputMoverComponent>(uid, out var mover) && (mover.HeldMoveButtons & MoveButtons.AnyDirection) != MoveButtons.None;
    }
}
