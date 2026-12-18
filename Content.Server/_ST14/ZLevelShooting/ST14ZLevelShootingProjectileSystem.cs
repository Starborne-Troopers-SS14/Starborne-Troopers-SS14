using System.Numerics;
using Content.Server._ST14.Weapons;
using Content.Server._ST14.ZLevels.Core;
using Content.Shared._ST14.Weapons;
using Content.Shared._ST14.ZLevelShooting;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._ST14.ZLevelShooting;

/// <summary>
/// A flying bullet aimed at somebody on another level or standing higher up, on stairs, is turned towards the target.
/// It keeps the spread of the gun and is stopped by the walls on its way. The guns of the troopers fire instant bullets,
/// see <see cref="SharedST14ShotSystem"/>
/// </summary>
public sealed partial class ST14ZProjectileSystem : EntitySystem
{
    [Dependency] private ST14ShotSystem _shots = default!;
    [Dependency] private ST14ZLevelsSystem _zLevels = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float SameHeight = 0.05f;
    private const float Overshoot = 0.5f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TargetedProjectileComponent, ProjectileShotEvent>(OnShot);
    }

    private void OnShot(Entity<TargetedProjectileComponent> ent, ref ProjectileShotEvent args)
    {
        var target = ent.Comp.Target;
        if (TerminatingOrDeleted(target) ||
            !TryComp<ProjectileComponent>(ent, out var projectile) ||
            projectile.Shooter is not { } shooter ||
            !TryComp<PhysicsComponent>(ent, out var physics) ||
            !TryComp<GunComponent>(projectile.Weapon, out var gun) ||
            gun.ShootCoordinates is not { } coordinates)
            return;

        var xform = Transform(ent);
        var targetXform = Transform(target);
        if (xform.MapUid is not { } map ||
            targetXform.MapUid is not { } targetMap ||
            !_zLevels.TryGetZLevelOffset(map, targetMap, out var offset))
            return;

        var from = _shots.GetHeight(shooter) - offset;
        var to = _shots.GetHeight(target);
        var rise = MathF.Abs(from - to);
        if (offset == 0 && rise < SameHeight)
            return;

        var start = _transform.GetWorldPosition(xform);
        var end = _transform.GetWorldPosition(targetXform);
        var aim = _transform.ToMapCoordinates(coordinates).Position;
        if (!SharedST14ShotSystem.IsAimedAt(aim, end, rise))
            return;

        var velocity = physics.LinearVelocity;
        var direction = SharedST14ShotSystem.TurnTo(start, end, aim, velocity, out var distance);

        // over the first half of the way the bullet is at the height of the shooter, over the second at that of the target
        var half = distance / 2f;
        // a wall on the level of the shooter: the bullet stays there and hits it
        var arrives = offset == 0 ||
                      _shots.FindWall(map, start, direction, half, target) == null && _zLevels.TryMove(ent, offset);

        _physics.SetLinearVelocity(ent, direction * velocity.Length(), body: physics);
        _transform.SetWorldRotation(ent, direction.ToWorldAngle() + projectile.Angle);

        if (!arrives)
            return;

        var flight = EnsureComp<ST14ZProjectileComponent>(ent);
        // on one level the bullet only looks higher or lower, it still hits everything on its way
        if (offset != 0)
        {
            flight.Target = target;
            flight.Wall = _shots.FindWall(targetMap, start + direction * half, direction, half, target)?.HitEntity;
        }

        flight.Origin = start;
        flight.Distance = distance;
        flight.From = from;
        flight.To = to;
        Dirty(ent, flight);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ST14ZProjectileComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var flight, out var xform))
        {
            if (flight.Target is not { } target)
                continue;

            if (!TerminatingOrDeleted(target) &&
                Vector2.Distance(_transform.GetWorldPosition(xform), flight.Origin) <= flight.Distance + Overshoot)
                continue;

            flight.Target = null;
            Dirty(uid, flight);
        }
    }
}
