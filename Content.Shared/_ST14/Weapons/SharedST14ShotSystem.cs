using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._ST14.Weapons;

/// <summary>
/// Where an instant bullet goes and what it hits. The client runs it for the shots of its own player to draw the trace
/// at once, the server runs it to deal the damage, so both must come to the same line
/// </summary>
public abstract partial class SharedST14ShotSystem : EntitySystem
{
    [Dependency] private SharedST14HiveSystem _hive = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] protected SharedTransformSystem Xform = default!;
    [Dependency] private EntityQuery<ST14AimThroughWallComponent> _aimThroughQuery = default!;
    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<RequireProjectileTargetComponent> _coverQuery = default!;
    [Dependency] private EntityQuery<ST14ZLevelHighGroundComponent> _highGroundQuery = default!;
    [Dependency] private EntityQuery<ST14ZPhysicsComponent> _zPhysQuery = default!;

    private const int BulletMask = (int) (CollisionGroup.Impassable | CollisionGroup.BulletImpassable);

    /// <summary>
    /// Half the width of a bullet: it hits a body it only grazes
    /// </summary>
    private const float BulletRadius = 0.1f;

    private const float SameHeight = 0.05f;
    private const float AimTolerance = 1.5f;

    /// <summary>
    /// Between the levels: how far past the target the bullet goes, and how close to it others can be hit
    /// </summary>
    private const float Overshoot = 0.5f;
    private const float NearTarget = 1f;

    /// <summary>
    /// Where a body stood when the shooter pulled the trigger
    /// </summary>
    protected virtual (Vector2 Position, Angle Rotation) GetSeenPosition(EntityUid uid, TransformComponent xform, EntityUid gun)
    {
        return Xform.GetWorldPositionRotation(xform);
    }

    /// <summary>
    /// The spread grows with every shot and shrinks with time, the same on both sides
    /// </summary>
    public static Angle NextSpread(GunComponent gun, Angle current, TimeSpan lastFire, TimeSpan now)
    {
        return new Angle(MathHelper.Clamp(
            current.Theta + gun.AngleIncreaseModified.Theta - gun.AngleDecayModified.Theta * (now - lastFire).TotalSeconds,
            gun.MinAngleModified.Theta,
            gun.MaxAngleModified.Theta));
    }

    /// <summary>
    /// From -0.5 to 0.5: where in the spread the shot goes. Not a random number of one side, both have to know it
    /// </summary>
    public static float SpreadRoll(NetEntity gun, TimeSpan nextFire)
    {
        unchecked
        {
            var hash = (ulong) nextFire.Ticks * 0x9E3779B97F4A7C15UL ^ (uint) gun.Id * 0xC2B2AE3D27D4EB4FUL;
            hash = (hash ^ hash >> 30) * 0xBF58476D1CE4E5B9UL;
            hash = (hash ^ hash >> 27) * 0x94D049BB133111EBUL;
            hash ^= hash >> 31;
            return (hash >> 40) / (float) (1 << 24) - 0.5f;
        }
    }

    /// <summary>
    /// How far from the middle of the holder the trace starts
    /// </summary>
    protected float GetMuzzleDistance(EntityUid gun)
    {
        if (!TryComp<ST14MuzzleOffsetComponent>(gun, out var muzzle))
            return 0.4f;

        return TryComp<WieldableComponent>(gun, out var wield) && wield.Wielded ? muzzle.WieldedDistance : muzzle.Distance;
    }

    /// <param name="direction">Where the gun threw the bullet, the spread included</param>
    /// <param name="aim">Where the cursor is</param>
    public ST14ShotPath GetPath(
        EntityUid gun,
        EntityUid shooter,
        EntityUid map,
        Vector2 start,
        Vector2 direction,
        Vector2? aim,
        EntityUid? target,
        float range)
    {
        var height = GetHeight(shooter);
        var endHeight = height;
        direction = direction.Normalized();

        if (target is { } aimed && aim is { } cursor && !TerminatingOrDeleted(aimed) &&
            Transform(aimed) is { MapUid: { } targetMap } targetXform &&
            _zLevels.TryGetZLevelOffset(map, targetMap, out var offset))
        {
            var targetHeight = GetHeight(aimed);
            var rise = MathF.Abs(offset + targetHeight - height);
            var end = GetSeenPosition(aimed, targetXform, gun).Position;

            if ((offset != 0 || rise >= SameHeight) && IsAimedAt(cursor, end, rise))
            {
                direction = TurnTo(start, end, cursor, direction, out var distance);

                if (offset != 0)
                    return GetPathBetweenLevels(gun, shooter, map, targetMap, start, direction, distance, height, offset, targetHeight, aimed);

                endHeight = targetHeight;
            }
        }

        var (hit, length) = Trace(gun, shooter, map, start, direction, range, 0f, target);
        return new ST14ShotPath(map, map, start, start + direction * length, height, endHeight, hit);
    }

    /// <summary>
    /// Over the first half of the way the bullet is at the height of the shooter, over the second at that of the target
    /// </summary>
    private ST14ShotPath GetPathBetweenLevels(
        EntityUid gun,
        EntityUid shooter,
        EntityUid map,
        EntityUid targetMap,
        Vector2 start,
        Vector2 direction,
        float distance,
        float height,
        int offset,
        float targetHeight,
        EntityUid target)
    {
        var half = distance / 2f;
        if (FindWall(map, start, direction, half, target, _hive.IsHive(shooter)) is { } wall)
        {
            return new ST14ShotPath(map, map, start, start + direction * wall.Distance, height,
                MathHelper.Lerp(height, offset + targetHeight, wall.Distance / distance), wall.HitEntity);
        }

        var (hit, length) = Trace(gun, shooter, targetMap, start + direction * half, direction, half + Overshoot, half - NearTarget, target);
        return new ST14ShotPath(map, targetMap, start, start + direction * (half + length), height, targetHeight, hit);
    }

    /// <summary>
    /// The first thing on the line: walls where they are and bodies where the shooter saw them
    /// </summary>
    /// <param name="mobsFrom">Nearer than this the bullet flies over the heads</param>
    private (EntityUid? Hit, float Length) Trace(
        EntityUid gun,
        EntityUid shooter,
        EntityUid map,
        Vector2 start,
        Vector2 direction,
        float range,
        float mobsFrom,
        EntityUid? target)
    {
        EntityUid? hit = null;
        var length = range;
        if (!_mapQuery.TryComp(map, out var mapComp))
            return (null, 0f);

        var bug = _hive.IsHive(shooter);
        // a rock face lets the bullet by only on the way to the one aimed at, never past him
        var aimedThrough = -1f;
        if (target is { } aimed && _mobQuery.HasComp(aimed) && Transform(aimed) is { } aimedXform && aimedXform.MapUid == map)
            aimedThrough = Vector2.Dot(GetSeenPosition(aimed, aimedXform, gun).Position - start, direction);

        var ray = new CollisionRay(start, direction, BulletMask | (int) CollisionGroup.HighImpassable);
        foreach (var result in _physics.IntersectRayWithPredicate(mapComp.MapId,
                     ray,
                     range,
                     uid => uid == shooter || uid == gun || _mobQuery.HasComp(uid) || IsCover(uid, target) || bug && IsOfHive(uid) ||
                            !_aimThroughQuery.HasComp(uid) &&
                            (!_physicsQuery.TryComp(uid, out var body) || (body.CollisionLayer & BulletMask) == 0),
                     false))
        {
            if (result.Distance >= length || _aimThroughQuery.HasComp(result.HitEntity) && result.Distance < aimedThrough)
                continue;

            hit = result.HitEntity;
            length = result.Distance;
        }

        var mobs = EntityQueryEnumerator<MobStateComponent, PhysicsComponent, FixturesComponent, TransformComponent>();
        while (mobs.MoveNext(out var uid, out _, out var body, out var fixtures, out var xform))
        {
            if (xform.MapUid != map || uid == shooter || !body.CanCollide || IsCover(uid, target) || bug && IsOfHive(uid))
                continue;

            var (position, rotation) = GetSeenPosition(uid, xform, gun);
            var localStart = (-rotation).RotateVec(start - position);
            var localDirection = (-rotation).RotateVec(direction);

            foreach (var fixture in fixtures.Fixtures.Values)
            {
                if (!fixture.Hard || (fixture.CollisionLayer & BulletMask) == 0 ||
                    !TryHitShape(fixture.Shape, localStart, localDirection, out var distance) ||
                    distance >= length || distance < mobsFrom && uid != target)
                    continue;

                // the shooter stands in the body: it is hit only if the gun points at it
                if (distance <= 0f && uid != target && Vector2.Dot(localDirection, -localStart) <= 0f)
                    continue;

                hit = uid;
                length = distance;
            }
        }

        return (hit, length);
    }

    /// <summary>
    /// Lying bodies and the like: a bullet only hits them when it was aimed at them
    /// </summary>
    private bool IsCover(EntityUid uid, EntityUid? target)
    {
        return uid != target && _coverQuery.TryComp(uid, out var cover) && cover.Active;
    }

    /// <summary>
    /// What a bug shoots does not touch the hive, nor the shields of a living barricade
    /// </summary>
    private bool IsOfHive(EntityUid uid)
    {
        return _hive.IsHive(uid) || HasComp<ST14BarricadeShieldComponent>(uid);
    }

    private static bool TryHitShape(IPhysShape shape, Vector2 start, Vector2 direction, out float distance)
    {
        switch (shape)
        {
            case PhysShapeCircle circle:
            {
                distance = 0f;
                var to = circle.Position - start;
                var radius = circle.Radius + BulletRadius;
                var along = Vector2.Dot(to, direction);
                var left = radius * radius - (to.LengthSquared() - along * along);
                if (left < 0f)
                    return false;

                var depth = MathF.Sqrt(left);
                distance = MathF.Max(0f, along - depth);
                return along + depth >= 0f;
            }
            case PolygonShape polygon:
                return TryHitPolygon(polygon.Vertices, polygon.VertexCount, start, direction, out distance);
            default:
            {
                var box = shape.ComputeAABB(new Transform(0f), 0);
                return TryHitPolygon([box.BottomLeft, box.BottomRight, box.TopRight, box.TopLeft], 4, start, direction, out distance);
            }
        }
    }

    /// <summary>
    /// The line is cut by the edges of the shape, each moved out by the radius of the bullet
    /// </summary>
    private static bool TryHitPolygon(Vector2[] vertices, int count, Vector2 start, Vector2 direction, out float distance)
    {
        distance = 0f;
        var from = float.NegativeInfinity;
        var to = float.PositiveInfinity;

        for (var i = 0; i < count; i++)
        {
            var edge = vertices[(i + 1) % count] - vertices[i];
            if (edge.LengthSquared() < 1e-8f)
                continue;

            // the vertices go counter-clockwise, so this points out of the shape
            var normal = new Vector2(edge.Y, -edge.X).Normalized();
            var outside = Vector2.Dot(normal, start - vertices[i]) - BulletRadius;
            var speed = Vector2.Dot(normal, direction);

            if (MathF.Abs(speed) < 1e-6f)
            {
                if (outside > 0f)
                    return false;

                continue;
            }

            if (speed < 0f)
                from = MathF.Max(from, -outside / speed);
            else
                to = MathF.Min(to, -outside / speed);
        }

        distance = MathF.Max(0f, from);
        return from <= to && to >= 0f;
    }

    /// <summary>
    /// The line to somebody on another level or higher up, on stairs. The gun threw the bullet off the line to the cursor:
    /// it goes as far off the line to the target
    /// </summary>
    public static Vector2 TurnTo(Vector2 start, Vector2 end, Vector2 cursor, Vector2 direction, out float distance)
    {
        distance = Vector2.Distance(start, end);
        var line = distance > 0.01f ? (end - start) / distance : direction.Normalized();
        var aim = cursor - start;
        if (aim.LengthSquared() < 0.0001f || direction.LengthSquared() < 0.0001f)
            return line;

        return (direction.ToAngle() - aim.ToAngle()).RotateVec(line);
    }

    public static bool IsAimedAt(Vector2 cursor, Vector2 target, float rise)
    {
        return Vector2.Distance(cursor, target) <= rise * ST14SharedZLevelsSystem.ZLevelOffset + AimTolerance;
    }

    public float GetHeight(EntityUid uid)
    {
        return _zPhysQuery.TryComp(uid, out var zPhys) ? zPhys.LocalPosition : 0f;
    }

    /// <summary>
    /// The first wall on a piece of the way. People and bugs do not count, and neither do stairs: the one who climbs
    /// them stands above them
    /// </summary>
    /// <param name="bug">The shot is that of a bug: the shields of its hive are no walls to it</param>
    public RayCastResults? FindWall(EntityUid map, Vector2 start, Vector2 direction, float length, EntityUid target, bool bug = false)
    {
        if (length < 0.01f || !_mapQuery.TryComp(map, out var mapComp))
            return null;

        var ray = new CollisionRay(start, direction, BulletMask);
        var hits = _physics.IntersectRayWithPredicate(mapComp.MapId, ray, length, uid => uid == target || !IsWall(uid) || bug && IsOfHive(uid), false);
        return hits.Select(hit => (RayCastResults?) hit).FirstOrDefault();
    }

    private bool IsWall(EntityUid uid)
    {
        return _physicsQuery.TryComp(uid, out var body) &&
               body.BodyType == BodyType.Static &&
               !_mobQuery.HasComp(uid) &&
               !(_coverQuery.TryComp(uid, out var cover) && cover.Active) &&
               !(_highGroundQuery.TryComp(uid, out var ground) && ground.Stick);
    }
}
