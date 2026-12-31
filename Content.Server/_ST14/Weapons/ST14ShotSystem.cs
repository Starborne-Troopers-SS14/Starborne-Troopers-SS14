using System.Numerics;
using Content.Server.Administration.Logs;
using Content.Server.Effects;
using Content.Server.Movement.Components;
using Content.Server.Projectiles;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Weapons;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Camera;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Weapons;

/// <summary>
/// Instant bullets: the hit is decided where the shooter saw the bodies, not where they have run to while the shot was
/// on its way to the server
/// </summary>
public sealed partial class ST14ShotSystem : SharedST14ShotSystem
{
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private ColorFlashEffectSystem _flash = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private GunSystem _guns = default!;
    [Dependency] private ProjectileSystem _projectiles = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private ST14BugArmorSystem _bugArmor = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private EntityQuery<LagCompensationComponent> _lagQuery = default!;

    /// <summary>
    /// With a worse connection than this the shooter has to lead the target
    /// </summary>
    private static readonly TimeSpan MaxRewind = TimeSpan.FromSeconds(0.3);

    private const float SightRange = 20f;

    /// <summary>
    /// Fires the bullet if it is an instant one, the caller throws the others
    /// </summary>
    public bool TryShoot(EntityUid bullet, Vector2 direction, Entity<GunComponent> gun, EntityUid? user)
    {
        if (!TryComp<ST14InstantBulletComponent>(bullet, out var instant) ||
            !TryComp<ProjectileComponent>(bullet, out var projectile) ||
            direction.LengthSquared() < 0.0001f)
            return false;

        var xform = Transform(bullet);
        if (xform.MapUid is not { } map)
            return false;

        var shooter = user ?? gun.Owner;
        projectile.Weapon = gun;
        _projectiles.SetShooter(bullet, projectile, shooter);
        // it lives to the end of the tick for those who still ask about the shot, but touches nothing
        projectile.ProjectileSpent = true;
        _physics.SetCanCollide(bullet, false);
        QueueDel(bullet);

        Vector2? aim = gun.Comp.ShootCoordinates is { } cursor && cursor.IsValid(EntityManager)
            ? Xform.ToMapCoordinates(cursor).Position
            : null;

        var path = GetPath(gun, shooter, map, Xform.GetWorldPosition(xform), direction, aim, gun.Comp.Target, instant.Range);
        ShowPath(path, direction, gun, shooter, instant.Tracer, projectile.ImpactEffect);

        if (path.Hit is { } hit)
        {
            TryComp<ST14GunDamageComponent>(gun, out var modifier);
            var strength = instant.DamageAt(Vector2.Distance(path.Start, path.End), modifier?.Reach ?? 1f) * (modifier?.Multiplier ?? 1f);
            Hit((bullet, projectile), hit, shooter, direction.Normalized(), strength);
        }

        return true;
    }

    /// <summary>
    /// What a flying projectile does when it touches something
    /// </summary>
    private void Hit(Entity<ProjectileComponent> bullet, EntityUid target, EntityUid shooter, Vector2 direction, float strength)
    {
        var reflect = new ProjectileReflectAttemptEvent(bullet, bullet.Comp, false);
        RaiseLocalEvent(target, ref reflect);
        if (reflect.Cancelled)
            return;

        var before = new BeforeProjectileHitEvent(bullet.Comp.Damage * strength, target, shooter);
        RaiseLocalEvent(bullet, ref before);
        var ev = new ProjectileHitEvent(before.Damage * _damageable.UniversalProjectileDamageModifier, target, shooter);
        RaiseLocalEvent(bullet, ref ev);

        var name = ToPrettyString(target);
        using var shot = _bugArmor.Shoot(bullet);
        if (_damageable.TryChangeDamage(target, ev.Damage, out var dealt, bullet.Comp.IgnoreResistances, origin: shooter))
        {
            if (!Deleted(target))
                _flash.RaiseEffect(Color.Red, new List<EntityUid> { target }, Filter.Pvs(target, entityManager: EntityManager));

            _adminLog.Add(LogType.BulletHit,
                LogImpact.Medium,
                $"Projectile {ToPrettyString(bullet):projectile} shot by {ToPrettyString(shooter):user} hit {name:target} and dealt {dealt:damage} damage");
        }

        if (Deleted(target))
            return;

        _guns.PlayImpactSound(target, dealt, bullet.Comp.SoundHit, bullet.Comp.ForceSound);
        _recoil.KickCamera(target, direction);
    }

    /// <summary>
    /// Everybody around sees the trace and the sparks, except the shooter, who has seen them already
    /// </summary>
    private void ShowPath(ST14ShotPath path, Vector2 direction, EntityUid gun, EntityUid shooter, string tracer, string? impact)
    {
        var filter = Filter.Empty();
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is not { } viewer || viewer == shooter ||
                !TryComp(viewer, out TransformComponent? xform) || xform.MapUid is not { } map ||
                map != path.StartMap && !_zLevels.TryGetZLevelOffset(map, path.StartMap, out _))
                continue;

            var position = Xform.GetWorldPosition(xform);
            if (Vector2.Distance(position, Nearest(path.Start, path.End, position)) <= SightRange)
                filter.AddPlayer(session);
        }

        if (filter.Count == 0)
            return;

        var length = Vector2.Distance(path.Start, path.End);
        var line = length > 0.01f ? (path.End - path.Start) / length : direction.Normalized();
        RaiseNetworkEvent(new ST14TracerEvent
        {
            Tracer = tracer,
            StartMap = GetNetEntity(path.StartMap),
            EndMap = GetNetEntity(path.EndMap),
            Start = path.Start + line * MathF.Min(GetMuzzleDistance(gun), length),
            End = path.End,
            StartHeight = path.StartHeight,
            EndHeight = path.EndHeight,
        }, filter);

        if (impact != null && path.Hit != null)
            RaiseNetworkEvent(new ImpactEffectEvent(impact, GetNetCoordinates(new EntityCoordinates(path.EndMap, path.End))), filter);
    }

    private static Vector2 Nearest(Vector2 start, Vector2 end, Vector2 point)
    {
        var line = end - start;
        var length = line.LengthSquared();
        return length < 0.0001f ? start : start + line * Math.Clamp(Vector2.Dot(point - start, line) / length, 0f, 1f);
    }

    protected override (Vector2 Position, Angle Rotation) GetSeenPosition(EntityUid uid, TransformComponent xform, EntityUid gun)
    {
        if (!TryComp<GunComponent>(gun, out var comp) || comp.SeenTick is not { } seen || seen >= _timing.CurTick ||
            !_lagQuery.TryComp(uid, out var lag) || lag.Positions.Count == 0)
            return base.GetSeenPosition(uid, xform, gun);

        // the screen glides from the state before to the last one, so on average the shooter sees the middle between them
        var ago = TimeSpan.FromSeconds((_timing.CurTick.Value - seen.Value + 0.5) * _timing.TickPeriod.TotalSeconds);
        var time = _timing.CurTime - (ago > MaxRewind ? MaxRewind : ago);

        (TimeSpan Time, EntityCoordinates Coordinates, Angle Rotation)? before = null;
        (TimeSpan Time, EntityCoordinates Coordinates, Angle Rotation)? after = null;
        foreach (var position in lag.Positions)
        {
            if (position.Item1 > time)
            {
                after = position;
                break;
            }

            before = position;
        }

        // it has not moved since
        if (after is not { } next || !next.Coordinates.IsValid(EntityManager))
            return base.GetSeenPosition(uid, xform, gun);

        if (before is not { } last || last.Coordinates.EntityId != next.Coordinates.EntityId)
            return ToWorld(next.Coordinates, next.Rotation);

        // it stood at the last place until the tick it moved in
        var left = (next.Time - time).TotalSeconds / _timing.TickPeriod.TotalSeconds;
        var part = Math.Clamp(1f - (float) left, 0f, 1f);
        var between = Vector2.Lerp(last.Coordinates.Position, next.Coordinates.Position, part);
        return ToWorld(new EntityCoordinates(next.Coordinates.EntityId, between), Angle.Lerp(last.Rotation, next.Rotation, part));
    }

    private (Vector2, Angle) ToWorld(EntityCoordinates coordinates, Angle rotation)
    {
        return (Xform.ToMapCoordinates(coordinates).Position, Xform.GetWorldRotation(coordinates.EntityId) + rotation);
    }
}
