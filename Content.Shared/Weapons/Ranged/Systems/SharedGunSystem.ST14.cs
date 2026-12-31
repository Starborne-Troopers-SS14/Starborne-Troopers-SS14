using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>
    /// ST14: throws a projectile of an ability with the body of a bug, past the ammunition, the pace and the spread of its
    /// own gun. Aimed at somebody on another level it gets there like the other shots, see <c>ST14ZProjectileSystem</c>
    /// </summary>
    public void ShootAt(Entity<GunComponent?> gun, EntityUid shot, EntityCoordinates to, EntityUid? target, float speed)
    {
        if (!Resolve(gun, ref gun.Comp))
            return;

        gun.Comp.ShootCoordinates = to;
        gun.Comp.Target = target;
        if (target is { } aimed && !TerminatingOrDeleted(aimed))
        {
            var targeted = EnsureComp<TargetedProjectileComponent>(shot);
            targeted.Target = aimed;
            Dirty(shot, targeted);
        }

        var direction = TransformSystem.ToMapCoordinates(to).Position - TransformSystem.GetWorldPosition(gun);
        if (direction.LengthSquared() < 0.0001f)
            direction = TransformSystem.GetWorldRotation(gun).ToWorldVec();

        ShootProjectile(shot, direction, default, gun, gun, speed);
    }
}
