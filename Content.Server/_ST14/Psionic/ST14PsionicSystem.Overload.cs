using System.Numerics;
using Content.Shared._ST14.Psionic;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ST14.Psionic;

/// <summary>
/// Psi points and the overload. A power the points do not cover fills the overload: first the screen swims, whispers
/// come and the nose bleeds, then visions and false premonitions, then the shadow, a dark double of the psionic only it
/// sees, walks after it through the walls. While it walks the powers cost nothing; if it catches the psionic, the
/// psionic falls senseless and the overload is gone
/// </summary>
public sealed partial class ST14PsionicSystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private BloodstreamSystem _bloodstream = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    private static readonly ProtoId<DamageTypePrototype> ShadowDamage = "Cellular";
    private static readonly TimeSpan PointsInterval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan ShadowSyncInterval = TimeSpan.FromSeconds(0.1);

    private TimeSpan _nextPoints;

    private void OnPsionicDamaged(Entity<ST14PsionicComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased)
            ent.Comp.LastHurt = _timing.CurTime;
    }

    /// <summary>
    /// Whether a power that may not overload can be paid for now
    /// </summary>
    public bool CanAfford(ST14PsionicComponent comp, float cost)
    {
        return comp.ShadowActive || comp.Points >= cost;
    }

    /// <summary>
    /// Pays for a power: points first, what they do not cover goes into the overload. Nothing while the shadow walks
    /// </summary>
    public void Spend(Entity<ST14PsionicComponent> ent, float cost)
    {
        var comp = ent.Comp;
        if (comp.ShadowActive || cost <= 0f)
            return;

        var now = _timing.CurTime;
        var paid = MathF.Min(comp.Points, cost);
        comp.Points -= paid;
        var short_ = cost - paid;
        if (short_ > 0f)
        {
            comp.Overload = MathF.Min(3f, comp.Overload + short_ / comp.SegmentPoints);
            comp.LastOverload = now;
        }

        Dirty(ent);
        CheckStage(ent, now);
    }

    private void UpdatePoints(TimeSpan now)
    {
        if (now < _nextPoints)
            return;

        var step = (float) PointsInterval.TotalSeconds;
        _nextPoints = now + PointsInterval;

        var query = EntityQueryEnumerator<ST14PsionicComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            var ent = new Entity<ST14PsionicComponent>(uid, comp);
            if (_mobState.IsDead(uid))
                continue;

            var changed = false;

            // the overload goes down only while the shadow does not walk and no power was forced for a while
            if (!comp.ShadowActive && comp.Overload > 0f && now - comp.LastOverload >= comp.DecayDelay)
            {
                comp.Overload = MathF.Max(0f, comp.Overload - comp.OverloadDecay * step);
                changed = true;
            }

            if (comp.Points < comp.MaxPoints)
            {
                var regen = comp.Regen;
                if (TryComp<PhysicsComponent>(uid, out var body) && body.LinearVelocity.LengthSquared() > comp.RunSpeed * comp.RunSpeed)
                    regen *= comp.RegenSlowdown;
                if (now - comp.LastHurt < comp.HurtWindow)
                    regen *= comp.RegenSlowdown;
                if (comp.Overload >= 1f)
                    regen *= comp.RegenSlowdown;

                comp.Points = MathF.Min(comp.MaxPoints, comp.Points + regen * step);
                changed = true;
            }

            if (changed)
                Dirty(ent);

            CheckStage(ent, now);
            StageEffects(ent, xform, now, step);
        }
    }

    /// <summary>
    /// Tells the psionic when the overload goes up or down a stage, and lets the shadow out on the third
    /// </summary>
    private void CheckStage(Entity<ST14PsionicComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        var stage = Math.Clamp((int) MathF.Floor(comp.Overload + 0.0001f), 0, 3);
        if (stage == comp.Stage)
            return;

        var up = stage > comp.Stage;
        comp.Stage = stage;

        if (up)
        {
            _popup.PopupEntity(Loc.GetString($"st14-psi-overload-stage-{stage}"), ent, ent, PopupType.LargeCaution);
            comp.NextWhisper = now;
            comp.NextFalseWarning = now + comp.FalseWarningInterval;
        }
        else if (stage == 0)
        {
            _popup.PopupEntity(Loc.GetString("st14-psi-overload-gone"), ent, ent, PopupType.Medium);
        }

        if (stage == 3 && !comp.ShadowActive)
            StartShadow(ent, now);
    }

    private void StageEffects(Entity<ST14PsionicComponent> ent, TransformComponent xform, TimeSpan now, float step)
    {
        var comp = ent.Comp;
        if (comp.Stage < 1 || !TryComp<ActorComponent>(ent, out var actor))
            return;

        // stage 1 on: whispers and a bleeding nose
        if (now >= comp.NextWhisper)
        {
            comp.NextWhisper = now + comp.WhisperInterval * _random.NextFloat(0.7f, 1.3f);
            _audio.PlayGlobal(comp.WhisperSound, actor.PlayerSession);
        }

        if (comp.NoseBleed > 0f && TryComp<BloodstreamComponent>(ent, out var blood))
            _bloodstream.TryBleedOut((ent.Owner, blood), FixedPoint2.New(comp.NoseBleed * step));

        // stage 2 on: the premonition lies now and then
        if (comp.Stage >= 2 && !comp.ShadowActive && now >= comp.NextFalseWarning)
        {
            comp.NextFalseWarning = now + comp.FalseWarningInterval * _random.NextFloat(1f, 2f);
            var way = _random.NextAngle().ToVec() * _random.NextFloat(4f, 10f);
            RaiseNetworkEvent(new ST14PremonitionEvent(way), actor.PlayerSession);
            _audio.PlayGlobal(comp.PremonitionSound, actor.PlayerSession);
        }
    }

    #region Shadow

    private void StartShadow(Entity<ST14PsionicComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        var here = _transform.GetWorldPosition(ent);
        comp.ShadowActive = true;
        comp.ShadowPosition = here + _random.NextAngle().ToVec() * comp.ShadowStartDistance;
        comp.ShadowEnd = now + comp.ShadowDuration;
        comp.NextShadowSync = now;
        comp.NextShadowSound = now;
        Dirty(ent);
    }

    private void StopShadow(Entity<ST14PsionicComponent> ent)
    {
        ent.Comp.ShadowActive = false;
        Dirty(ent);
    }

    private void UpdateShadows(TimeSpan now, float frameTime)
    {
        var query = EntityQueryEnumerator<ST14PsionicComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (!comp.ShadowActive)
                continue;

            var ent = new Entity<ST14PsionicComponent>(uid, comp);
            if (_mobState.IsDead(uid))
            {
                StopShadow(ent);
                continue;
            }

            // outlived: it lets go, the overload falls back into the visions
            if (now >= comp.ShadowEnd)
            {
                StopShadow(ent);
                comp.Overload = 2.5f;
                comp.LastOverload = now;
                Dirty(ent);
                CheckStage(ent, now);
                _popup.PopupEntity(Loc.GetString("st14-psi-shadow-gone"), ent, ent, PopupType.Medium);
                continue;
            }

            // it walks straight at the psionic, walls do not stop it; a psionic out cold is caught where it lies
            var here = _transform.GetWorldPosition(xform);
            var way = here - comp.ShadowPosition;
            var distance = way.Length();
            if (distance <= comp.ShadowCatchRange)
            {
                Catch(ent, now);
                continue;
            }

            comp.ShadowPosition += way / distance * MathF.Min(distance, comp.ShadowSpeed * frameTime);

            if (now >= comp.NextShadowSync)
            {
                comp.NextShadowSync = now + ShadowSyncInterval;
                Dirty(ent);
            }

            // the closer it is, the louder the heart
            if (now >= comp.NextShadowSound && distance < 9f && TryComp<ActorComponent>(uid, out var actor))
            {
                comp.NextShadowSound = now + TimeSpan.FromSeconds(0.6f + distance * 0.15f);
                _audio.PlayGlobal(comp.ShadowNearSound, actor.PlayerSession,
                    comp.ShadowNearSound?.Params.WithVolume((comp.ShadowNearSound?.Params.Volume ?? 0f) - distance * 0.8f));
            }
        }
    }

    private void Catch(Entity<ST14PsionicComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        StopShadow(ent);
        comp.Overload = 0f;
        comp.Points = 0f;
        comp.LastOverload = now;
        Dirty(ent);
        CheckStage(ent, now);

        _stun.TryUpdateParalyzeDuration(ent, comp.KnockoutTime);
        if (comp.KnockoutDamage > 0f)
            _damage.TryChangeDamage(ent.Owner, new DamageSpecifier(_proto.Index(ShadowDamage), FixedPoint2.New(comp.KnockoutDamage)), ignoreResistances: true);

        _popup.PopupEntity(Loc.GetString("st14-psi-shadow-caught"), ent, ent, PopupType.LargeCaution);
        if (TryComp<ActorComponent>(ent, out var actor))
            _audio.PlayGlobal(comp.ShadowCatchSound, actor.PlayerSession);
    }

    #endregion
}
