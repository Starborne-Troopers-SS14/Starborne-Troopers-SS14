using Content.Shared._ST14.Weapons;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;

namespace Content.Server._ST14.Weapons;

/// <inheritdoc cref="ST14GunDamageComponent"/>
public sealed partial class ST14GunDamageSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnShot(Entity<ST14GunDamageComponent> ent, ref AmmoShotEvent args)
    {
        foreach (var uid in args.FiredProjectiles)
        {
            if (TryComp<ProjectileComponent>(uid, out var projectile))
                projectile.Damage *= ent.Comp.Multiplier;
        }
    }
}
