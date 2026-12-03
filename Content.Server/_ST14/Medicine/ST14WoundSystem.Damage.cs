using System.Linq;
using Content.Shared._ST14.Medicine;
using Content.Shared.Alert;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DamageOverlay;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Medicine;

/// <summary>
/// The station damage is off for troopers: a body has no station damage at all, every hit becomes trauma of the part
/// it landed on, poison in the organs or a brain going without oxygen, and the body goes down and dies by these, by
/// the blood it has left and by its heart. The part of the trauma an open wound stands for stays until the wound
/// heals, a bruise without a wound fades by itself. A body in critical state waits for a medic
/// </summary>
public sealed partial class ST14WoundSystem
{
    private static readonly ProtoId<AlertPrototype> HealthAlert = "HumanHealth";
    private static readonly ProtoId<AlertPrototype> CritAlert = "HumanCrit";
    private static readonly ProtoId<AlertPrototype> DeadAlert = "HumanDead";

    // trauma one point of wound severity stands for, by the kind of the wound
    private const float CutTrauma = 35f;
    private const float PunctureTrauma = 40f;
    private const float BurnTrauma = 40f;
    private const float FractureTrauma = 20f;
    private const float MalunionTrauma = 10f;
    private const float StumpTrauma = 30f;

    // trauma without a wound behind it that fades every second
    private const float FadePerSecond = 1.5f;

    // a fresh bruise stays this long before it starts to fade
    private static readonly TimeSpan FadeDelay = TimeSpan.FromSeconds(5);

    // the brain without oxygen every second: a stopped heart, one pumped by hand, and how fast it comes back
    private const float ArrestHypoxia = 1.1f;
    private const float CprHypoxia = 0.25f;
    private const float HypoxiaRecovery = 1f;

    /// <summary>
    /// A shock this strong can stop the heart
    /// </summary>
    private const float HeartStoppingShock = 20f;

    // the station damage types and what they do to a trooper
    private static readonly HashSet<string> TraumaTypes = new() { "Slash", "Piercing", "Blunt", "Heat", "Cold", "Shock", "Caustic", "Structural" };
    private static readonly HashSet<string> ToxicTypes = new() { "Poison", "Radiation", "Cellular" };
    private const string AirType = "Asphyxiation";

    /// <summary>
    /// When a body last took damage: its bruises fade only some seconds after the last hit
    /// </summary>
    private readonly Dictionary<EntityUid, TimeSpan> _lastHit = new();

    /// <summary>
    /// Takes the station damage off the body: nothing piles up as station damage and nothing station-side decides
    /// when the body goes down
    /// </summary>
    private void TakeOverDamage(EntityUid uid)
    {
        RemComp<InjurableComponent>(uid);
        MirrorThresholds(uid, MobState.Alive);
    }

    /// <summary>
    /// The station thresholds stay on the body for everything that reads them, a suit sensor or a defibrillator, but
    /// they always say the body is in the state the medicine put it in: with no station damage they never move it
    /// </summary>
    private void MirrorThresholds(EntityUid uid, MobState state)
    {
        if (!TryComp<MobThresholdsComponent>(uid, out var thresholds) || AtZero(uid, state, thresholds))
            return;

        // the other states move up out of the way first, the one standing at zero before the rest: a state above
        // the current one left at zero would make the thresholds divide by it
        var others = MobStates.Where(s => s != state).OrderBy(s => AtZero(uid, s, thresholds) ? 0 : 1);
        var threshold = 100;
        foreach (var other in others)
        {
            _thresholds.SetMobStateThreshold(uid, threshold, other, thresholds);
            threshold += 100;
        }

        _thresholds.SetMobStateThreshold(uid, FixedPoint2.Zero, state, thresholds);
    }

    private static readonly MobState[] MobStates = { MobState.Alive, MobState.Critical, MobState.Dead };

    private bool AtZero(EntityUid uid, MobState state, MobThresholdsComponent thresholds)
    {
        return _thresholds.TryGetThresholdForState(uid, state, out var value, thresholds) && value == FixedPoint2.Zero;
    }

    /// <summary>
    /// The station suicide deals the damage that would reach the death threshold, of a kind that may mean nothing to
    /// a trooper: whatever it did, the body dies
    /// </summary>
    private void OnSuicide(EntityUid uid, ST14WoundsComponent comp, SuicideEvent args)
    {
        if (args.Handled && !_mobState.IsDead(uid))
            FinishOff(uid);
    }

    /// <summary>
    /// Puts a hit, or a healing, on the body: trauma of the part, poison, a brain short of oxygen. Returns the
    /// physical damage of the hit
    /// </summary>
    private float Absorb(Entity<ST14WoundsComponent> ent, DamageSpecifier damage, ST14BodyZone zone)
    {
        var comp = ent.Comp;
        var hit = 0f;
        var heal = 0f;
        foreach (var (type, value) in damage.DamageDict)
        {
            var amount = value.Float();
            if (TraumaTypes.Contains(type))
            {
                if (amount > 0f)
                    hit += amount;
                else
                    heal -= amount;
            }
            else if (ToxicTypes.Contains(type))
            {
                comp.Toxic = MathF.Max(0f, comp.Toxic + amount);
            }
            else if (type == AirType)
            {
                comp.Hypoxia = Math.Clamp(comp.Hypoxia + amount, 0f, comp.DeadHypoxia);
            }
        }

        if (hit > 0f)
            AddTrauma(comp, zone, hit);

        if (heal > 0f)
            HealTrauma(comp, heal);

        Dirty(ent);
        return hit;
    }

    /// <summary>
    /// An arm or a leg takes only so much: the rest of the hit goes on into the body
    /// </summary>
    private static void AddTrauma(ST14WoundsComponent comp, ST14BodyZone zone, float amount)
    {
        var current = comp.Trauma.GetValueOrDefault(zone);
        if (ST14Zones.IsLimb(zone))
        {
            var taken = MathF.Min(amount, MathF.Max(0f, comp.LimbMax - current));
            comp.Trauma[zone] = current + taken;
            amount -= taken;
            if (amount <= 0f)
                return;

            zone = ST14BodyZone.Torso;
            current = comp.Trauma.GetValueOrDefault(zone);
        }

        comp.Trauma[zone] = current + amount;
    }

    /// <summary>
    /// Heals trauma over the parts, each by its share of all of it
    /// </summary>
    private static void HealTrauma(ST14WoundsComponent comp, float amount)
    {
        var total = comp.Trauma.Values.Sum();
        if (total <= 0f)
            return;

        var part = MathF.Min(1f, amount / total);
        foreach (var zone in comp.Trauma.Keys.ToList())
        {
            var left = comp.Trauma[zone] * (1f - part);
            if (left <= 0.01f)
                comp.Trauma.Remove(zone);
            else
                comp.Trauma[zone] = left;
        }
    }

    /// <summary>
    /// Heals a body the way a shock that caught the heart does: the brain gets its oxygen and some trauma goes
    /// </summary>
    public void Heal(EntityUid uid, float amount)
    {
        if (!TryComp<ST14WoundsComponent>(uid, out var comp))
            return;

        comp.Hypoxia = MathF.Max(0f, comp.Hypoxia - amount);
        HealTrauma(comp, amount);
        Dirty(uid, comp);
        UpdateState((uid, comp));
    }

    /// <summary>
    /// The brain goes without oxygen a while longer
    /// </summary>
    public void AddHypoxia(EntityUid uid, float amount)
    {
        if (!TryComp<ST14WoundsComponent>(uid, out var comp))
            return;

        comp.Hypoxia = Math.Clamp(comp.Hypoxia + amount, 0f, comp.DeadHypoxia);
        Dirty(uid, comp);
        UpdateState((uid, comp));
    }

    /// <summary>
    /// The killing blow of a bug: just enough trauma to kill, so a medic in time can still bring the body back
    /// </summary>
    public void FinishOff(EntityUid uid)
    {
        if (!TryComp<ST14WoundsComponent>(uid, out var comp))
            return;

        var missing = comp.DeadTrauma - ST14Vitals.Total(comp) + 1f;
        if (missing > 0f)
            comp.Trauma[ST14BodyZone.Torso] = comp.Trauma.GetValueOrDefault(ST14BodyZone.Torso) + missing;

        Dirty(uid, comp);
        UpdateState((uid, comp));
    }

    /// <summary>
    /// Sets the trauma of one part outright, for tests and admin commands
    /// </summary>
    public void SetTrauma(EntityUid uid, ST14BodyZone zone, float amount)
    {
        if (!TryComp<ST14WoundsComponent>(uid, out var comp))
            return;

        if (amount <= 0f)
            comp.Trauma.Remove(zone);
        else
            comp.Trauma[zone] = amount;

        Dirty(uid, comp);
        UpdateState((uid, comp));
        ShowVitals((uid, comp));
    }

    /// <summary>
    /// A hit the station damage would have taken: the systems that answer a hurt body (a do-after broken by the
    /// hit, a sleeper woken up, the kill tracker) still hear of it, with the station damage of the body left at zero
    /// </summary>
    private void TellDamaged(EntityUid uid, DamageSpecifier damage, bool interrupts, EntityUid? origin)
    {
        if (TryComp<DamageableComponent>(uid, out var damageable))
            RaiseLocalEvent(uid, new DamageChangedEvent(damageable, damage, interrupts, origin));
    }

    /// <summary>
    /// The part of the trauma no open wound stands for fades, some seconds after the last hit
    /// </summary>
    private void FadeTrauma(Entity<ST14WoundsComponent> ent, DrugEffects drugs)
    {
        // a body in critical state is the medic's: it does not crawl out of it on its own
        if (_mobState.IsIncapacitated(ent))
            return;

        if (_lastHit.TryGetValue(ent, out var hit))
        {
            if (_timing.CurTime < hit + FadeDelay)
                return;

            _lastHit.Remove(ent);
        }

        var backed = new Dictionary<ST14BodyZone, float>();
        foreach (var wound in ent.Comp.Wounds)
        {
            var trauma = wound.Kind switch
            {
                ST14WoundKind.Cut => wound.Severity * CutTrauma,
                ST14WoundKind.Puncture => wound.Severity * PunctureTrauma,
                ST14WoundKind.Burn => wound.Severity * BurnTrauma,
                ST14WoundKind.Fracture => FractureTrauma,
                ST14WoundKind.Malunion => MalunionTrauma,
                ST14WoundKind.Stump => StumpTrauma,
                _ => 0f,
            };

            backed[wound.Zone] = backed.GetValueOrDefault(wound.Zone) + trauma;
        }

        var fade = FadePerSecond * (1f + MathF.Max(0f, drugs.Regeneration));
        foreach (var zone in ent.Comp.Trauma.Keys.ToList())
        {
            var current = ent.Comp.Trauma[zone];
            var excess = current - backed.GetValueOrDefault(zone);
            if (excess <= 0.01f)
                continue;

            var left = current - MathF.Min(excess, fade);
            if (left <= 0.01f)
                ent.Comp.Trauma.Remove(zone);
            else
                ent.Comp.Trauma[zone] = left;
        }
    }

    /// <summary>
    /// The brain runs out of oxygen while the heart stands still and gets it back while the heart beats
    /// </summary>
    private void Oxygen(Entity<ST14WoundsComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        if (comp.Heart == ST14HeartState.Arrest)
        {
            var pumped = _cpr.TryGetValue(ent, out var until) && now < until;
            comp.Hypoxia = MathF.Min(comp.DeadHypoxia, comp.Hypoxia + (pumped ? CprHypoxia : ArrestHypoxia));
        }
        else if (!_mobState.IsIncapacitated(ent) && comp.Blood >= comp.CritBlood)
        {
            comp.Hypoxia = MathF.Max(0f, comp.Hypoxia - HypoxiaRecovery);
        }
    }

    /// <summary>
    /// Whether the body is up, down or dead by its trauma, its blood and its brain. Only a medic brings back the dead
    /// </summary>
    private void UpdateState(Entity<ST14WoundsComponent> ent)
    {
        if (!TryComp<MobStateComponent>(ent, out var mobState) || mobState.CurrentState == MobState.Dead)
            return;

        if (LethalCause(ent.Comp) is { } cause)
        {
            ent.Comp.Cause = cause;
            Dirty(ent);

            // the sleep of a stopped heart ends before death does, or the two take the snoring off twice
            _status.TryRemoveStatusEffect(ent, ForcedSleep);
            _mobState.ChangeMobState(ent, MobState.Dead, mobState);
            _popup.PopupEntity(Loc.GetString($"st14-death-{cause.ToString().ToLowerInvariant()}"), ent, ent, PopupType.LargeCaution);
            return;
        }

        var comp = ent.Comp;
        var down = ST14Vitals.Total(comp) >= comp.CritTrauma || comp.Blood < comp.CritBlood || comp.Hypoxia >= comp.CritHypoxia;
        var state = down ? MobState.Critical : MobState.Alive;
        if (mobState.CurrentState != state)
            _mobState.ChangeMobState(ent, state, mobState);
    }

    private static ST14DeathCause? LethalCause(ST14WoundsComponent comp)
    {
        if (comp.Trauma.GetValueOrDefault(ST14BodyZone.Head) >= comp.HeadLethal)
            return ST14DeathCause.Head;

        if (ST14Vitals.Total(comp) >= comp.DeadTrauma)
            return ST14DeathCause.Trauma;

        if (comp.Blood <= comp.DeadBlood)
            return ST14DeathCause.Blood;

        if (comp.Hypoxia >= comp.DeadHypoxia)
            return comp.Heart == ST14HeartState.Arrest ? ST14DeathCause.Heart : ST14DeathCause.Hypoxia;

        return null;
    }

    /// <summary>
    /// A shock on a dead body that is not lethal any more brings it back into crit, to fight for its heart
    /// </summary>
    private void TryRevive(Entity<ST14WoundsComponent> ent, EntityUid user)
    {
        if (!_mobState.IsDead(ent) || HasComp<UnrevivableComponent>(ent))
            return;

        var comp = ent.Comp;

        // the shock gets the brain going again, as far as the edge of a crit
        comp.Hypoxia = MathF.Min(comp.Hypoxia, comp.CritHypoxia);
        Dirty(ent);
        if (LethalCause(comp) != null)
            return;

        comp.Cause = ST14DeathCause.None;
        comp.Heart = ST14HeartState.Normal;
        comp.Pulse = 50;
        comp.ArrhythmiaTime = 0f;

        _mobState.ChangeMobState(ent, MobState.Critical, origin: user);
        _dying.BigBeat(ent);
    }

    private void OnRejuvenate(Entity<ST14WoundsComponent> ent, ref RejuvenateEvent args)
    {
        var comp = ent.Comp;
        comp.Wounds.Clear();
        comp.Tourniquets.Clear();
        comp.Trauma.Clear();
        comp.Toxic = 0f;
        comp.Hypoxia = 0f;
        comp.Pain = 0f;
        comp.PainSpike = 0f;
        comp.Blood = 1f;
        comp.Bleeding = 0f;
        comp.Heart = ST14HeartState.Normal;
        comp.Pulse = 72;
        comp.HeartLoad = 0f;
        comp.ArrhythmiaTime = 0f;
        comp.Cause = ST14DeathCause.None;
        _lastHit.Remove(ent);
        _cpr.Remove(ent);
        Dirty(ent);

        _mobState.ChangeMobState(ent, MobState.Alive);
        _effects.Refresh(ent);
        ShowVitals(ent);
    }

    /// <summary>
    /// The health icon and the darkening of the screen, by the medicine of the troopers
    /// </summary>
    private void ShowVitals(Entity<ST14WoundsComponent> ent)
    {
        if (!TryComp<MobStateComponent>(ent, out var mobState))
            return;

        var comp = ent.Comp;
        switch (mobState.CurrentState)
        {
            case MobState.Alive:
                ShowAlert(ent, HealthAlert, 1f - ST14Vitals.HealthLeft(comp));
                break;
            case MobState.Critical:
                ShowAlert(ent, CritAlert, comp.Hypoxia / comp.DeadHypoxia);
                break;
            default:
                _alerts.ShowAlert(ent.Owner, DeadAlert);
                break;
        }

        if (!TryComp<DamageOverlayComponent>(ent, out var overlay))
            return;

        var state = mobState.CurrentState;
        _overlay.SetLevels((ent.Owner, overlay),
            state,
            state == MobState.Alive && comp.Pain >= 5f ? MathF.Min(1f, comp.Pain / 100f) : 0f,
            state == MobState.Alive ? MathF.Min(1f, comp.Hypoxia / comp.CritHypoxia) : 0f,
            state == MobState.Critical ? MathF.Min(1f, comp.Hypoxia / comp.DeadHypoxia) : 0f);
    }

    private void ShowAlert(EntityUid uid, ProtoId<AlertPrototype> alert, float level)
    {
        if (!_alerts.TryGet(alert, out var proto) || !proto.SupportsSeverity)
        {
            _alerts.ShowAlert(uid, alert);
            return;
        }

        var min = _alerts.GetMinSeverity(alert);
        var max = _alerts.GetMaxSeverity(alert);
        _alerts.ShowAlert(uid, alert, (short) MathF.Round(MathHelper.Lerp(min, max, Math.Clamp(level, 0f, 1f))));
    }
}
