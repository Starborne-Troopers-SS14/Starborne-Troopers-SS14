using Content.Shared._ST14.Hive.Components;
using Content.Shared.Actions;
using Content.Shared.CombatMode;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Network;
using Robust.Shared.Physics.Events;

namespace Content.Shared._ST14.Hive;

/// <summary>
/// The bugs that shoot: their own body is the gun, and every shot is paid out of what they have of acid or shards. What they
/// shoot does not touch the hive. They shoot while the button of their shot is on, in combat mode they use their claws
/// </summary>
public sealed partial class ST14BugShotSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedGunSystem _guns = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;
    [Dependency] private ST14BugReserveSystem _reserve = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14ReserveAmmoProviderComponent, TakeAmmoEvent>(OnTakeAmmo);
        SubscribeLocalEvent<ST14ReserveAmmoProviderComponent, GetAmmoCountEvent>(OnAmmoCount);
        SubscribeLocalEvent<ST14HiveShotComponent, PreventCollideEvent>(OnPreventCollide);
        SubscribeLocalEvent<ST14LobbingComponent, ShotAttemptedEvent>(OnLobbingShot);

        SubscribeLocalEvent<ST14BugShooterComponent, MapInitEvent>(OnShooterMapInit);
        SubscribeLocalEvent<ST14BugShooterComponent, ComponentShutdown>(OnShooterShutdown);
        SubscribeLocalEvent<ST14BugShooterComponent, ST14BugShotActionEvent>(OnShotButton);
        SubscribeLocalEvent<ST14BugShooterComponent, ToggleCombatActionEvent>(OnCombatButton, before: new[] { typeof(SharedCombatModeSystem) });
        SubscribeLocalEvent<ST14BugShooterComponent, ShotAttemptedEvent>(OnShooterShot);
    }

    #region The button of the shot

    private void OnShooterMapInit(Entity<ST14BugShooterComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
        Dirty(ent);
    }

    private void OnShooterShutdown(Entity<ST14BugShooterComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    /// <summary>
    /// Whether a click of the player shoots now
    /// </summary>
    public bool Shoots(Entity<ST14BugShooterComponent?> bug)
    {
        return Resolve(bug, ref bug.Comp, false) && bug.Comp.On && _combat.IsInCombatMode(bug);
    }

    private void OnShotButton(Entity<ST14BugShooterComponent> ent, ref ST14BugShotActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        SetShooting(ent, !Shoots(ent.AsNullable()));
    }

    /// <summary>
    /// Shooting is a combat mode of its own: the bug faces the cursor and a click touches nothing. Only its button says so and
    /// not that of the claws
    /// </summary>
    public void SetShooting(Entity<ST14BugShooterComponent> ent, bool on)
    {
        ent.Comp.On = on;
        Dirty(ent);

        _combat.SetInCombatMode(ent, on);
        _actions.SetToggled(ent.Comp.ActionEntity, on);
        if (TryComp<CombatModeComponent>(ent, out var combat))
            _actions.SetToggled(combat.CombatToggleActionEntity, false);
    }

    /// <summary>
    /// From shooting the button of the combat mode goes over to the claws, it does not end the fight
    /// </summary>
    private void OnCombatButton(Entity<ST14BugShooterComponent> ent, ref ToggleCombatActionEvent args)
    {
        if (args.Handled)
            return;

        var shot = Shoots(ent.AsNullable());
        ent.Comp.On = false;
        Dirty(ent);
        _actions.SetToggled(ent.Comp.ActionEntity, false);
        if (!shot || !TryComp<CombatModeComponent>(ent, out var combat))
            return;

        args.Handled = true;
        _actions.SetToggled(combat.CombatToggleActionEntity, true);
        _popup.PopupEntity(Loc.GetString("action-popup-combat-enabled"), ent, ent);
    }

    private void OnShooterShot(Entity<ST14BugShooterComponent> ent, ref ShotAttemptedEvent args)
    {
        if (!Shoots(ent.AsNullable()))
            args.Cancel();
    }

    #endregion

    /// <summary>
    /// They fly for a second and more. Whoever a shot was meant for may be gone by then, and the clients must not be told of
    /// a target that is no more
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_net.IsClient)
            return;

        var query = EntityQueryEnumerator<ST14HiveShotComponent, TargetedProjectileComponent>();
        while (query.MoveNext(out var uid, out _, out var targeted))
        {
            if (TerminatingOrDeleted(targeted.Target))
                RemCompDeferred(uid, targeted);
        }
    }

    private void OnTakeAmmo(Entity<ST14ReserveAmmoProviderComponent> ent, ref TakeAmmoEvent args)
    {
        if (!TryComp<ST14BugReserveComponent>(ent, out var reserve))
            return;

        for (var i = 0; i < args.Shots; i++)
        {
            if (!_reserve.CanSpend(ent, ent.Comp.Cost))
            {
                args.Reason = _reserve.GetLack(ent, ent.Comp.Cost);
                return;
            }

            _reserve.Set((ent, reserve), _reserve.GetAmount(reserve) - ent.Comp.Cost);
            var shot = SpawnAtPosition(ent.Comp.Proto, args.Coordinates);
            args.Ammo.Add((shot, _guns.EnsureShootable(shot)));
        }
    }

    private void OnAmmoCount(Entity<ST14ReserveAmmoProviderComponent> ent, ref GetAmmoCountEvent args)
    {
        if (!TryComp<ST14BugReserveComponent>(ent, out var reserve) || ent.Comp.Cost <= 0f)
            return;

        args.Count = (int) (_reserve.GetAmount(reserve) / ent.Comp.Cost);
        args.Capacity = (int) (reserve.Max / ent.Comp.Cost);
    }

    private void OnPreventCollide(Entity<ST14HiveShotComponent> ent, ref PreventCollideEvent args)
    {
        // the shields of a living barricade are of the hive too
        if (_hive.IsHive(args.OtherEntity) || HasComp<ST14BarricadeShieldComponent>(args.OtherEntity))
            args.Cancelled = true;
    }

    /// <summary>
    /// With its mouth full of a glob the spitter does not spit
    /// </summary>
    private void OnLobbingShot(Entity<ST14LobbingComponent> ent, ref ShotAttemptedEvent args)
    {
        args.Cancel();
    }
}
