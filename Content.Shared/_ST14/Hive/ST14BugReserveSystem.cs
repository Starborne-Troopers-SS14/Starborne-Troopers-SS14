using Content.Shared._ST14.Hive.Components;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Shared._ST14.Hive;

/// <summary>
/// Counts the reserves of the bugs and takes the price of their abilities out of them
/// </summary>
public sealed partial class ST14BugReserveSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private EntityQuery<ST14BugReserveComponent> _reserveQuery = default!;

    /// <summary>
    /// A price that is off by a rounding error is still paid
    /// </summary>
    private const float Slack = 0.001f;

    /// <summary>
    /// How much there is of something that has been growing evenly since a moment
    /// </summary>
    public static float Grown(float? amount, TimeSpan since, float max, TimeSpan fillTime, TimeSpan now)
    {
        if (amount is not { } then)
            return max;

        var grown = now > since && fillTime > TimeSpan.Zero ? (float) ((now - since) / fillTime) * max : 0f;
        return Math.Clamp(then + grown, 0f, max);
    }

    /// <summary>
    /// How much the bug has now
    /// </summary>
    public float GetAmount(ST14BugReserveComponent comp)
    {
        return Grown(comp.Amount, comp.Since, comp.Max, comp.FillTime, _timing.CurTime);
    }

    /// <inheritdoc cref="GetAmount(ST14BugReserveComponent)"/>
    public float GetAmount(EntityUid uid)
    {
        return _reserveQuery.TryComp(uid, out var comp) ? GetAmount(comp) : 0f;
    }

    /// <summary>
    /// Whether the bug can pay. One without a reserve pays nothing
    /// </summary>
    public bool CanSpend(EntityUid uid, float price)
    {
        return !_reserveQuery.TryComp(uid, out var comp) || GetAmount(comp) + Slack >= price;
    }

    /// <summary>
    /// Whether the bug can pay, and if it cannot, its player is told how much is missing
    /// </summary>
    public bool CheckSpend(EntityUid uid, float price)
    {
        if (CanSpend(uid, price))
            return true;

        _popup.PopupEntity(GetLack(uid, price), uid, uid);
        return false;
    }

    /// <summary>
    /// Takes the price of an ability. False, and a word to the player, when there is not enough
    /// </summary>
    public bool TrySpend(EntityUid uid, float price)
    {
        if (!CheckSpend(uid, price))
            return false;

        if (_reserveQuery.TryComp(uid, out var comp))
            Set((uid, comp), GetAmount(comp) - price);

        return true;
    }

    /// <summary>
    /// "Not enough acid: it takes 50 and you have 12"
    /// </summary>
    public string GetLack(EntityUid uid, float price)
    {
        var kind = _reserveQuery.TryComp(uid, out var comp) ? comp.Kind : ST14BugReserve.Stamina;
        return Loc.GetString("st14-bug-reserve-lack",
            ("kind", kind.ToString().ToLowerInvariant()),
            ("price", (int) MathF.Ceiling(price)),
            ("amount", (int) GetAmount(uid)));
    }

    public void Set(Entity<ST14BugReserveComponent> ent, float amount)
    {
        ent.Comp.Amount = Math.Clamp(amount, 0f, ent.Comp.Max);
        ent.Comp.Since = _timing.CurTime;
        Dirty(ent);
    }
}
