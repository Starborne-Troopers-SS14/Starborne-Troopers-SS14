using System.Linq;
using System.Numerics;
using Content.Server.NPC.HTN;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ST14Resources.Components;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.CombatMode;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The single bug. A few times a second it looks at its own situation, the HTN domain answers with a behaviour, and the
/// behaviour is carried out here; the walking itself goes on every tick. The bugs think in turns, not all at once
/// </summary>
public sealed partial class ST14HiveMindSystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private RotateToFaceSystem _face = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private ST14BugLarvaSystem _larvae = default!;

    /// <summary>
    /// How long a bug goes after a target it cannot get at
    /// </summary>
    private static readonly TimeSpan GiveUpTime = TimeSpan.FromSeconds(10);

    private readonly HashSet<EntityUid> _obstacles = new();
    private readonly List<(EntityUid Uid, float Score, Vector2 Position)> _choices = new();

    private void UpdateMicro(TimeSpan now)
    {
        foreach (var contact in Blackboard.Contacts.Values)
        {
            contact.Hunters = 0;
        }

        foreach (var structure in Blackboard.Structures.Values)
        {
            structure.Hunters = 0;
        }

        foreach (var area in _areas.Values)
        {
            foreach (var (_, bug) in area.Bugs)
            {
                if (bug.Target is not { } target)
                    continue;

                if (Blackboard.Contacts.TryGetValue(target, out var contact))
                    contact.Hunters++;
                else if (Blackboard.Structures.TryGetValue(target, out var structure))
                    structure.Hunters++;
            }
        }

        foreach (var area in _areas.Values)
        {
            foreach (var bug in area.Bugs)
            {
                if (!bug.Comp.Led || now < bug.Comp.NextThink || TerminatingOrDeleted(bug))
                    continue;

                bug.Comp.NextThink = now + Mind.MicroInterval * _random.NextFloat(0.85f, 1.15f);
                Think(bug, now);
            }
        }
    }

    private void Think(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        UpdatePush(bug);

        var facts = Situation(bug, now);
        if (facts != comp.Facts)
        {
            comp.Facts = facts;

            // the plan of a moment ago may not fit any more
            if (TryComp<HTNComponent>(bug, out var htn))
                _htn.Replan(htn);
        }

        comp.MoveTo = null;
        comp.Pace = 1f;

        // in the air, in a wall of bodies, on the ground: nothing to decide
        if (HasComp<ThrownItemComponent>(bug) || HasComp<StunnedComponent>(bug) || HasComp<KnockedDownComponent>(bug))
            return;

        switch (comp.Behaviour)
        {
            case ST14HiveBugBehaviour.Deliver when (facts & ST14HiveBugFacts.Victim) != 0:
                Deliver(bug, now);
                break;
            case ST14HiveBugBehaviour.Retreat when (facts & ST14HiveBugFacts.Hurt) != 0:
                Retreat(bug, now);
                break;
            case ST14HiveBugBehaviour.Fight when (facts & ST14HiveBugFacts.Target) != 0:
                Fight(bug, now);
                break;
            case ST14HiveBugBehaviour.Work when (facts & ST14HiveBugFacts.Work) != 0:
                Work(bug, now);
                break;
            case ST14HiveBugBehaviour.March when (facts & ST14HiveBugFacts.Orders) != 0:
                March(bug, now);
                break;
            default:
                Guard(bug, now);
                break;
        }

        if (HasComp<ST14InBarricadeComponent>(bug))
            comp.MoveTo = null;

        if (comp.MoveTo != null)
            Chew(bug, now);

        ClimbOut(bug, now);
    }

    #region Situation

    private ST14HiveBugFacts Situation(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        var facts = ST14HiveBugFacts.None;
        if (TryComp<ST14HiveGrabComponent>(bug, out var grab) && grab.Victim != null)
            facts |= ST14HiveBugFacts.Victim;

        // only the elite is worth saving, the swarm fights until it drops
        if (comp.Caste is { RetreatBelow: > 0f } caste)
        {
            if (!comp.Recovering && HealthLeft(bug) < caste.RetreatBelow && _areas.Values.Any(a => a.Queens.Count > 0 && Hops(comp.Area!, a) >= 0))
            {
                comp.Recovering = true;
                LeavePack(bug);
                ReleaseWork(bug);
            }
            else if (comp.Recovering && _areas.Values.All(a => a.Queens.Count == 0))
            {
                comp.Recovering = false;
            }

            if (comp.Recovering && !NearQueen(comp.Area, comp.Position, Mind.Economy.FeedRange * 0.7f))
                facts |= ST14HiveBugFacts.Hurt;
        }

        comp.Target = PickTarget(bug, now);
        if (comp.Target != null)
            facts |= ST14HiveBugFacts.Target;

        if (comp.Work is { } work)
        {
            if (TerminatingOrDeleted(work))
                ReleaseWork(bug);
            else
                facts |= ST14HiveBugFacts.Work;
        }

        if (comp.Pack != null)
            facts |= ST14HiveBugFacts.Orders;

        return facts;
    }

    private void ReleaseWork(Entity<ST14HiveBugMindComponent> bug)
    {
        if (bug.Comp.Work == null)
            return;

        foreach (var point in Blackboard.Points)
        {
            if (point.Planter == bug.Owner)
                point.Planter = null;
        }

        bug.Comp.Work = null;
    }

    /// <summary>
    /// The target with the most points out of those near: closer, alone, medics, whoever hurt the bug, the wounded; a
    /// target with a crowd on it already is left to the crowd
    /// </summary>
    public EntityUid? PickTarget(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        var micro = Mind.Micro;
        if (comp.Area is not { } area || comp.Caste is not { Role: not ST14HiveRole.Larva } caste)
            return null;

        // a bug that has to live keeps to itself unless it is cornered
        var range = comp.Recovering ? 3f : caste.Role == ST14HiveRole.Brain ? 10f : micro.AggroRange;

        // an ambush is no ambush when it runs at the first trooper
        if (comp.Pack?.State == ST14HivePackState.Waiting)
            range = 5f;

        _choices.Clear();
        foreach (var contact in Blackboard.Contacts.Values)
        {
            if (contact.Area != area || now - contact.LastSeen > TimeSpan.FromSeconds(3) || comp.Ignored == contact.Uid && now < comp.IgnoredUntil)
                continue;

            var distance = (contact.Position - comp.Position).Length();
            if (distance > range || HasComp<ST14HiveGrabbedComponent>(contact.Uid))
                continue;

            var own = comp.Target == contact.Uid;
            var crowd = contact.Hunters - (own ? 1 : 0) - micro.CrowdSize + 1;
            var score = -distance * micro.DistanceWeight
                        + (contact.Lone ? micro.LoneWeight : 0f)
                        + (contact.Medic ? micro.MedicWeight : 0f)
                        + (contact.Armed ? micro.ArmedWeight : 0f)
                        + (comp.Attacker == contact.Uid ? micro.AttackerWeight : 0f)
                        + (1f - contact.Health) * micro.WoundedWeight
                        + (contact.Down ? micro.DownedWeight : 0f)
                        + (own ? micro.StickyWeight : 0f)
                        + (crowd > 0 ? crowd * micro.CrowdWeight : 0f);

            _choices.Add((contact.Uid, score, contact.Position));
        }

        if (caste.Role != ST14HiveRole.Brain && !comp.Recovering && comp.Pack?.State != ST14HivePackState.Waiting)
        {
            var worth = micro.StructureWeight.GetValueOrDefault(caste.Role, -4f);
            foreach (var structure in Blackboard.Structures.Values)
            {
                if (structure.Area != area || !structure.Data.Target || comp.Ignored == structure.Uid && now < comp.IgnoredUntil)
                    continue;

                var distance = (structure.Position - comp.Position).Length();
                if (distance > range)
                    continue;

                var own = comp.Target == structure.Uid;
                var crowd = structure.Hunters - (own ? 1 : 0) - micro.CrowdSize + 1;
                _choices.Add((structure.Uid, -distance * micro.DistanceWeight + worth + (own ? micro.StickyWeight : 0f) +
                                             (crowd > 0 ? crowd * micro.CrowdWeight : 0f), structure.Position));
            }
        }

        _choices.Sort((a, b) => b.Score.CompareTo(a.Score));
        EntityUid? best = null;
        for (var i = 0; i < Math.Min(3, _choices.Count); i++)
        {
            if (!CanReach(comp, _choices[i].Position, caste.StandOff, now))
                continue;

            best = _choices[i].Uid;
            break;
        }

        if (best != comp.Target)
        {
            comp.TargetSince = now;
            comp.LastStrike = now;
        }

        return best;
    }

    /// <summary>
    /// Whether the bug gets at a place without a long way round
    /// </summary>
    private bool CanReach(ST14HiveBugMindComponent bug, Vector2 position, float standOff, TimeSpan now)
    {
        if (_nav.GetNav(bug.Area!.Grid) is not { } nav || nav.LineClear(bug.Position, position))
            return true;

        if (standOff > 0f && nav.Sees(bug.Position, position))
            return true;

        // no field yet: it is built in a moment, going for what it sees is right until then
        if (ChaseField(bug, position, now) is not { } field)
            return nav.Sees(bug.Position, position);

        return field.DistanceFrom(bug.Position) < Mind.Micro.AggroRange * 5f;
    }

    #endregion

    #region Behaviours

    /// <summary>
    /// Carries the trooper in its claws to the brain bug, which starts by itself once the victim is next to it
    /// </summary>
    private void Deliver(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        if (NearestBrain(bug.Comp) is { } brain)
        {
            if ((brain - bug.Comp.Position).Length() > 1.8f)
                WalkTo(bug.Comp, bug.Comp.Area!, brain, 0.3f, now);

            return;
        }

        // nobody to carry it to any more: open the claws, the next blow is the trooper's last
        if (TryComp<ST14HiveGrabComponent>(bug, out var grab) && _actions.GetAction(grab.ActionEntity) is { } action)
            _actions.PerformAction(bug.Owner, action, predicted: false);
    }

    private Vector2? NearestBrain(ST14HiveBugMindComponent bug)
    {
        Vector2? best = null;
        var nearest = float.MaxValue;
        foreach (var (uid, other) in bug.Area!.Bugs)
        {
            if (other.Caste?.Role != ST14HiveRole.Brain || _mobState.IsDead(uid))
                continue;

            var distance = (other.Position - bug.Position).LengthSquared();
            if (distance >= nearest)
                continue;

            nearest = distance;
            best = other.Position;
        }

        return best;
    }

    private void Retreat(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        var refuge = comp.Area!.Queens.Count > 0
            ? (Area: comp.Area, Position: comp.Area.Queens.MinBy(q => (q.Position - comp.Position).LengthSquared()).Position)
            : Home();

        if (refuge is { } place)
            WalkTo(comp, place.Area, place.Position, 1f, now);

        // whoever stands in the way still gets hurt
        if (comp.Target is { } target && TryLocate(target, out var on, out var position) && on == comp.Area && InReach(bug, position))
            Strike(bug, target, now);
    }

    private void Work(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        if (comp.Work is not { } work || !TryLocate(work, out var area, out var position) || area != comp.Area)
        {
            ReleaseWork(bug);
            return;
        }

        if ((position - comp.Position).Length() > 1.2f)
        {
            // a larva squeezes through where the others do not fit
            if (_nav.GetNav(area.Grid) is { } nav && nav.LineClear(comp.Position, position, comp.Caste?.Role == ST14HiveRole.Larva ? 0.3f : ST14HiveNavGrid.HalfBody))
                comp.MoveTo = position;
            else
                WalkTo(comp, area, position, 1f, now);

            return;
        }

        if (TryComp<DoAfterComponent>(bug, out var doAfter) && doAfter.DoAfters.Values.Any(d => !d.Completed && !d.Cancelled))
        {
            comp.Push = Vector2.Zero;
            return;
        }

        comp.Push = Vector2.Zero;
        if (TryComp<ST14BiomassEaterComponent>(bug, out var eater))
        {
            _larvae.TryEat((bug, eater), work);
            return;
        }

        if (HasComp<ST14ResourceFieldComponent>(work) && TryComp<ST14NestPlanterComponent>(bug, out var planter) &&
            _actions.GetAction(planter.ActionEntity) is { } action && _actions.ValidAction(action))
        {
            _actions.PerformAction(bug.Owner, action, predicted: false);
        }
    }

    /// <summary>
    /// Goes where the pack goes
    /// </summary>
    private void March(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        var pack = comp.Pack!;

        // a tunnel takes whoever stands at its mouth, the late ones too while it is open
        if (pack.Operation.Tunnel is { } tunnel && !TerminatingOrDeleted(tunnel))
        {
            if (comp.Tunnelled != tunnel)
            {
                if ((comp.Position - pack.Rally).Length() > 1f)
                    WalkTo(comp, pack.RallyArea, pack.Rally, 0.3f, now);

                return;
            }

            // out already and waiting for the others
            if (pack.State == ST14HivePackState.Gathering)
                return;
        }

        switch (pack.State)
        {
            case ST14HivePackState.Gathering:
                var close = Mind.Tactics.GatherRange * 0.5f;
                if (comp.Area != pack.RallyArea || (comp.Position - pack.Rally).Length() > close)
                    WalkTo(comp, pack.RallyArea, pack.Rally, 0.3f, now);

                return;

            case ST14HivePackState.Waiting:
                if (comp.Area != pack.GoalArea || (comp.Position - pack.Goal).Length() > 4f)
                    WalkTo(comp, pack.GoalArea, pack.Goal, pack.Data.Caution, now);

                return;

            case ST14HivePackState.Scatter:
                return;
        }

        if (comp.Area == pack.GoalArea)
        {
            // a crowd does not fit on one spot
            if ((comp.Position - pack.Goal).Length() < 1.5f + MathF.Sqrt(pack.Members.Count) * 0.6f)
                return;

            if (pack.State == ST14HivePackState.Advancing && FieldTo(comp, pack.Goal, pack.Data.Caution, now) is { } field)
                comp.Pace = PaceOf(pack, field.DistanceFrom(comp.Position));
        }

        if (comp.Pace > 0f)
            WalkTo(comp, pack.GoalArea, pack.Goal, pack.State == ST14HivePackState.Assault ? 0f : pack.Data.Caution, now);
    }

    /// <summary>
    /// The fast ones wait for the pack, the support keeps behind the vanguard
    /// </summary>
    private float PaceOf(ST14HivePack pack, float distance)
    {
        if (float.IsPositiveInfinity(distance) || float.IsPositiveInfinity(pack.Distance))
            return 1f;

        if (pack.Data.Stance == ST14HiveStance.Support &&
            pack.Operation.Packs.Find(p => p.Data.Stance == ST14HiveStance.Vanguard && p.Members.Count > 0) is { } vanguard &&
            !float.IsPositiveInfinity(vanguard.Distance) && distance < vanguard.Distance + Mind.Tactics.SupportDistance)
            return 0f;

        var ahead = pack.Distance - distance;
        return ahead > 10f ? 0f : ahead > 5f ? 0.5f : 1f;
    }

    /// <summary>
    /// A free bug keeps watch round the queens, or by the nest of a sector without one
    /// </summary>
    private void Guard(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        var area = comp.Area!;
        var post = comp.Position;
        if (area.Queens.Count > 0)
        {
            post = area.Queens[Math.Abs(bug.Owner.Id) % area.Queens.Count].Position;
        }
        else
        {
            var nest = Blackboard.Points.Where(p => p.Area == area && p.Holder == ST14GalaxyFaction.Arachnid).MinBy(p => (p.Position - comp.Position).LengthSquared());
            if (nest != null)
            {
                post = nest.Position;
            }
            else if (Home() is { } home && home.Area != area && Hops(area, home.Area) >= 0)
            {
                WalkTo(comp, home.Area, home.Position, 0.5f, now);
                return;
            }
            else
            {
                return;
            }
        }

        // everyone has a post of their own on a ring; the golden angle spreads them evenly
        var ring = comp.Caste?.Role == ST14HiveRole.Brain ? 4f : comp.Caste?.Role == ST14HiveRole.Larva ? 5f : 6f + bug.Owner.Id % 7;
        post += new Angle(bug.Owner.Id * 2.39996).ToVec() * ring;
        if ((post - comp.Position).Length() > 3.5f)
            WalkTo(comp, area, post, 0.5f, now);
    }

    private void WalkTo(ST14HiveBugMindComponent bug, ST14HiveArea area, Vector2 goal, float caution, TimeSpan now)
    {
        if (TryRoute(bug, area, goal, caution, now, out var next))
            bug.MoveTo = next;
    }

    #endregion

    #region Fighting

    private void Fight(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        if (comp.Target is not { } target || TerminatingOrDeleted(target) || !TryLocate(target, out var area, out var position) || area != comp.Area)
            return;

        // rock, a trench or a crowd keeps it off this one
        if (now - comp.LastStrike > GiveUpTime && now - comp.TargetSince > GiveUpTime)
        {
            comp.Ignored = target;
            comp.IgnoredUntil = now + GiveUpTime;
            comp.Target = null;
            return;
        }

        if (now >= comp.NextAbility && UseAbility(bug, target, position, now))
            return;

        var distance = (position - comp.Position).Length();
        if (InReach(bug, position))
            Strike(bug, target, now);

        var nav = _nav.GetNav(area.Grid);
        if (comp.Caste?.Role == ST14HiveRole.Brain)
        {
            // it has others to fight for it
            Guard(bug, now);
            return;
        }

        if (comp.Caste is { StandOff: > 0f } shooter)
        {
            if (distance > shooter.StandOff || nav != null && !nav.LineClear(comp.Position, position, 0.2f))
                Approach(comp, position, nav, now);
            else if (distance < shooter.StandOff * 0.6f)
                comp.MoveTo = comp.Position + (comp.Position - position);

            return;
        }

        if (distance > 0.9f)
            Approach(comp, position, nav, now);
    }

    /// <summary>
    /// Straight at the target when nothing is in between, by the field round it otherwise. With other bugs ahead it goes
    /// round them, so a pack closes in from all sides
    /// </summary>
    private void Approach(ST14HiveBugMindComponent bug, Vector2 target, ST14HiveNavGrid? nav, TimeSpan now)
    {
        if (nav != null && !nav.LineClear(bug.Position, target) && ChaseField(bug, target, now) is { } field && field.TryNext(bug.Position, out var next))
        {
            bug.LastField = field;
            bug.MoveTo = next;
            return;
        }

        bug.MoveTo = target;
        var way = target - bug.Position;
        var length = way.Length();
        if (length < 1.4f || length > 6f)
            return;

        var forward = way / length;
        var side = new Vector2(-forward.Y, forward.X);
        var lean = 0f;
        foreach (var (_, other) in bug.Area!.Bugs)
        {
            if (other == bug)
                continue;

            var offset = other.Position - bug.Position;
            var ahead = Vector2.Dot(offset, forward);
            var across = Vector2.Dot(offset, side);
            if (ahead is > 0.2f and < 2.2f && MathF.Abs(across) < 1.1f)
                lean += across > 0f ? -1f : 1f;
        }

        if (lean == 0f)
            return;

        var around = bug.Position + forward * 1.2f + side * Math.Clamp(lean, -1f, 1f) * 1.8f;
        if (nav == null || nav.LineClear(bug.Position, around))
            bug.MoveTo = around;
    }

    private bool InReach(Entity<ST14HiveBugMindComponent> bug, Vector2 position)
    {
        return _melee.TryGetWeapon(bug, out _, out var weapon) && (position - bug.Comp.Position).Length() <= weapon.Range + 0.5f;
    }

    private void Strike(Entity<ST14HiveBugMindComponent> bug, EntityUid target, TimeSpan now)
    {
        if (!_melee.TryGetWeapon(bug, out var weaponUid, out var weapon) || weapon.NextAttack > now)
            return;

        _face.TryFaceCoordinates(bug, _transform.GetWorldPosition(target));
        if (!_combat.IsInCombatMode(bug))
            _combat.SetInCombatMode(bug, true);

        if (_melee.AttemptLightAttack(bug, weaponUid, weapon, target))
            bug.Comp.LastStrike = now;
    }

    /// <summary>
    /// Tears at whatever the way leads through: the fields go through walls when the way round is longer than the wall
    /// is strong
    /// </summary>
    private void Chew(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        if (comp.Area is not { } area || comp.MoveTo is not { } next || comp.Caste?.Role == ST14HiveRole.Larva || _nav.GetNav(area.Grid) is not { } nav)
            return;

        var way = next - comp.Position;
        if (way.LengthSquared() < 0.01f)
            return;

        var ahead = comp.Position + Vector2.Normalize(way) * MathF.Min(way.Length(), 0.9f);
        if (nav.LineClear(comp.Position, ahead, 0.6f) || !nav.LineClear(comp.Position, ahead, 0.6f, true))
            return;

        _obstacles.Clear();
        _lookup.GetLocalEntitiesIntersecting(area.Grid, new Box2(ahead - new Vector2(0.65f), ahead + new Vector2(0.65f)), _obstacles);
        EntityUid? best = null;
        var nearest = float.MaxValue;
        foreach (var uid in _obstacles)
        {
            if (IsOwn(uid) || !TryComp<PhysicsComponent>(uid, out var body) || body.BodyType != BodyType.Static || !body.CanCollide || !body.Hard ||
                !_nav.IsBreakable(uid))
                continue;

            var distance = (Transform(uid).LocalPosition - comp.Position).LengthSquared();
            if (distance >= nearest)
                continue;

            nearest = distance;
            best = uid;
        }

        if (best is { } wall)
            Strike(bug, wall, now);
    }

    #endregion

    #region Abilities

    /// <summary>
    /// Presses the first of its actions that fits the moment
    /// </summary>
    private bool UseAbility(Entity<ST14HiveBugMindComponent> bug, EntityUid target, Vector2 position, TimeSpan now)
    {
        foreach (var ability in Mind.Micro.Abilities)
        {
            if (ActionOf(bug, ability.Action) is not { } action || !_actions.ValidAction(action) || !Fits(bug, ability, target, position, now))
                continue;

            if (!HasComp<InstantActionComponent>(action))
                _actions.SetEventTarget(action, target);

            _face.TryFaceCoordinates(bug, _transform.GetWorldPosition(target));
            _actions.PerformAction(bug.Owner, action, predicted: false);
            bug.Comp.NextAbility = now + ability.Pause;
            bug.Comp.LastStrike = now;
            bug.Comp.MoveTo = null;
            return true;
        }

        return false;
    }

    private Entity<ActionComponent>? ActionOf(Entity<ST14HiveBugMindComponent> bug, EntProtoId id)
    {
        if (bug.Comp.Actions == null)
        {
            bug.Comp.Actions = new Dictionary<EntProtoId, EntityUid>();
            foreach (var action in _actions.GetActions(bug))
            {
                if (Prototype(action)?.ID is { } proto)
                    bug.Comp.Actions[proto] = action;
            }
        }

        return bug.Comp.Actions.TryGetValue(id, out var uid) ? _actions.GetAction(uid, false) : null;
    }

    private bool Fits(Entity<ST14HiveBugMindComponent> bug, ST14HiveAbilityData ability, EntityUid target, Vector2 position, TimeSpan now)
    {
        // abilities are for the living, a wall is torn down by claws
        if (!Blackboard.Contacts.TryGetValue(target, out var contact))
            return false;

        var comp = bug.Comp;
        var distance = (position - comp.Position).Length();
        if (distance < ability.MinRange || distance > ability.MaxRange)
            return false;

        // a leap goes over the ground of one level
        if (!HasComp<InstantActionComponent>(ActionOf(bug, ability.Action)!.Value) && Transform(bug).MapID != Transform(target).MapID)
            return false;

        if (ability.UnderFire && now - comp.LastHurt > TimeSpan.FromSeconds(2))
            return false;

        if (ability.SelfHealthBelow <= 1f && HealthLeft(bug) >= ability.SelfHealthBelow)
            return false;

        if (ability.TargetHealthBelow <= 1f && !contact.Down && HealthLeft(target) >= ability.TargetHealthBelow)
            return false;

        if (ability.MinAllies > 0 &&
            comp.Area!.Bugs.Count(b => b.Owner != bug.Owner && (b.Comp.Position - comp.Position).LengthSquared() < 16f) < ability.MinAllies)
            return false;

        if (ability.MinCluster > 1)
        {
            var center = ability.ClusterAroundSelf ? comp.Position : position;
            var cluster = Blackboard.Contacts.Values.Count(c => c.Area == comp.Area && c.Visible && !c.Down &&
                                                                (c.Position - center).LengthSquared() <= ability.ClusterRange * ability.ClusterRange);
            if (cluster < ability.MinCluster)
                return false;
        }

        if (ability.NeedsBrain)
        {
            if (NearestBrain(comp) == null || comp.Area!.Bugs.Count(b => TryComp<ST14HiveGrabComponent>(b, out var grab) && grab.Victim != null) >= Mind.Micro.MaxCarriers)
                return false;
        }

        // rock lets an aimed shot through but not a body, and nobody leaps into a wall
        return !ability.ClearLine || _nav.GetNav(comp.Area!.Grid) is not { } nav || nav.LineClear(comp.Position, position, 0.55f);
    }

    #endregion

    #region Walking

    /// <summary>
    /// The push of the neighbours, so the swarm does not run in one heap, and of the walls, so it does not scrape along
    /// </summary>
    private void UpdatePush(Entity<ST14HiveBugMindComponent> bug)
    {
        var comp = bug.Comp;
        var micro = Mind.Micro;
        var push = Vector2.Zero;
        foreach (var (uid, other) in comp.Area!.Bugs)
        {
            if (uid == bug.Owner)
                continue;

            var offset = comp.Position - other.Position;
            var distance = offset.Length();
            if (distance >= micro.SeparationRange)
                continue;

            // two on one spot part to different sides
            var away = distance < 0.05f ? new Angle(bug.Owner.Id * 2.39996).ToVec() : offset / distance;
            push += away * (1f - distance / micro.SeparationRange) * micro.SeparationWeight;
        }

        if (_nav.GetNav(comp.Area.Grid) is { } nav)
        {
            // the brink of a pit is as good as a wall
            const ST14HiveNavTile solid = ST14HiveNavTile.Blocked | ST14HiveNavTile.Breakable | ST14HiveNavTile.Empty;
            for (var i = 0; i < 8; i++)
            {
                var direction = new Angle(MathF.PI / 4f * i).ToVec();
                if ((nav.TileAt(ST14HiveNavGrid.TileOf(comp.Position + direction * micro.WallRange)) & solid) != 0)
                    push -= direction * micro.WallWeight * 0.5f;
            }
        }

        comp.Push = push.Length() > 1f ? Vector2.Normalize(push) : push;
    }

    private void Move(TimeSpan now)
    {
        foreach (var area in _areas.Values)
        {
            foreach (var bug in area.Bugs)
            {
                if (TryComp<InputMoverComponent>(bug, out var mover))
                    MoveBug(bug, mover, area, now);
            }
        }
    }

    private void MoveBug(Entity<ST14HiveBugMindComponent> bug, InputMoverComponent mover, ST14HiveArea area, TimeSpan now)
    {
        var comp = bug.Comp;
        if (!comp.Led)
        {
            // an admin or an editor has it: whatever was pressed before is let go once
            if (comp.Moving)
                SetInput(bug, mover, Vector2.Zero);

            return;
        }

        var direction = Vector2.Zero;
        if (comp.MoveTo is { } next)
        {
            var way = next - comp.Position;
            if (way.LengthSquared() > 0.02f)
            {
                direction = now < comp.SidestepUntil ? comp.Sidestep : Vector2.Normalize(way) + comp.Push * 0.6f;
                CheckStuck(bug, way, now);
            }
        }
        else if (comp.Push.LengthSquared() > 0.16f && !HasComp<ST14InBarricadeComponent>(bug))
        {
            // a crowd does not shove its own over the brink
            if (_nav.GetNav(area.Grid) is not { } nav || nav.LineClear(comp.Position, comp.Position + comp.Push * 0.7f, 0.45f))
                direction = comp.Push * 0.7f;

            comp.StuckSince = now;
        }
        else
        {
            comp.StuckSince = now;
            comp.StuckTimes = 0;
        }

        if (direction.LengthSquared() > 1f)
            direction = Vector2.Normalize(direction);

        direction *= comp.Pace;
        if (direction == Vector2.Zero && !comp.Moving)
            return;

        var world = area.Rotation.RotateVec(direction);
        SetInput(bug, mover, (-_mover.GetParentGridAngle(mover)).RotateVec(world));
    }

    private void SetInput(Entity<ST14HiveBugMindComponent> bug, InputMoverComponent mover, Vector2 input)
    {
        mover.CurTickSprintMovement = input;
        mover.LastInputTick = _timing.CurTick;
        mover.LastInputSubTick = ushort.MaxValue;

        var moving = input != Vector2.Zero;
        if (moving == bug.Comp.Moving)
            return;

        bug.Comp.Moving = moving;
        var ev = new SpriteMoveEvent(moving);
        RaiseLocalEvent(bug, ref ev);
    }

    private void CheckStuck(Entity<ST14HiveBugMindComponent> bug, Vector2 way, TimeSpan now)
    {
        var comp = bug.Comp;
        if ((comp.Position - comp.StuckAt).Length() > Mind.Micro.StuckDistance)
        {
            comp.StuckAt = comp.Position;
            comp.StuckSince = now;
            comp.StuckTimes = 0;
            return;
        }

        // fighting on one spot is not being stuck
        if (now - comp.StuckSince < Mind.Micro.StuckTime || now - comp.LastStrike < Mind.Micro.StuckTime)
            return;

        comp.StuckSince = now;
        comp.StuckTimes++;
        var side = Vector2.Normalize(new Vector2(-way.Y, way.X));
        comp.Sidestep = _random.Prob(0.5f) ? side : -side;
        if (comp.StuckTimes % 3 == 0)
            comp.Sidestep = -Vector2.Normalize(way);

        comp.SidestepUntil = now + Mind.Micro.SidestepTime;

        // something stands here the walking grid does not know of
        if (comp.StuckTimes == 2 && comp.Area is { } area)
            _nav.Refresh(area.Grid, comp.Position, 2.5f);
    }

    /// <summary>
    /// A bug that fell into a dug-out or got onto a roof scrambles back to the ground when there is nobody to fight there
    /// </summary>
    private void ClimbOut(Entity<ST14HiveBugMindComponent> bug, TimeSpan now)
    {
        var comp = bug.Comp;
        if (!comp.OffLevel || comp.Target != null || comp.Caste?.Role is null or ST14HiveRole.Larva && comp.Work != null)
        {
            comp.OffLevelSince = null;
            return;
        }

        comp.OffLevelSince ??= now;
        if (now - comp.OffLevelSince < TimeSpan.FromSeconds(6) || comp.Area is not { } area || _nav.GetNav(area.Grid) is not { } nav)
            return;

        var node = nav.NearestFree(comp.Position, 6, true);
        if (node < 0)
            return;

        comp.OffLevelSince = null;
        _transform.SetCoordinates(bug, new EntityCoordinates(area.Grid, nav.PositionOf(node)));
    }

    #endregion
}
