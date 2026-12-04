#nullable enable
using Content.Shared._ST14.Medicine;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// How hurt a body is, for the stock tests: a trooper keeps no station damage, the medicine takes every hit over as
/// trauma of a part, poison or a brain short of oxygen, so a test that waits for station damage on a human sees none
/// </summary>
public static class ST14TestDamage
{
    public static float Taken(IEntityManager entMan, EntityUid uid)
    {
        var total = 0f;
        if (entMan.TryGetComponent(uid, out DamageableComponent? damageable))
            total += entMan.System<DamageableSystem>().GetPositiveDamage((uid, damageable)).GetTotal().Float();

        if (entMan.TryGetComponent(uid, out ST14WoundsComponent? wounds))
            total += ST14Vitals.Total(wounds) + wounds.Hypoxia;

        return total;
    }
}
