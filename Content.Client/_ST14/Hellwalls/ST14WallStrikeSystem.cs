using System.Numerics;
using Content.Client.Clickable;
using Content.Shared._ST14.Hellwalls;
using Content.Shared._ST14.Hive;
using Content.Shared.Damage.Components;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.Client._ST14.Hellwalls;

/// <summary>
/// What a bug strikes when its player points at a wall. A wall is drawn two tiles high over the tile it stands on, so most
/// of its picture is further away than claws reach and much of it lies over the walls behind. The blow counts wherever on
/// the picture the cursor is, as long as the wall itself is within reach; if another wall is in the way, that one takes it
/// </summary>
public sealed partial class ST14WallStrikeSystem : EntitySystem
{
    [Dependency] private ClickableSystem _clickable = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteTreeSystem _spriteTree = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<ST14BreakableWallComponent> _wallQuery = default!;

    /// <summary>
    /// How far over the reach of its claws a bug may point: the picture of a wall ends two tiles over its foot, and there
    /// may be another wall right behind it
    /// </summary>
    private const float PictureHeight = 3f;

    /// <summary>
    /// The wall, or the piece of a gate or of stairs, that takes the blow. Null when the cursor is not on a wall, when an
    /// enemy stands before it, or when it cannot be reached
    /// </summary>
    /// <param name="clicked">What is under the cursor as everybody else sees it</param>
    public EntityUid? GetTarget(EntityUid attacker, MapCoordinates mouse, EntityUid? clicked, float range)
    {
        if (!_hive.IsHive(attacker))
            return null;

        var from = _transform.GetMapCoordinates(attacker);
        if (from.MapId != mouse.MapId || (mouse.Position - from.Position).Length() > range + PictureHeight)
            return null;

        if (GetPicture(mouse, out var order) is not { } wall)
            return null;

        // a trooper before the wall is the one to strike, one hidden behind it is not. The hive does not strike its own, so
        // the legs of the bug itself and of those beside it are not in the way
        if (clicked is { } other && !_wallQuery.HasComp(other) && !_hive.IsHive(other) && _damageableQuery.HasComp(other) &&
            _spriteQuery.TryComp(other, out var sprite) && Click((other, sprite), mouse.Position, out var otherOrder) && otherOrder.CompareTo(order) > 0)
            return null;

        if (InReach(attacker, wall, range))
            return wall;

        // another piece of the same gate or stairs may be nearer
        var whole = _wallQuery.Comp(wall).Whole ?? wall;
        if (GetNearestPiece(attacker, from.Position, whole, range) is { } piece)
            return piece;

        return GetWallBefore(attacker, from, _transform.GetWorldPosition(whole), range);
    }

    /// <summary>
    /// The topmost picture of a wall under the cursor
    /// </summary>
    private EntityUid? GetPicture(MapCoordinates mouse, out (int Depth, uint Order, float Low) order)
    {
        EntityUid? top = null;
        order = default;

        foreach (var entry in _spriteTree.QueryAabb(mouse.MapId, Box2.CenteredAround(mouse.Position, Vector2.One)))
        {
            if (!_wallQuery.HasComp(entry.Uid) ||
                !Click((entry.Uid, entry.Component), mouse.Position, out var found) ||
                top != null && found.CompareTo(order) <= 0)
                continue;

            top = entry.Uid;
            order = found;
        }

        return top;
    }

    /// <summary>
    /// Whether the cursor is on the picture, and how near to the viewer that is: the order things are clicked in. The
    /// pieces of gates and stairs cannot be clicked otherwise, or they would be in the way of everything behind them
    /// </summary>
    private bool Click(Entity<SpriteComponent> ent, Vector2 mouse, out (int Depth, uint Order, float Low) order)
    {
        var hit = _clickable.CheckClick((ent.Owner, null, ent.Comp, null, null), mouse, _eye.CurrentEye, true, out var depth, out var render, out var bottom, needsClickable: false);
        order = (depth, render, -bottom);
        return hit;
    }

    private EntityUid? GetNearestPiece(EntityUid attacker, Vector2 from, EntityUid whole, float range)
    {
        EntityUid? nearest = null;
        var best = float.MaxValue;
        var query = EntityQueryEnumerator<ST14BreakableWallComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var wall, out var xform))
        {
            if ((wall.Whole ?? uid) != whole)
                continue;

            var distance = (_transform.GetWorldPosition(xform) - from).LengthSquared();
            if (distance >= best || !InReach(attacker, uid, range))
                continue;

            best = distance;
            nearest = uid;
        }

        return nearest;
    }

    private EntityUid? GetWallBefore(EntityUid attacker, MapCoordinates from, Vector2 to, float range)
    {
        var way = to - from.Position;
        if (way.LengthSquared() < 0.01f)
            return null;

        var ray = new CollisionRay(from.Position, way.Normalized(), (int) CollisionGroup.Impassable);
        foreach (var hit in _physics.IntersectRay(from.MapId, ray, way.Length(), attacker, false))
        {
            // whatever else is in the way stops the claws too
            return _wallQuery.HasComp(hit.HitEntity) && InReach(attacker, hit.HitEntity, range) ? hit.HitEntity : null;
        }

        return null;
    }

    private bool InReach(EntityUid attacker, EntityUid wall, float range)
    {
        var xform = Transform(wall);
        return _interaction.InRangeUnobstructed(attacker, wall, xform.Coordinates, xform.LocalRotation, range, overlapCheck: false);
    }
}
