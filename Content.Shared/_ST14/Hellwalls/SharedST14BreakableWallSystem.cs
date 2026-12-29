using Content.Shared._ST14.Hive;
using Content.Shared.Damage.Systems;

namespace Content.Shared._ST14.Hellwalls;

/// <summary>
/// The hive breaks down the walls, stairs and gates of the engineers, and nobody else does: bullets, blasts and the
/// weapons of the troopers do nothing to them. A blow at a piece of a gate or of stairs hurts all of it
/// </summary>
public abstract partial class SharedST14BreakableWallSystem : EntitySystem
{
    [Dependency] protected DamageableSystem Damageable = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14BreakableWallComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
        SubscribeLocalEvent<ST14BreakableWallComponent, DamageDealtEvent>(OnDamageDealt);
    }

    private void OnBeforeDamage(Entity<ST14BreakableWallComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Damage.AnyPositive() && (args.Origin is not { } origin || !_hive.IsHive(origin)))
            args.Cancelled = true;
    }

    /// <summary>
    /// A piece keeps no damage of its own. What gets here has the resistances taken off already
    /// </summary>
    private void OnDamageDealt(Entity<ST14BreakableWallComponent> ent, ref DamageDealtEvent args)
    {
        if (ent.Comp.Whole is not { } whole || TerminatingOrDeleted(whole))
            return;

        Damageable.ChangeDamage(whole,
            args.Damage,
            ignoreResistances: true,
            interruptsDoAfters: args.InterruptsDoAfters,
            origin: args.Origin,
            ignoreGlobalModifiers: true);
    }
}
