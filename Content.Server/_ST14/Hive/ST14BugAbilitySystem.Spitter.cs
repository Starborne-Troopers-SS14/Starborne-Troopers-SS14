using System.Numerics;
using Content.Shared._ST14.EnergyFence;
using Content.Shared._ST14.Hellwalls;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Server._ST14.Hive;

/// <summary>
/// The spitter: a glob of acid thrown over walls, the crushing spit and the caustic breath. Its plain spit is a gun of its
/// own body, see <see cref="ST14BugShotSystem"/>
/// </summary>
public sealed partial class ST14BugAbilitySystem
{
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private ST14AcidPoolSystem _pools = default!;
    [Dependency] private ST14AcidStreamSystem _streams = default!;
    [Dependency] private ST14BreathSystem _breath = default!;

    /// <summary>
    /// How far behind the face of a wall the crushing spit still reaches somebody, in tiles
    /// </summary>
    private const float WallDepth = 1f;

    private readonly HashSet<EntityUid> _near = new();
    private readonly List<Entity<ST14BreathingComponent>> _breathing = new();

    private void InitializeSpitter()
    {
        SubscribeLocalEvent<ST14AcidLobComponent, MapInitEvent>(OnLobMapInit);
        SubscribeLocalEvent<ST14AcidLobComponent, ComponentShutdown>(OnLobShutdown);
        SubscribeLocalEvent<ST14AcidLobComponent, ST14AcidLobActionEvent>(OnLob);
        SubscribeLocalEvent<ST14AcidLobComponent, ST14AcidLobDoAfterEvent>(OnLobGathered);

        SubscribeLocalEvent<ST14CrushSpitComponent, MapInitEvent>(OnCrushMapInit);
        SubscribeLocalEvent<ST14CrushSpitComponent, ComponentShutdown>(OnCrushShutdown);
        SubscribeLocalEvent<ST14CrushSpitComponent, ST14CrushSpitActionEvent>(OnCrush);
        SubscribeLocalEvent<ST14CrushShotComponent, ProjectileHitEvent>(OnCrushHit);

        SubscribeLocalEvent<ST14AcidBreathComponent, MapInitEvent>(OnBreathMapInit);
        SubscribeLocalEvent<ST14AcidBreathComponent, ComponentShutdown>(OnBreathShutdown);
        SubscribeLocalEvent<ST14AcidBreathComponent, ST14AcidBreathActionEvent>(OnBreath);
    }

    /// <summary>
    /// One thing at a time comes out of its mouth
    /// </summary>
    private bool IsMouthFull(EntityUid bug)
    {
        return HasComp<ST14LobbingComponent>(bug) || HasComp<ST14BreathingComponent>(bug);
    }

    #region Lob

    private void OnLobMapInit(Entity<ST14AcidLobComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnLobShutdown(Entity<ST14AcidLobComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnLob(Entity<ST14AcidLobComponent> ent, ref ST14AcidLobActionEvent args)
    {
        if (args.Handled || IsMouthFull(ent))
            return;

        if (IsWalking(ent))
        {
            _popup.PopupEntity(Loc.GetString("st14-bug-lob-walking"), ent, ent);
            return;
        }

        var aim = _arcs.Aim(ent, _transform.ToMapCoordinates(args.Target).Position, ent.Comp.Range);
        if (!aim.Lands)
        {
            _popup.PopupEntity(Loc.GetString("st14-bug-arc-rock"), ent, ent);
            return;
        }

        if (!_reserve.CheckSpend(ent, ent.Comp.Cost))
            return;

        var gathering = new DoAfterArgs(EntityManager, ent, ent.Comp.WindUp, new ST14AcidLobDoAfterEvent(aim.End), ent)
        {
            BreakOnMove = true,
            MovementThreshold = 0.2f,
        };
        if (!_doAfter.TryStartDoAfter(gathering))
            return;

        args.Handled = true;
        var lobbing = EnsureComp<ST14LobbingComponent>(ent);
        lobbing.Start = _timing.CurTime;
        lobbing.End = _timing.CurTime + ent.Comp.WindUp;
        Dirty(ent, lobbing);
        _audio.PlayPvs(ent.Comp.WindUpSound, ent);
    }

    private void OnLobGathered(Entity<ST14AcidLobComponent> ent, ref ST14AcidLobDoAfterEvent args)
    {
        RemComp<ST14LobbingComponent>(ent);
        if (args.Handled)
            return;

        args.Handled = true;
        if (args.Cancelled)
        {
            _popup.PopupEntity(Loc.GetString("st14-bug-lob-broken"), ent, ent);
            return;
        }

        var aim = _arcs.Aim(ent, args.Point, ent.Comp.Range);
        if (!aim.Lands || !_reserve.TrySpend(ent, ent.Comp.Cost))
            return;

        StartCooldown(ent.Comp.ActionEntity, ent.Comp.Cooldown);
        _audio.PlayPvs(ent.Comp.Sound, ent);

        var distance = Vector2.Distance(aim.Start, aim.End);
        var time = ent.Comp.Flight.GetTime(distance);
        ShowFlights(ST14ArcLook.Acid,
            aim,
            new List<ST14ArcShot>
            {
                new(GetNetEntity(aim.Landing.Map), aim.End, aim.Landing.Height, ent.Comp.Flight.GetRise(distance), TimeSpan.Zero, time),
            });

        var bug = ent.Owner;
        var lob = ent.Comp;
        _flights.Add((_timing.CurTime + time, () => BurstGlob(bug, lob, aim)));
    }

    /// <summary>
    /// The glob has come down. The wall it was thrown at may be gone by now, so the place is looked for once more
    /// </summary>
    private void BurstGlob(EntityUid bug, ST14AcidLobComponent lob, ST14Throw from)
    {
        if (TerminatingOrDeleted(from.Map) || !_zLevels.TryGetLanding(from.Map, from.Open, from.End, out var landing))
            return;

        _audio.PlayPvs(lob.LandSound, new EntityCoordinates(landing.Map, from.End));
        foreach (var victim in FindVictims(landing.Map, landing.Height, from.End, lob.HitRadius))
        {
            Hurt(victim, lob.Damage, bug);
            _popup.PopupEntity(Loc.GetString("st14-bug-lob-hit"), victim, victim, PopupType.LargeCaution);
        }

        _pools.Spill(from, from.End, lob.Pool, bug);
    }

    #endregion

    #region Crushing spit

    private void OnCrushMapInit(Entity<ST14CrushSpitComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnCrushShutdown(Entity<ST14CrushSpitComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnCrush(Entity<ST14CrushSpitComponent> ent, ref ST14CrushSpitActionEvent args)
    {
        if (args.Handled || IsMouthFull(ent) || !_reserve.TrySpend(ent, ent.Comp.Cost))
            return;

        args.Handled = true;
        _guns.ShootAt(ent.Owner, Spawn(ent.Comp.Shot, _transform.GetMapCoordinates(ent)), args.Target, args.Entity, ent.Comp.Speed);
        _audio.PlayPvs(ent.Comp.Sound, ent);
    }

    /// <summary>
    /// The spit does its own damage to what it hits. Here the others get their part of it
    /// </summary>
    private void OnCrushHit(Entity<ST14CrushShotComponent> ent, ref ProjectileHitEvent args)
    {
        var target = args.Target;
        if (ent.Comp.Spent || TerminatingOrDeleted(target) || Transform(target).MapUid is not { } map)
            return;

        ent.Comp.Spent = true;
        _audio.PlayPvs(ent.Comp.Sound, target);

        if (IsBuilding(target))
        {
            // only the one behind it, or on top of it
            if (FindBehind(ent, target, map, ent.Comp.Radius) is { } behind)
                Hurt(behind, args.Damage, args.Shooter);

            return;
        }

        if (!_mobQuery.HasComp(target) || _hive.IsHive(target))
            return;

        var point = _transform.GetWorldPosition(target);
        if (HasBuilding(map, point, ent.Comp.Radius))
            return;

        var others = ent.Comp.MaxTargets - 1;
        foreach (var victim in FindVictims(map, null, point, ent.Comp.Radius).ToArray())
        {
            if (victim == target || !_arcs.IsAt(victim, GetHeight(target)))
                continue;

            if (others-- <= 0)
                return;

            Hurt(victim, args.Damage * ent.Comp.Share, args.Shooter);
        }
    }

    private EntityUid? FindBehind(EntityUid shot, EntityUid building, EntityUid map, float radius)
    {
        var way = TryComp<PhysicsComponent>(shot, out var body) && body.LinearVelocity.LengthSquared() > 0.01f
            ? body.LinearVelocity.Normalized()
            : _transform.GetWorldRotation(shot).ToWorldVec();
        var behind = _transform.GetWorldPosition(shot) + way * WallDepth;
        if (FindVictims(map, null, behind, radius) is { Count: > 0 } found)
            return found[0];

        return _zLevels.TryMapUp(map, out var above) &&
               FindVictims(above, null, _transform.GetWorldPosition(building), radius) is { Count: > 0 } onTop
            ? onTop[0]
            : null;
    }

    private bool HasBuilding(EntityUid map, Vector2 point, float radius)
    {
        // whoever stands on a wall has it on the level below
        return Look(map) || _zLevels.TryMapDown(map, out var below) && !_zLevels.HasFloor(map, point) && Look(below);

        bool Look(EntityUid level)
        {
            _near.Clear();
            _lookup.GetEntitiesInRange(Transform(level).MapID, point, radius, _near, LookupFlags.Static | LookupFlags.Sensors);
            foreach (var uid in _near)
            {
                if (IsBuilding(uid))
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// What the engineers put up: walls, gates and stairs with all their pieces, and the pylons of the fence
    /// </summary>
    private bool IsBuilding(EntityUid uid)
    {
        return HasComp<ST14BreakableWallComponent>(uid) || HasComp<ST14EnergyPylonComponent>(uid);
    }

    #endregion

    #region Breath

    private void OnBreathMapInit(Entity<ST14AcidBreathComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnBreathShutdown(Entity<ST14AcidBreathComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnBreath(Entity<ST14AcidBreathComponent> ent, ref ST14AcidBreathActionEvent args)
    {
        if (args.Handled || IsMouthFull(ent) || !_reserve.TrySpend(ent, ent.Comp.Cost))
            return;

        args.Handled = true;
        var way = _transform.ToMapCoordinates(args.Target).Position - _transform.GetWorldPosition(ent);
        if (way.LengthSquared() > 0.01f)
            _transform.SetWorldRotation(ent, way.ToWorldAngle());

        var breathing = EnsureComp<ST14BreathingComponent>(ent);
        breathing.Start = _timing.CurTime;
        breathing.End = _timing.CurTime + ent.Comp.Duration;
        breathing.Slowdown = ent.Comp.Slowdown;
        breathing.Roar = _audio.PlayPvs(ent.Comp.Sound, ent)?.Entity;
        Dirty(ent, breathing);
        _movement.RefreshMovementSpeedModifiers(ent.Owner);
        _audio.PlayPvs(ent.Comp.StartSound, ent);
    }

    private void UpdateBreath(TimeSpan now)
    {
        _breathing.Clear();
        var query = EntityQueryEnumerator<ST14BreathingComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            _breathing.Add((uid, comp));
        }

        foreach (var ent in _breathing)
        {
            if (now >= ent.Comp.End || _mobState.IsDead(ent) || !TryComp<ST14AcidBreathComponent>(ent, out var breath))
            {
                // when the breath ends by itself the roar dies away by itself
                if (now < ent.Comp.End)
                    _audio.Stop(ent.Comp.Roar);

                RemComp(ent, ent.Comp);
                continue;
            }

            _breath.Follow(ent);
            _streams.Breathe(ent, breath, ent.Comp.Start, now);
        }
    }

    #endregion

    private float GetHeight(EntityUid uid)
    {
        return TryComp<ST14ZPhysicsComponent>(uid, out var zPhys) ? zPhys.LocalPosition : 0f;
    }

    /// <summary>
    /// A bug hurts somebody from afar, and its hive thanks it for that as for its claws
    /// </summary>
    private void Hurt(EntityUid victim, DamageSpecifier damage, EntityUid? bug)
    {
        var origin = bug is { } alive && !TerminatingOrDeleted(alive) ? bug : null;
        if (_damage.TryChangeDamage(victim, damage, out var dealt, origin: origin) && origin is { } shooter)
            _hivePoints.AddDamagePoints(shooter, dealt);
    }
}
