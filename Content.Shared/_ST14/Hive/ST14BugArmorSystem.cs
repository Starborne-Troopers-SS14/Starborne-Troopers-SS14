using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.Weapons;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._ST14.Hive;

/// <summary>
/// What bullets, energy weapons and fire do to a bug: its hide, its resistances, and the plates that wear off under the bullets.
/// Damage does not say what dealt it: a bullet and the charge of an E-Pulse are both piercing. Whoever deals the damage of
/// a shot says so with <see cref="Shoot"/>, and it stays known while the damage is passed on, from a trooper in the claws to
/// the warrior that holds it or from one bug of a living barricade to all of them
/// </summary>
public sealed partial class ST14BugArmorSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;

    private static readonly ProtoId<DamageTypePrototype> Fire = "Heat";

    private ST14HitKind _hit = ST14HitKind.Other;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14BugResistanceComponent, DamageModifyEvent>(OnResistanceModify);
        SubscribeLocalEvent<ST14BugArmorComponent, DamageModifyEvent>(OnArmorModify);
        SubscribeLocalEvent<ST14BugArmorComponent, DamageDealtEvent>(OnArmorDealt);
    }

    /// <summary>
    /// Until this is disposed all damage is that of the shot
    /// </summary>
    public Shot Shoot(EntityUid bullet)
    {
        return new Shot(this, HasComp<ST14EnergyShotComponent>(bullet) ? ST14HitKind.Energy : ST14HitKind.Bullet);
    }

    /// <summary>
    /// What is left of the damage once the bug has taken it with its resistances and its plates. Nothing wears off
    /// </summary>
    public DamageSpecifier Soften(EntityUid uid, DamageSpecifier damage)
    {
        if (TryComp<ST14BugResistanceComponent>(uid, out var resistance))
            damage = Resist(resistance, damage);

        if (TryComp<ST14BugArmorComponent>(uid, out var armor))
            damage = Scale(damage, 1f - ShareNow(armor), 1f);

        return damage;
    }

    /// <summary>
    /// How much of the plates there is now
    /// </summary>
    public float GetAmount(ST14BugArmorComponent comp)
    {
        return ST14BugReserveSystem.Grown(comp.Amount, comp.Since, comp.Max, comp.FillTime, _timing.CurTime);
    }

    private void OnResistanceModify(Entity<ST14BugResistanceComponent> ent, ref DamageModifyEvent args)
    {
        // with plates it is done there, or it would be up to chance which of the two comes first
        if (!HasComp<ST14BugArmorComponent>(ent))
            args.Damage = Resist(ent.Comp, args.Damage);
    }

    private void OnArmorModify(Entity<ST14BugArmorComponent> ent, ref DamageModifyEvent args)
    {
        // the plates only take their share of what got through the hide
        if (TryComp<ST14BugResistanceComponent>(ent, out var resistance))
            args.Damage = Resist(resistance, args.Damage);

        var share = ShareNow(ent.Comp);
        if (share <= 0f)
            return;

        var before = DamageSpecifier.GetPositive(args.Damage).GetTotal();
        args.Damage = Scale(args.Damage, 1f - share, 1f);

        // what the plates took on themselves is gone from them
        var amount = GetAmount(ent.Comp);
        if (_net.IsServer && amount > 0f)
            Set(ent, amount - (before - DamageSpecifier.GetPositive(args.Damage).GetTotal()).Float());
    }

    /// <summary>
    /// Whatever hits the bug, its plates stop growing for a while
    /// </summary>
    private void OnArmorDealt(Entity<ST14BugArmorComponent> ent, ref DamageDealtEvent args)
    {
        if (_net.IsServer && args.AnyPositive && GetAmount(ent.Comp) is var amount && amount < ent.Comp.Max)
            Set(ent, amount);
    }

    public void Set(Entity<ST14BugArmorComponent> ent, float amount)
    {
        // less than the smallest damage there is, that is only left over from the sums
        ent.Comp.Amount = amount < 0.005f ? 0f : MathF.Min(amount, ent.Comp.Max);
        ent.Comp.Since = _timing.CurTime + ent.Comp.Rest;
        Dirty(ent);
    }

    /// <summary>
    /// The share of what is hitting the bug now that its plates take
    /// </summary>
    private float ShareNow(ST14BugArmorComponent comp)
    {
        if (_hit != ST14HitKind.Bullet)
            return 0f;

        return GetAmount(comp) > 0f ? comp.Share : comp.BrokenShare;
    }

    private DamageSpecifier Resist(ST14BugResistanceComponent comp, DamageSpecifier damage)
    {
        return _hit switch
        {
            ST14HitKind.Energy => Scale(damage, comp.Guns * comp.Energy, comp.Guns * comp.Energy),
            ST14HitKind.Bullet => Scale(damage, comp.Guns * comp.Bullets, comp.Guns * comp.Fire),
            _ => Scale(damage, 1f, comp.Fire),
        };
    }

    /// <summary>
    /// Only what hurts is changed, healing goes through as it is
    /// </summary>
    private static DamageSpecifier Scale(DamageSpecifier damage, float hit, float heat)
    {
        if (hit.Equals(1f) && heat.Equals(1f))
            return damage;

        var scaled = new DamageSpecifier();
        scaled.DamageDict.EnsureCapacity(damage.DamageDict.Count);
        foreach (var (type, value) in damage.DamageDict)
        {
            scaled.DamageDict[type] = value > 0 ? value * (type == Fire ? heat : hit) : value;
        }

        return scaled;
    }

    public readonly struct Shot : IDisposable
    {
        private readonly ST14BugArmorSystem _system;
        private readonly ST14HitKind _before;

        public Shot(ST14BugArmorSystem system, ST14HitKind kind)
        {
            _system = system;
            _before = system._hit;
            system._hit = kind;
        }

        public void Dispose()
        {
            _system._hit = _before;
        }
    }
}

/// <summary>
/// What hits a bug, as far as it matters to it
/// </summary>
public enum ST14HitKind : byte
{
    Other,
    Bullet,
    Energy,
}
