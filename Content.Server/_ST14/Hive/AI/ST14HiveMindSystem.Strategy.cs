using System.Linq;
using System.Numerics;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.MainHub;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The strategy: phases of the battle and the weighing of actions. Every action has its reasons in the prototype; what
/// the hive knows goes in as numbers from 0 to 1, the action with the highest score wins and becomes an operation
/// </summary>
public sealed partial class ST14HiveMindSystem
{
    [Dependency] private ST14GalaxyWarSystem _war = default!;
    [Dependency] private ST14SectorCrossingSystem _crossing = default!;

    /// <summary>
    /// When each action may be chosen again
    /// </summary>
    private readonly Dictionary<string, TimeSpan> _cooldowns = new();

    /// <summary>
    /// The scores of the last weighing, for admins and tests
    /// </summary>
    [ViewVariables]
    public readonly Dictionary<string, float> Scores = new();

    /// <summary>
    /// What an action would be after
    /// </summary>
    private sealed record Objective(ST14HiveArea Area, Vector2 Position, ST14HiveKnownPoint? Point = null);

    private ST14HivePhase Phase => Mind.Phases[Math.Clamp(Blackboard.Phase, 0, Mind.Phases.Count - 1)];

    private void UpdateStrategy(TimeSpan now)
    {
        // what hurts now counts more than what hurt a minute ago
        var step = (float) Mind.StrategyInterval.TotalSeconds;
        Blackboard.Aggression *= MathF.Pow(0.5f, step / 60f);
        Blackboard.HiveThreat *= MathF.Pow(0.5f, step / 10f);

        UpdatePhase(now);
        CloseOperations();

        // the best that can be done: the first wish may have nobody to carry it out
        foreach (var (action, objective) in ChooseActions(now))
        {
            if (Launch(action, objective, now))
                return;
        }
    }

    private void UpdatePhase(TimeSpan now)
    {
        if (Blackboard.Phase + 1 >= Mind.Phases.Count)
            return;

        var next = Mind.Phases[Blackboard.Phase + 1];
        var enough = Blackboard.Population >= next.MinPopulation * Blackboard.WantedPopulation && Blackboard.Gathered >= next.MinGathered;
        var time = now - Blackboard.Started >= next.MinTime;
        if (!enough || !time && Blackboard.Aggression < next.Aggression)
            return;

        Blackboard.Phase++;
        Log.Info($"The hive enters the phase {next.Id}: {Blackboard.Population} bugs of {Blackboard.WantedPopulation}, {Blackboard.Gathered:0} biomass gathered");
    }

    private void CloseOperations()
    {
        Blackboard.Operations.RemoveAll(o => o.Packs.All(p => p.Members.Count == 0 || !Blackboard.Packs.Contains(p)));
    }

    #region Weighing

    /// <summary>
    /// What the hive would do right now, the best first; nothing when it had better wait
    /// </summary>
    private List<(ST14HiveActionData Action, Objective Objective)> ChooseActions(TimeSpan now)
    {
        Scores.Clear();
        var calm = now - Blackboard.LastOperation >= Mind.StrategyPause && Blackboard.Operations.Count(o => !o.Action.Urgent) < Phase.MaxOperations;

        var fit = new List<(ST14HiveActionData Action, Objective Objective, float Score)>();
        foreach (var action in Mind.Actions)
        {
            if (Find(action) is not { } objective)
                continue;

            var score = Score(action, objective);
            Scores[action.Id] = score;

            // the scores are there to look at even while the hive waits
            if (!action.Urgent && !calm || _cooldowns.TryGetValue(action.Id, out var until) && now < until ||
                score < action.Threshold || score <= 0f)
                continue;

            fit.Add((action, objective, score));
        }

        return fit.OrderByDescending(f => f.Score).Select(f => (f.Action, f.Objective)).ToList();
    }

    private float Score(ST14HiveActionData action, Objective? objective)
    {
        var score = action.Weight * Phase.ActionWeights.GetValueOrDefault(action.Id, 1f);
        foreach (var reason in action.Considerations)
        {
            score *= reason.Score(Input(reason.Input, objective));
        }

        return score;
    }

    /// <summary>
    /// Weighs all actions without choosing: the highest first
    /// </summary>
    public List<(string Id, float Score)> WeighActions()
    {
        var scores = new List<(string, float)>();
        foreach (var action in Mind.Actions)
        {
            if (Find(action) is { } objective)
                scores.Add((action.Id, Score(action, objective)));
        }

        return scores.OrderByDescending(s => s.Item2).ToList();
    }

    private float Input(ST14HiveInput input, Objective? objective)
    {
        switch (input)
        {
            case ST14HiveInput.Strength:
                return Math.Clamp(FreeBugs().Count / (float) Math.Max(1, Blackboard.WantedPopulation), 0f, 1f);
            case ST14HiveInput.Elite:
                return Math.Clamp(FreeBugs().Count(b => b.Comp.Caste!.Elite) / 4f, 0f, 1f);
            case ST14HiveInput.Fortification:
                return Math.Clamp(Blackboard.Structures.Values.Sum(s => s.Data.Fortification) / Mind.FullFortification, 0f, 1f);
            case ST14HiveInput.Vehicles:
                return Math.Clamp(Blackboard.Structures.Values.Count(s => s.Data.Kind == ST14HiveStructureKind.Vehicle) / 3f, 0f, 1f);
            case ST14HiveInput.Enemies:
                return Math.Clamp(Blackboard.Contacts.Values.Count(c => !c.Down) * 2f / Math.Max(1, Blackboard.Population), 0f, 1f);
            case ST14HiveInput.HiveThreat:
                return Blackboard.HiveThreat;
            case ST14HiveInput.Aggression:
                return Blackboard.Aggression;
            case ST14HiveInput.OpenPoints:
                var points = Blackboard.Points.Where(p => Reachable(p.Area)).ToList();
                return points.Count == 0 ? 0f : points.Count(p => p.Holder != ST14GalaxyFaction.Arachnid) / (float) points.Count;
            case ST14HiveInput.Breach:
                return objective == null ? 0f : FindBreach(objective.Area, objective.Position, 14f).Breach;
            case ST14HiveInput.Expansion:
                return Math.Clamp(Purse(ST14HiveBudget.Expansion) / Math.Max(1f, Mind.Tunnel.Cost), 0f, 1f);
            case ST14HiveInput.Patience:
                return (float) Math.Clamp((_timing.CurTime - Blackboard.LastOperation) / TimeSpan.FromMinutes(3), 0, 1);
            default:
                return 0f;
        }
    }

    /// <summary>
    /// Fighting bugs in no pack, whole enough to go
    /// </summary>
    private List<Entity<ST14HiveBugMindComponent>> FreeBugs()
    {
        var free = new List<Entity<ST14HiveBugMindComponent>>();
        foreach (var area in _areas.Values)
        {
            foreach (var bug in area.Bugs)
            {
                if (bug.Comp is { Led: true, Pack: null, Recovering: false, Caste.Role: not (ST14HiveRole.Larva or ST14HiveRole.Brain) })
                    free.Add(bug);
            }
        }

        return free;
    }

    #endregion

    #region Objectives

    /// <summary>
    /// Where the hive has bugs or can walk to from them
    /// </summary>
    private bool Reachable(ST14HiveArea area)
    {
        return _areas.Values.Any(a => a.Bugs.Count > 0 && Hops(a, area) >= 0);
    }

    /// <summary>
    /// The middle of the hive: its queens, or the bugs when there are none left
    /// </summary>
    private (ST14HiveArea Area, Vector2 Position)? Home()
    {
        var home = _areas.Values.Where(a => a.Queens.Count > 0).MaxBy(a => a.Bugs.Count) ?? _areas.Values.Where(a => a.Bugs.Count > 0).MaxBy(a => a.Bugs.Count);
        if (home == null)
            return null;

        // the queen with the most bugs around is home, not a spot between two of them
        if (home.Queens.Count > 0)
            return (home, home.Queens.MaxBy(q => home.Bugs.Count(b => (b.Comp.Position - q.Position).LengthSquared() < 900f)).Position);

        return (home, home.Bugs.Aggregate(Vector2.Zero, (sum, b) => sum + b.Comp.Position) / home.Bugs.Count);
    }

    /// <summary>
    /// How far something is from the hive, sectors count for their width
    /// </summary>
    private float Remoteness(ST14HiveArea area, Vector2 position)
    {
        if (Home() is not { } home)
            return float.MaxValue;

        var hops = Hops(home.Area, area);
        if (hops < 0)
            return _areas.Values.Any(a => a.Bugs.Count > 0 && a == area) ? 200f : float.MaxValue;

        return hops == 0 ? (position - home.Position).Length() : hops * 170f;
    }

    /// <summary>
    /// The operation is already after something this close
    /// </summary>
    private bool Busy(ST14HiveArea area, Vector2 position, float range = 15f)
    {
        return Blackboard.Operations.Any(o => !o.Action.Urgent && o.Area == area && (o.Position - position).LengthSquared() < range * range);
    }

    private Objective? Find(ST14HiveActionData action)
    {
        Objective? best = null;
        var least = float.MaxValue;
        switch (action.Objective)
        {
            case ST14HiveObjective.Point:
                foreach (var point in Blackboard.Points)
                {
                    if (point.Holder == ST14GalaxyFaction.Arachnid || Busy(point.Area, point.Position) || NoWay(point.Area, point.Position))
                        continue;

                    // near and weakly held first; the sector of the battle decides the war
                    var cost = Remoteness(point.Area, point.Position);
                    if (cost == float.MaxValue)
                        continue;

                    cost += FirepowerAt(point.Area, point.Position) * 15f;
                    if (point.Area.Cell >= 0 && !_sectors.FrontCells().Contains(point.Area.Cell))
                        cost += 200f;

                    if (cost >= least)
                        continue;

                    least = cost;
                    best = new Objective(point.Area, point.Position, point);
                }

                return best;

            case ST14HiveObjective.Troopers:
                foreach (var squad in KnownSquads())
                {
                    var cost = Remoteness(squad.Area, squad.Position);
                    if (cost == float.MaxValue || Busy(squad.Area, squad.Position) || NoWay(squad.Area, squad.Position))
                        continue;

                    // a squad is worth a longer way than a lone trooper
                    cost -= squad.Members.Count * 12f;
                    if (cost >= least)
                        continue;

                    least = cost;
                    best = new Objective(squad.Area, squad.Position);
                }

                if (best != null)
                    return best;

                foreach (var rumour in Blackboard.Rumours)
                {
                    var cost = Remoteness(rumour.Area, rumour.Position);
                    if (cost >= least || Busy(rumour.Area, rumour.Position) || NoWay(rumour.Area, rumour.Position))
                        continue;

                    least = cost;
                    best = new Objective(rumour.Area, rumour.Position);
                }

                return best;

            case ST14HiveObjective.Fortification:
                var worth = 0f;
                foreach (var structure in Blackboard.Structures.Values)
                {
                    if (!structure.Data.Target || structure.Data.Fortification <= 0f || Busy(structure.Area, structure.Position) ||
                        !action.Tunnel && NoWay(structure.Area, structure.Position) ||
                        Remoteness(structure.Area, structure.Position) == float.MaxValue)
                        continue;

                    // the thick of it: what stands round the building counts too
                    var around = structure.Data.Fortification + FirepowerAt(structure.Area, structure.Position);
                    if (around <= worth)
                        continue;

                    worth = around;
                    best = new Objective(structure.Area, structure.Position);
                }

                return best;

            case ST14HiveObjective.Hive:
                if (Blackboard.HiveHit is { } hit && _timing.CurTime - hit.At < Mind.Tactics.DefenceTime && !Defended(hit.Area, hit.Position))
                    return new Objective(hit.Area, hit.Position);

                // troopers at the door are a reason before the first shot
                foreach (var contact in Blackboard.Contacts.Values)
                {
                    if (!contact.Down && NearQueen(contact.Area, contact.Position, Mind.Tactics.InterceptRange) && !Defended(contact.Area, contact.Position))
                        return new Objective(contact.Area, contact.Position);
                }

                return null;

            default:
                return null;
        }
    }

    private bool Defended(ST14HiveArea area, Vector2 position)
    {
        return Blackboard.Operations.Any(o => o.Action.Objective == ST14HiveObjective.Hive && o.Area == area &&
            (o.Position - position).Length() < Mind.Tactics.InterceptRange);
    }

    #endregion

    #region Sectors

    /// <summary>
    /// Sectors to cross from one area to the other, -1 when the bugs cannot get there
    /// </summary>
    private int Hops(ST14HiveArea from, ST14HiveArea to)
    {
        if (from == to)
            return 0;

        return NextSector(from, to, out _, out var hops) ? hops : -1;
    }

    /// <summary>
    /// The edge of this sector the way to the other one goes over
    /// </summary>
    private bool NextSector(ST14HiveArea from, ST14HiveArea to, out int edge, out int hops)
    {
        edge = -1;
        hops = 0;
        if (from.Cell < 0 || to.Cell < 0 || _sectors.Planet is not { } planet || !_war.TryGetWar(planet, out var war, out _))
            return false;

        // breadth first over the sectors the hive may enter; there are a few dozen at most
        var queue = new Queue<(int Cell, int First, int Hops)>();
        var seen = new HashSet<int> { from.Cell };
        queue.Enqueue((from.Cell, -1, 0));
        while (queue.TryDequeue(out var step))
        {
            if (step.Cell == to.Cell)
            {
                edge = step.First;
                hops = step.Hops;
                return true;
            }

            for (var i = 0; i < 6; i++)
            {
                if (_crossing.Leads(war, step.Cell, i, true, out _) is { } next && seen.Add(next))
                    queue.Enqueue((next, step.First < 0 ? i : step.First, step.Hops + 1));
            }
        }

        return false;
    }

    #endregion

    #region Events

    private void OnHiveDamaged(ref ST14HiveDamagedEvent ev)
    {
        var now = _timing.CurTime;
        Blackboard.HiveHit = (ev.Area, ev.Position, now);
        Blackboard.HiveThreat = MathF.Min(1f, Blackboard.HiveThreat + ev.Damage / 150f);
        Blackboard.Aggression = MathF.Min(1f, Blackboard.Aggression + ev.Damage / 800f);

        // the fight for the hive that is already on goes where the blow fell
        foreach (var operation in Blackboard.Operations)
        {
            if (operation.Action.Objective != ST14HiveObjective.Hive || operation.Area != ev.Area)
                continue;

            operation.Position = ev.Position;
            foreach (var pack in operation.Packs)
            {
                pack.LastContact = now;
                if (pack.State != ST14HivePackState.Assault)
                    SetState(pack, ST14HivePackState.Assault, now);

                SetGoal(pack, ev.Area, ev.Position);
            }
        }

        // whoever has not left yet turns back
        foreach (var pack in Blackboard.Packs)
        {
            if (pack.State == ST14HivePackState.Gathering && pack.RallyArea == ev.Area && pack.Operation.Action.Objective != ST14HiveObjective.Hive &&
                (pack.Rally - ev.Position).Length() < Mind.Tactics.DefenceRange)
                Disband(pack);
        }

        // no waiting for the next turn of the strategy
        _nextStrategy = now;
    }

    private void OnSquadSpotted(ref ST14MarineSquadSpottedEvent ev)
    {
        var now = _timing.CurTime;
        foreach (var pack in Blackboard.Packs)
        {
            if (pack.State != ST14HivePackState.Advancing || pack.GoalArea != ev.Area || pack.Data.Stance == ST14HiveStance.Flank)
                continue;

            var position = ev.Position;
            var near = pack.Members.Any(m => TryComp<ST14HiveBugMindComponent>(m, out var bug) && bug.Area == pack.GoalArea &&
                                             (bug.Position - position).Length() < Mind.Tactics.InterceptRange);
            if (!near)
                continue;

            SetGoal(pack, ev.Area, ev.Position);
            SetState(pack, ST14HivePackState.Assault, now);
            pack.LastContact = now;
        }

        _nextStrategy = now;
    }

    #endregion
}
