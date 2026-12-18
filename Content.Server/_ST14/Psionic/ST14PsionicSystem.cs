using System.Numerics;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.Psionic;
using Content.Shared.Actions;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Robust.Server.Audio;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Psionic;

/// <summary>
/// The psionic: calls up a phantom trooper that the bugs take for a real one, and feels a bug rush at it from where it
/// does not look
/// </summary>
public sealed partial class ST14PsionicSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MetaDataSystem _meta = default!;

    private static readonly TimeSpan SenseInterval = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan TurnInterval = TimeSpan.FromSeconds(0.5);
    private const float TurnRange = 12f;

    /// <summary>
    /// Slower than this a bug only creeps, and creeping is not felt
    /// </summary>
    private const float MinRushSpeed = 1.5f;

    /// <summary>
    /// How straight at the psionic a bug has to run, as the cosine of the angle off the line
    /// </summary>
    private const float MinRushAim = 0.7f;

    private TimeSpan _nextSense;
    private readonly List<Entity<ST14PsionicComponent, TransformComponent>> _psionics = new();
    private readonly HashSet<Entity<ST14HiveMemberComponent>> _bugsNear = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14PsionicComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ST14PsionicComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ST14PsionicComponent, ST14PsiPhantomActionEvent>(OnPhantomAction);
        SubscribeLocalEvent<ST14PsionicComponent, DamageChangedEvent>(OnPsionicDamaged);

        SubscribeLocalEvent<ST14PsiPhantomComponent, MapInitEvent>(OnPhantomMapInit);
        SubscribeLocalEvent<ST14PsiPhantomComponent, DamageChangedEvent>(OnPhantomDamaged);
    }

    private void OnMapInit(Entity<ST14PsionicComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.PhantomActionEntity, ent.Comp.PhantomAction);
        Dirty(ent);
    }

    private void OnShutdown(Entity<ST14PsionicComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.PhantomActionEntity);
        if (ent.Comp.CurrentPhantom is { } phantom && !TerminatingOrDeleted(phantom))
            QueueDel(phantom);
    }

    #region Phantom

    private void OnPhantomAction(Entity<ST14PsionicComponent> ent, ref ST14PsiPhantomActionEvent args)
    {
        if (args.Handled)
            return;

        var self = ent.Owner;
        var target = _transform.ToMapCoordinates(args.Target);
        var from = _transform.GetMapCoordinates(self);

        // the psionic sends the phantom only where it sees, and a phantom does not stand in a wall
        if (target.MapId != from.MapId ||
            !_interaction.InRangeUnobstructed(self, target, ent.Comp.PhantomRange, CollisionGroup.Impassable | CollisionGroup.Opaque))
        {
            _popup.PopupEntity(Loc.GetString("st14-psi-phantom-no-sight"), self, self, PopupType.SmallCaution);
            return;
        }

        args.Handled = true;
        Spend(ent, ent.Comp.PhantomCost);

        if (ent.Comp.CurrentPhantom is { } old && !TerminatingOrDeleted(old))
            Break(old);

        var phantom = Spawn(ent.Comp.Phantom, target);
        var away = target.Position - from.Position;
        if (away.LengthSquared() > 0.01f)
            _transform.SetWorldRotation(phantom, Angle.FromWorldVec(away));

        var comp = EnsureComp<ST14PsiPhantomComponent>(phantom);
        comp.Source = self;
        Dirty(phantom, comp);

        // a bug that looks closer reads the name of a trooper, not of a phantom
        _meta.SetEntityName(phantom, Name(self));
        _meta.SetEntityDescription(phantom, Description(self));

        ent.Comp.CurrentPhantom = phantom;
        _audio.PlayPvs(ent.Comp.PhantomSound, phantom);
    }

    private void OnPhantomMapInit(Entity<ST14PsiPhantomComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.End = _timing.CurTime + ent.Comp.Lifetime;
        ent.Comp.NextTurn = _timing.CurTime + TurnInterval;
        Dirty(ent);
    }

    private void OnPhantomDamaged(Entity<ST14PsiPhantomComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased)
            return;

        ent.Comp.Hits--;
        if (ent.Comp.Hits <= 0)
            Break(ent);
    }

    private void Break(EntityUid phantom)
    {
        if (TerminatingOrDeleted(phantom))
            return;

        if (TryComp<ST14PsiPhantomComponent>(phantom, out var comp))
        {
            var coords = Transform(phantom).Coordinates;
            if (comp.BreakEffect is { } effect)
                Spawn(effect, coords);

            _audio.PlayPvs(comp.BreakSound, coords);
        }

        QueueDel(phantom);
    }

    private void UpdatePhantoms(TimeSpan now)
    {
        var query = EntityQueryEnumerator<ST14PsiPhantomComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (now >= comp.End)
            {
                Break(uid);
                continue;
            }

            if (now < comp.NextTurn)
                continue;

            comp.NextTurn = now + TurnInterval;

            // a phantom keeps its eyes on the nearest bug, like a trooper would
            _bugsNear.Clear();
            _lookup.GetEntitiesInRange(xform.Coordinates, TurnRange, _bugsNear);
            var position = _transform.GetWorldPosition(xform);
            var best = float.MaxValue;
            Vector2? look = null;
            foreach (var bug in _bugsNear)
            {
                if (_mobState.IsDead(bug))
                    continue;

                var to = _transform.GetWorldPosition(bug) - position;
                if (to.LengthSquared() >= best)
                    continue;

                best = to.LengthSquared();
                look = to;
            }

            if (look is { } way && way.LengthSquared() > 0.01f)
                _transform.SetWorldRotation(uid, Angle.FromWorldVec(way));
        }
    }

    #endregion

    #region Premonition

    private void Sense(TimeSpan now)
    {
        _psionics.Clear();
        var psionics = EntityQueryEnumerator<ST14PsionicComponent, TransformComponent>();
        while (psionics.MoveNext(out var uid, out var comp, out var xform))
        {
            // a mind out cold feels nothing
            if (_mobState.IsIncapacitated(uid) || !TryComp<ActorComponent>(uid, out _))
                continue;

            _psionics.Add((uid, comp, xform));

            foreach (var (felt, until) in new Dictionary<EntityUid, TimeSpan>(comp.Felt))
            {
                if (now >= until)
                    comp.Felt.Remove(felt);
            }
        }

        if (_psionics.Count == 0)
            return;

        // bugs rushing at a psionic
        var bugs = EntityQueryEnumerator<ST14HiveMemberComponent, PhysicsComponent, TransformComponent>();
        while (bugs.MoveNext(out var bug, out _, out var body, out var bugXform))
        {
            if (body.LinearVelocity.LengthSquared() < MinRushSpeed * MinRushSpeed || _mobState.IsDead(bug))
                continue;

            foreach (var psionic in _psionics)
            {
                if (!CanAfford(psionic.Comp1, psionic.Comp1.PremonitionCost) ||
                    bugXform.MapID != psionic.Comp2.MapID || psionic.Comp1.Felt.ContainsKey(bug) ||
                    !WouldFeel(psionic, bug, out var way))
                    continue;

                Warn(psionic, bug, way, now);
            }
        }

    }

    /// <summary>
    /// Whether a bug would be felt    }

    /// <summary>
    /// Whether a bug would be felt: near, running at the psionic and not already in sight
    /// </summary>
    public bool WouldFeel(EntityUid psionic, EntityUid bug)
    {
        return TryComp<ST14PsionicComponent>(psionic, out var comp) &&
               WouldFeel((psionic, comp, Transform(psionic)), bug, out _);
    }

    private bool WouldFeel(Entity<ST14PsionicComponent, TransformComponent> psionic, EntityUid bug, out Vector2 way)
    {
        way = _transform.GetWorldPosition(bug) - _transform.GetWorldPosition(psionic.Comp2);
        if (Transform(bug).MapID != psionic.Comp2.MapID || way.LengthSquared() < 0.01f ||
            way.LengthSquared() > psionic.Comp1.PremonitionRange * psionic.Comp1.PremonitionRange)
            return false;

        // it has to run at the psionic, not past it
        if (!TryComp<PhysicsComponent>(bug, out var body) || body.LinearVelocity.LengthSquared() < MinRushSpeed * MinRushSpeed)
            return false;

        var toward = Vector2.Dot(Vector2.Normalize(body.LinearVelocity), -Vector2.Normalize(way));
        return toward >= MinRushAim && !Sees(psionic, bug, way);
    }

    /// <summary>
    /// Whether the psionic already sees this bug coming: it looks that way and nothing stands between
    /// </summary>
    private bool Sees(Entity<ST14PsionicComponent, TransformComponent> psionic, EntityUid bug, Vector2 way)
    {
        if (way.LengthSquared() < 0.01f)
            return true;

        var facing = _transform.GetWorldRotation(psionic.Comp2).ToWorldVec();
        var angle = MathF.Acos(Math.Clamp(Vector2.Dot(facing, Vector2.Normalize(way)), -1f, 1f)) * 180f / MathF.PI;
        if (angle > psionic.Comp1.PremonitionSeenAngle)
            return false;

        return _examine.InRangeUnOccluded(psionic.Owner, bug, psionic.Comp1.PremonitionRange + 1f);
    }

    private void Warn(Entity<ST14PsionicComponent, TransformComponent> psionic, EntityUid danger, Vector2 way, TimeSpan now)
    {
        psionic.Comp1.Felt[danger] = now + psionic.Comp1.PremonitionRepeat;
        Spend((psionic.Owner, psionic.Comp1), psionic.Comp1.PremonitionCost);
        if (!TryComp<ActorComponent>(psionic, out var actor))
            return;

        RaiseNetworkEvent(new ST14PremonitionEvent(way), actor.PlayerSession);
        _audio.PlayGlobal(psionic.Comp1.PremonitionSound, actor.PlayerSession);
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        UpdatePhantoms(now);
        UpdatePoints(now);
        UpdateShadows(now, frameTime);

        if (now < _nextSense)
            return;

        _nextSense = now + SenseInterval;
        Sense(now);
    }
}
