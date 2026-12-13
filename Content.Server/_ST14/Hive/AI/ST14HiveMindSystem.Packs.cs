using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.MainHub;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The packs: gathering, the way to the target, the assault and looking for the next target. Every bug of a pack does
/// its own fighting, the pack only says where
/// </summary>
public sealed partial class ST14HiveMindSystem
{
    #region Making

    /// <summary>
    /// Turns an action into packs on their way. False when there is nobody to send
    /// </summary>
    private bool Launch(ST14HiveActionData action, Objective objective, TimeSpan now)
    {
        var operation = new ST14HiveOperation(action, objective.Area, objective.Position) { Point = objective.Point };
        var defence = action.Objective == ST14HiveObjective.Hive;
        var free = FreeBugs().Where(b => Hops(b.Comp.Area!, objective.Area) >= 0).ToList();

        if (defence)
        {
            // whoever is near drops everything and comes
            free.RemoveAll(b => b.Comp.Area != objective.Area || (b.Comp.Position - objective.Position).Length() > Mind.Tactics.DefenceRange);
        }
        else if (Home() is { } home)
        {
            // the guard of the hive stays: those nearest to the queens
            var guard = (int) MathF.Ceiling(Phase.GuardShare * Blackboard.Population);
            free = free.OrderBy(b => b.Comp.Area == home.Area ? (b.Comp.Position - home.Position).LengthSquared() : float.MaxValue).Skip(guard).ToList();
        }

        (Vector2 Entrance, Vector2 Exit)? tunnel = null;
        if (action.Tunnel)
        {
            if (Purse(ST14HiveBudget.Expansion) < Mind.Tunnel.Cost || TunnelSite(objective) is not { } site)
                return false;

            tunnel = site;
            // nobody comes to a tunnel from another sector
            free.RemoveAll(b => b.Comp.Area != objective.Area);
        }

        foreach (var id in action.Packs)
        {
            if (!Mind.Packs.TryGetValue(id, out var data))
            {
                Log.Error($"The hive action {action.Id} wants an unknown pack {id}");
                continue;
            }

            var fitting = free.Where(b => data.Roles.Contains(b.Comp.Caste!.Role))
                .OrderBy(b => data.Roles.IndexOf(b.Comp.Caste!.Role))
                .ThenBy(b => b.Comp.Area == objective.Area ? (b.Comp.Position - objective.Position).LengthSquared() : float.MaxValue)
                .ToList();

            var count = Math.Min(data.Max, (int) MathF.Ceiling(fitting.Count * data.Share));
            if (count < data.Min)
            {
                // without the first pack there is nobody for the others to help
                if (operation.Packs.Count == 0)
                    return false;

                continue;
            }

            var pack = new ST14HivePack(id, data, operation);
            foreach (var bug in fitting.Take(count))
            {
                pack.Members.Add(bug);
                bug.Comp.Pack = pack;
                ReleaseWork(bug);
                free.Remove(bug);
            }

            pack.Strength = pack.Members.Count;
            pack.LastContact = now;
            operation.Packs.Add(pack);
            Blackboard.Packs.Add(pack);

            if (defence)
            {
                SetGoal(pack, objective.Area, objective.Position);
                SetState(pack, ST14HivePackState.Assault, now);
                continue;
            }

            SetState(pack, ST14HivePackState.Gathering, now);
            SetRally(pack, tunnel?.Entrance);
        }

        if (operation.Packs.Count == 0)
            return false;

        if (tunnel is { } way)
        {
            Spend(ST14HiveBudget.Expansion, Mind.Tunnel.Cost);
            operation.Tunnel = _tunnels.Dig(objective.Area, way.Entrance, way.Exit, Mind.Tunnel);
        }

        Blackboard.Operations.Add(operation);
        _cooldowns[action.Id] = now + action.Cooldown;
        if (!action.Urgent)
            Blackboard.LastOperation = now;

        Log.Info($"The hive starts {action.Id} at {objective.Position} on {ToPrettyString(objective.Area.Map)} with {operation.Packs.Sum(p => p.Strength)} bugs");
        return true;
    }

    /// <summary>
    /// Where the pack comes together: on the side of the hive towards the target
    /// </summary>
    private void SetRally(ST14HivePack pack, Vector2? place)
    {
        var bugs = pack.Members.Select(m => Comp<ST14HiveBugMindComponent>(m)).ToList();
        var area = bugs.GroupBy(b => b.Area!).MaxBy(g => g.Count())!.Key;
        pack.RallyArea = area;

        if (place is { } spot)
        {
            pack.Rally = spot;
            return;
        }

        var here = bugs.Where(b => b.Area == area).ToList();
        var middle = here.Aggregate(Vector2.Zero, (sum, b) => sum + b.Position) / here.Count;
        var goal = pack.Operation.Position;
        if (area != pack.Operation.Area)
        {
            goal = NextSector(area, pack.Operation.Area, out var edge, out _)
                ? middle + Content.Shared._ST14.Sectors.ST14SectorGeometry.EdgeNormal(edge) * 20f
                : middle;
        }

        var way = goal - middle;
        pack.Rally = middle;
        if (way.Length() > 12f)
            pack.Rally += Vector2.Normalize(way) * 8f;

        if (_nav.GetNav(area.Grid) is { } nav && nav.NearestFree(pack.Rally, 8, true) is >= 0 and var node)
            pack.Rally = nav.PositionOf(node);
    }

    private void SetState(ST14HivePack pack, ST14HivePackState state, TimeSpan now)
    {
        if (pack.State == state && pack.StateSince != TimeSpan.Zero)
            return;

        pack.State = state;
        pack.StateSince = now;

        // everyone looks at the situation anew, without waiting for their turn
        foreach (var member in pack.Members)
        {
            if (TryComp<ST14HiveBugMindComponent>(member, out var bug))
                bug.NextThink = TimeSpan.Zero;
        }
    }

    private void SetGoal(ST14HivePack pack, ST14HiveArea area, Vector2 position)
    {
        if (pack.GoalArea == area && (pack.Goal - position).LengthSquared() < 4f)
            return;

        pack.GoalArea = area;
        pack.Goal = position;
        if (_nav.GetNav(area.Grid) is { } nav && nav.NearestFree(position, 6, true) is >= 0 and var node)
            pack.Goal = nav.PositionOf(node);
    }

    /// <summary>
    /// The bugs of the pack are free again
    /// </summary>
    private void Disband(ST14HivePack pack)
    {
        foreach (var member in pack.Members)
        {
            if (TryComp<ST14HiveBugMindComponent>(member, out var bug) && bug.Pack == pack)
                bug.Pack = null;
        }

        pack.Members.Clear();
    }

    #endregion

    #region Leading

    private static readonly TimeSpan NoWayPatience = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan NoWayMemory = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Places the packs could not walk to, left alone for a while. A tunnel still goes there
    /// </summary>
    private readonly List<(ST14HiveArea Area, Vector2 Position, TimeSpan Until)> _noWay = new();

    private bool NoWay(ST14HiveArea area, Vector2 position)
    {
        _noWay.RemoveAll(w => w.Until < _timing.CurTime);
        return _noWay.Any(w => w.Area == area && (w.Position - position).LengthSquared() < 100f);
    }

    private void UpdatePacks(TimeSpan now)
    {
        foreach (var pack in Blackboard.Packs)
        {
            if (pack.Members.Count > 0)
                UpdatePack(pack, now);
        }

        Blackboard.Packs.RemoveAll(p => p.Members.Count == 0);
    }

    private void UpdatePack(ST14HivePack pack, TimeSpan now)
    {
        var tactics = Mind.Tactics;
        var members = new List<ST14HiveBugMindComponent>();
        for (var i = pack.Members.Count - 1; i >= 0; i--)
        {
            if (!TryComp<ST14HiveBugMindComponent>(pack.Members[i], out var bug) || bug.Pack != pack || !bug.Led || bug.Area == null)
            {
                if (bug is { } lost && lost.Pack == pack)
                    lost.Pack = null;

                pack.Members.RemoveAt(i);
                continue;
            }

            members.Add(bug);
        }

        if (members.Count == 0)
            return;

        var fighting = members.Count(b => b.Target != null);
        if (fighting > 0)
            pack.LastContact = now;

        UpdateDistance(pack, members, now);
        if (pack.Members.Count == 0)
            return;

        var since = now - pack.StateSince;
        var operation = pack.Operation;
        var vanguard = operation.Packs.Find(p => p != pack && p.Data.Stance == ST14HiveStance.Vanguard && p.Members.Count > 0);

        switch (pack.State)
        {
            case ST14HivePackState.Gathering:
                if (operation.Tunnel is { } tunnel)
                {
                    GatherAtTunnel(pack, members, tunnel, now);
                    return;
                }

                var here = members.Count(b => b.Area == pack.RallyArea && (b.Position - pack.Rally).Length() < tactics.GatherRange);
                if (here < members.Count * pack.Data.GatherShare && since < pack.Data.GatherTime)
                    return;

                // the packs of one operation leave together
                if (vanguard is { State: ST14HivePackState.Gathering } && since < pack.Data.GatherTime)
                    return;

                SetGoal(pack, operation.Area, pack.Data.Stance == ST14HiveStance.Flank
                    ? FindBreach(operation.Area, operation.Position, tactics.FlankDistance).From
                    : operation.Position);
                SetState(pack, ST14HivePackState.Advancing, now);
                return;

            case ST14HivePackState.Advancing:
                if (since > tactics.AdvanceTime)
                {
                    Disband(pack);
                    return;
                }

                if (pack.Data.Stance == ST14HiveStance.Flank && vanguard != null)
                {
                    if (members.Any(b => b.Area == pack.GoalArea && (b.Position - pack.Goal).Length() < 5f))
                        SetState(pack, ST14HivePackState.Waiting, now);

                    return;
                }

                if (fighting * 4 >= members.Count || vanguard is { State: ST14HivePackState.Assault } && pack.Distance < tactics.AssaultRange * 2f ||
                    members.Any(b => b.Area == pack.GoalArea && (b.Position - pack.Goal).Length() < tactics.AssaultRange))
                    SetState(pack, ST14HivePackState.Assault, now);

                return;

            case ST14HivePackState.Waiting:
                // the guns are busy with the vanguard, or the ambush is found out
                var struck = vanguard is not { State: ST14HivePackState.Gathering or ST14HivePackState.Advancing };
                if (!struck && since < tactics.FlankPatience && !members.Any(b => now - b.LastHurt < TimeSpan.FromSeconds(1)))
                    return;

                SetGoal(pack, operation.Area, operation.Position);
                pack.LastContact = now;
                SetState(pack, ST14HivePackState.Assault, now);
                return;

            case ST14HivePackState.Assault:
                UpdateAssault(pack, members, now);
                return;

            case ST14HivePackState.Scatter:
                if (NextTarget(pack, members, now))
                    return;

                if (since > tactics.ScatterTime)
                    Disband(pack);

                return;
        }
    }

    /// <summary>
    /// How far the middle of the pack has to go
    /// </summary>
    private void UpdateDistance(ST14HivePack pack, List<ST14HiveBugMindComponent> members, TimeSpan now)
    {
        pack.Distance = float.PositiveInfinity;
        if (pack.State is not (ST14HivePackState.Advancing or ST14HivePackState.Assault))
            return;

        var sum = 0f;
        var count = 0;
        foreach (var bug in members)
        {
            if (bug.Area != pack.GoalArea || FieldTo(bug, pack.Goal, pack.Data.Caution, now) is not { } field)
                continue;

            var distance = field.DistanceFrom(bug.Position);
            if (float.IsPositiveInfinity(distance))
                continue;

            sum += distance;
            count++;
        }

        if (count > 0)
            pack.Distance = sum / count;

        // walled in, or the target is: no use standing there till the end of the battle
        if (count > 0 || members.All(b => b.Area != pack.GoalArea || b.Target != null))
        {
            pack.NoWaySince = null;
            return;
        }

        pack.NoWaySince ??= now;
        if (now - pack.NoWaySince < NoWayPatience || pack.Operation.Action.Objective == ST14HiveObjective.Hive)
            return;

        Log.Info($"The hive finds no way to {pack.Goal} on {ToPrettyString(pack.GoalArea.Map)}");
        _noWay.Add((pack.GoalArea, pack.Goal, now + NoWayMemory));
        Disband(pack);
    }

    private void UpdateAssault(ST14HivePack pack, List<ST14HiveBugMindComponent> members, TimeSpan now)
    {
        var tactics = Mind.Tactics;
        var operation = pack.Operation;
        var quiet = now - pack.LastContact;

        // prey that runs is followed as long as the hive knows where it is
        if (operation.Action.Objective == ST14HiveObjective.Troopers && Nearest(pack.GoalArea, pack.Goal, tactics.ScatterRange / 2f) is { } prey)
            SetGoal(pack, prey.Area, prey.Position);

        if (operation.Action.Objective == ST14HiveObjective.Hive)
        {
            if (quiet > tactics.DefenceTime)
                Disband(pack);

            return;
        }

        if (operation.Point is { } point && pack.GoalArea == point.Area && (pack.Goal - point.Position).Length() < tactics.AssaultRange)
        {
            // the point is taken with a nest, AssignWork sends one of the pack to plant it
            if (point.Holder == ST14GalaxyFaction.Arachnid)
            {
                SetState(pack, ST14HivePackState.Scatter, now);
                return;
            }

            if (point.Holder == null && now - pack.StateSince < TimeSpan.FromSeconds(90))
                return;
        }

        var there = members.Any(b => b.Area == pack.GoalArea && (b.Position - pack.Goal).Length() < 8f);
        if (quiet > tactics.AssaultPatience && (there || quiet > tactics.AssaultPatience * 4))
            SetState(pack, ST14HivePackState.Scatter, now);
    }

    /// <summary>
    /// A pack that is done looks round: other troopers, then other points, then home
    /// </summary>
    private bool NextTarget(ST14HivePack pack, List<ST14HiveBugMindComponent> members, TimeSpan now)
    {
        var range = Mind.Tactics.ScatterRange;
        var area = members.GroupBy(b => b.Area!).MaxBy(g => g.Count())!.Key;
        var here = members.Where(b => b.Area == area).ToList();
        var middle = here.Aggregate(Vector2.Zero, (sum, b) => sum + b.Position) / here.Count;

        if (Nearest(area, middle, range) is { } prey)
        {
            SetGoal(pack, prey.Area, prey.Position);
            pack.LastContact = now;
            SetState(pack, ST14HivePackState.Assault, now);
            return true;
        }

        // too few are left to go anywhere on their own
        if (members.Count * 2 < pack.Data.Min)
            return false;

        ST14HiveKnownPoint? next = null;
        foreach (var point in Blackboard.Points)
        {
            var distance = (point.Position - middle).Length();
            if (point.Area != area || point.Holder == ST14GalaxyFaction.Arachnid || distance >= range || Busy(area, point.Position) && pack.Operation.Point != point)
                continue;

            range = distance;
            next = point;
        }

        if (next == null)
            return false;

        pack.Operation.Point = next;
        pack.Operation.Area = area;
        pack.Operation.Position = next.Position;
        SetGoal(pack, area, next.Position);
        pack.LastContact = now;
        SetState(pack, ST14HivePackState.Advancing, now);
        return true;
    }

    /// <summary>
    /// The nearest trooper on their feet the hive knows of
    /// </summary>
    private ST14HiveContact? Nearest(ST14HiveArea area, Vector2 position, float range)
    {
        ST14HiveContact? best = null;
        foreach (var contact in Blackboard.Contacts.Values)
        {
            var distance = (contact.Position - position).Length();
            if (contact.Area != area || contact.Down || distance >= range)
                continue;

            range = distance;
            best = contact;
        }

        return best;
    }

    #endregion

    #region Tunnel

    [Dependency] private ST14HiveTunnelSystem _tunnels = default!;

    /// <summary>
    /// Where a tunnel goes down near the hive and where it comes up near the target: hidden, out of the guns, on the side
    /// the troopers cover the least. Null when there is no such place
    /// </summary>
    private (Vector2 Entrance, Vector2 Exit)? TunnelSite(Objective objective)
    {
        if (Home() is not { } home || home.Area != objective.Area || _nav.GetNav(home.Area.Grid) is not { } nav)
            return null;

        var data = Mind.Tunnel;
        // no sense in digging what is quicker to walk
        if ((home.Position - objective.Position).Length() < data.MaxDistance * 1.5f || SpotAround(nav, home.Position, 10f) is not { } entrance)
            return null;

        Vector2? best = null;
        var bestScore = float.MinValue;
        for (var i = 0; i < 60; i++)
        {
            var spot = objective.Position + _random.NextAngle().ToVec() * _random.NextFloat(data.MinDistance, data.MaxDistance);
            var node = nav.NearestFree(spot, 2, true);
            if (node < 0)
                continue;

            spot = nav.PositionOf(node);
            var fire = FirepowerAt(objective.Area, spot);
            if (fire > data.MaxFirepower || Blackboard.Contacts.Values.Any(c => c.Area == objective.Area && (c.Position - spot).Length() < data.MinDistance && nav.Sees(c.Position, spot)))
                continue;

            var weakness = objective.Area.Influence is { } map ? map.At(map.Weakness, spot) : 0f;
            var score = weakness - fire - (spot - objective.Position).Length() / data.MaxDistance;
            if (score <= bestScore)
                continue;

            best = spot;
            bestScore = score;
        }

        return best is { } exit ? (entrance, exit) : null;
    }

    /// <summary>
    /// The pack waits at the entrance until the tunnel opens, goes through one by one and strikes when most of it is out
    /// </summary>
    private void GatherAtTunnel(ST14HivePack pack, List<ST14HiveBugMindComponent> members, EntityUid tunnel, TimeSpan now)
    {
        var gone = TerminatingOrDeleted(tunnel) || !HasComp<ST14HiveTunnelComponent>(tunnel);
        var through = members.Count(b => b.Tunnelled == tunnel);
        if (!gone && through < members.Count * 0.7f)
            return;

        SetGoal(pack, pack.Operation.Area, pack.Operation.Position);
        pack.LastContact = now;
        SetState(pack, through * 2 >= members.Count ? ST14HivePackState.Assault : ST14HivePackState.Advancing, now);
    }

    #endregion
}
