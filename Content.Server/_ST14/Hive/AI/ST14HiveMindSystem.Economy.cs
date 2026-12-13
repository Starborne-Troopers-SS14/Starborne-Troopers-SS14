using System.Linq;
using System.Numerics;
using Content.Shared.Spawners.Components;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Roles;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The household of the hive: the start of a battle, biomass in its three purses, larvae, castes and nests. It all runs
/// on what the hive already has - queens, hive points, evolution - the biomass only pays for it
/// </summary>
public sealed partial class ST14HiveMindSystem
{
    [Dependency] private ST14HiveQueenSystem _queens = default!;

    private static readonly TimeSpan EconomyInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Jobs whose spawn points mark where a map wants the hive
    /// </summary>
    private static readonly ProtoId<JobPrototype> BugJob = "ST14Bug";

    private static readonly ProtoId<JobPrototype> BrainJob = "ST14BrainBug";

    /// <summary>
    /// A nest is planted only where no trooper was seen this near
    /// </summary>
    private const float PlantSafety = 14f;

    private const float PlantRange = 70f;

    private TimeSpan _nextFeed;

    /// <summary>
    /// When each queen laid last
    /// </summary>
    private readonly Dictionary<EntityUid, TimeSpan> _raising = new();

    #region Start

    /// <summary>
    /// Opens the books of a battle. At the start of a round the hive also gets its first swarm
    /// </summary>
    private void StartBattle(bool seed)
    {
        Blackboard.Reset();
        _started = true;
        var now = _timing.CurTime;
        Blackboard.Started = now;
        Blackboard.LastOperation = now;
        Earn(Mind.Economy.StartBiomass, Mind.Phases[0]);
        _nextRumours = now + Mind.Senses.RumourInterval;

        if (seed)
            SeedHive();
    }

    /// <summary>
    /// The sector the hive starts the battle in gets a queen if it has none, the first bugs and the brain bug
    /// </summary>
    private void SeedHive()
    {
        EntityUid? home = null;
        var start = _sectors.StartOf(ST14GalaxyFaction.Arachnid);
        if (start >= 0)
        {
            home = _sectors.LoadedMaps.TryGetValue(start, out var map) ? map : null;
        }
        else if (_sectors.Planet == null)
        {
            // outside the war a map says itself that it has a hive
            var markers = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
            while (home == null && markers.MoveNext(out _, out var point, out var xform))
            {
                if (point.Job == BugJob || point.Job == BrainJob)
                    home = xform.MapUid;
            }
        }

        if (home is not { } uid)
            return;

        SeedArea(uid);
    }

    /// <summary>
    /// Puts the first swarm on a map
    /// </summary>
    public void SeedArea(EntityUid map)
    {
        RefreshAreas();
        if (!TryGetArea(map, null, out var area, out _) || _nav.GetNav(area.Grid) is not { } nav)
        {
            Log.Error($"The hive has no ground to start on: {ToPrettyString(map)}");
            return;
        }

        RefreshAreas();
        for (var i = area.Queens.Count; i < Mind.Economy.MinQueens; i++)
        {
            if (QueenSite(area, nav) is not { } site)
            {
                Log.Error($"No place for a queen on {ToPrettyString(map)}");
                break;
            }

            Spawn(_sectors.QueenPrototype ?? "ST14MobBugQueen", new EntityCoordinates(area.Grid, site));
        }

        RefreshAreas();
        Gather(_timing.CurTime);

        var centers = BugMarkers(area);
        if (centers.Count == 0)
            centers.AddRange(area.Queens.Select(q => q.Position));
        if (centers.Count == 0)
            return;

        var wanted = WantedPopulation();
        var missing = (int) MathF.Ceiling(wanted * Mind.Economy.StartPopulation) - area.Bugs.Count;
        for (var i = 0; i < missing; i++)
        {
            if (SpotAround(nav, _random.Pick(centers), 9f) is { } spot)
                Spawn(Mind.Economy.StartBug, new EntityCoordinates(area.Grid, spot));
        }

        // one brain for the whole war party
        if (Mind.Economy.BrainBug is { } brain && !BrainAlive() && SpotAround(nav, area.Queens.Count > 0 ? area.Queens[0].Position : centers[0], 6f) is { } place)
            Spawn(brain, new EntityCoordinates(area.Grid, place));

        Log.Info($"The hive starts on {ToPrettyString(map)} with {Math.Max(0, missing)} new bugs out of {wanted} wanted");
    }

    private List<Vector2> BugMarkers(ST14HiveArea area)
    {
        var markers = new List<Vector2>();
        var query = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var point, out _))
        {
            if (point.Job == BugJob && TryLocate(uid, out var on, out var position) && on == area)
                markers.Add(position);
        }

        return markers;
    }

    /// <summary>
    /// A place of the map made for a queen, or the open ground furthest from where the troopers come in
    /// </summary>
    private Vector2? QueenSite(ST14HiveArea area, ST14HiveNavGrid nav)
    {
        const float body = 1.8f;

        var slots = EntityQueryEnumerator<ST14SectorQueenSlotComponent, TransformComponent>();
        while (slots.MoveNext(out var uid, out _, out _))
        {
            if (TryLocate(uid, out var on, out var position) && on == area && area.Queens.All(q => (q.Position - position).Length() > 4f) &&
                nav.LineClear(position, position, body))
                return position;
        }

        var enemies = new List<Vector2>();
        var points = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (points.MoveNext(out var uid, out var point, out _))
        {
            if (point.Job != null && point.Job != BugJob && point.Job != BrainJob && TryLocate(uid, out var on, out var position) && on == area)
                enemies.Add(position);
        }

        Vector2? best = null;
        var bestScore = float.MinValue;
        for (var i = 0; i < 400; i++)
        {
            var spot = new Vector2(nav.Origin.X + _random.NextFloat() * nav.Width, nav.Origin.Y + _random.NextFloat() * nav.Height);
            if (area.Cell >= 0 && !ST14SectorGeometry.Contains(ST14SectorGeometry.Center + (spot - ST14SectorGeometry.Center) * 1.25f))
                continue;

            if (!nav.LineClear(spot, spot, body))
                continue;

            var score = enemies.Count == 0 ? _random.NextFloat() : enemies.Min(e => (e - spot).Length());
            if (score <= bestScore)
                continue;

            best = spot;
            bestScore = score;
        }

        return best;
    }

    /// <summary>
    /// A free place a bug can walk to from the centre
    /// </summary>
    private Vector2? SpotAround(ST14HiveNavGrid nav, Vector2 center, float range)
    {
        var start = nav.NearestFree(center, 5, true);
        if (start < 0)
            return null;

        var field = ST14HiveFlowField.Build(nav, new List<int> { start }, (int) MathF.Ceiling(range) + 2);
        for (var i = 0; i < 30; i++)
        {
            var node = nav.NodeAt(center + _random.NextAngle().ToVec() * (2f + _random.NextFloat() * (range - 2f)));
            if (field.DistanceAt(node) < range * 2f && nav.CostOf(node) is > 0f and < 3f)
                return nav.PositionOf(node);
        }

        return nav.PositionOf(start);
    }

    private int WantedPopulation()
    {
        var troopers = 0;
        var query = EntityQueryEnumerator<HumanoidProfileComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out _, out var state))
        {
            if (!_mobState.IsDead(uid, state) && !_rules.IsHive(uid))
                troopers++;
        }

        var economy = Mind.Economy;
        return Math.Clamp((int) (economy.BasePopulation + troopers * economy.PopulationPerTrooper), economy.MinPopulation, economy.MaxPopulation);
    }

    #endregion

    #region Biomass

    private void UpdateEconomy(TimeSpan now)
    {
        var economy = Mind.Economy;
        Blackboard.WantedPopulation = WantedPopulation();

        var queens = _areas.Values.Sum(a => a.Queens.Count);
        var minutes = (float) EconomyInterval.TotalMinutes;
        Earn((queens * economy.QueenIncome + Blackboard.Nests * economy.NestIncome) * minutes, Mind.Phases[Blackboard.Phase]);

        LayLarvae(now);
        if (now >= _nextFeed)
        {
            _nextFeed = now + economy.FeedInterval;
            FeedLarvae();
            HealElite();
        }

        GrowLarvae();
        RaiseElite();
        AssignWork();
    }

    /// <summary>
    /// Biomass goes into the purses by the shares of the phase. A full swarm needs no more larvae: their share goes to
    /// the others then
    /// </summary>
    public void Earn(float biomass, ST14HivePhase phase)
    {
        if (biomass <= 0f)
            return;

        Blackboard.Gathered += biomass;
        var total = phase.Budget.Values.Sum();
        if (total <= 0f)
        {
            Blackboard.Biomass[ST14HiveBudget.Basic] = Purse(ST14HiveBudget.Basic) + biomass;
            return;
        }

        foreach (var (budget, share) in phase.Budget)
        {
            var part = biomass * share / total;
            if (budget == ST14HiveBudget.Basic && Blackboard.WantedPopulation > 0 && Blackboard.Population >= Blackboard.WantedPopulation)
            {
                Blackboard.Biomass[ST14HiveBudget.Elite] = Purse(ST14HiveBudget.Elite) + part / 2f;
                Blackboard.Biomass[ST14HiveBudget.Expansion] = Purse(ST14HiveBudget.Expansion) + part / 2f;
                continue;
            }

            Blackboard.Biomass[budget] = Purse(budget) + part;
        }
    }

    public float Purse(ST14HiveBudget budget)
    {
        return Blackboard.Biomass.GetValueOrDefault(budget);
    }

    private bool Spend(ST14HiveBudget budget, float biomass)
    {
        if (Purse(budget) < biomass)
            return false;

        Blackboard.Biomass[budget] = Purse(budget) - biomass;
        return true;
    }

    /// <summary>
    /// A larva bit a corpse: the whole hive feeds on it
    /// </summary>
    public void OnBite()
    {
        if (Enabled && _started)
            Earn(Mind.Economy.BiteBiomass, Mind.Phases[Blackboard.Phase]);
    }

    private void LayLarvae(TimeSpan now)
    {
        var population = Blackboard.Population;
        foreach (var area in _areas.Values)
        {
            foreach (var (queen, _) in area.Queens)
            {
                if (population >= Blackboard.WantedPopulation || Purse(ST14HiveBudget.Basic) < Mind.Economy.LarvaCost)
                    return;

                if (_raising.TryGetValue(queen, out var last) && now - last < Mind.Economy.LayPause || !_queens.TryLay(queen))
                    continue;

                _raising[queen] = now;
                Spend(ST14HiveBudget.Basic, Mind.Economy.LarvaCost);
                population++;
            }
        }
    }

    private bool NearQueen(ST14HiveArea? area, Vector2 position, float range)
    {
        return area != null && area.Queens.Any(q => (q.Position - position).LengthSquared() < range * range);
    }

    private void FeedLarvae()
    {
        var larvae = EntityQueryEnumerator<ST14BugLarvaComponent, ST14HiveBugMindComponent>();
        while (larvae.MoveNext(out _, out var larva, out var bug))
        {
            if (!bug.Led || larva.Biomass >= larva.BiomassNeeded || !NearQueen(bug.Area, bug.Position, Mind.Economy.FeedRange))
                continue;

            if (!Spend(ST14HiveBudget.Basic, Mind.Economy.FeedCost))
                return;

            larva.Biomass++;
        }
    }

    /// <summary>
    /// The elite that pulled out of a fight is nursed back by the queens
    /// </summary>
    private void HealElite()
    {
        foreach (var area in _areas.Values)
        {
            foreach (var (uid, bug) in area.Bugs)
            {
                if (!bug.Recovering || !NearQueen(area, bug.Position, Mind.Economy.FeedRange) ||
                    !Spend(ST14HiveBudget.Elite, Mind.Economy.FeedCost))
                    continue;

                _damage.HealEvenly(uid, -Mind.Economy.HealPerFeed);
                if (HealthLeft(uid) > 0.85f)
                    bug.Recovering = false;
            }
        }
    }

    /// <summary>
    /// Full larvae turn into the caste the hive needs most out of those a larva can become
    /// </summary>
    private void GrowLarvae()
    {
        var grown = new List<Entity<ST14HiveMemberComponent>>();
        var larvae = EntityQueryEnumerator<ST14BugLarvaComponent, ST14HiveBugMindComponent, ST14HiveMemberComponent>();
        while (larvae.MoveNext(out var uid, out var larva, out var bug, out var member))
        {
            if (bug.Led && larva.Biomass >= larva.BiomassNeeded)
                grown.Add((uid, member));
        }

        foreach (var larva in grown)
        {
            foreach (var caste in WantedCastes(false))
            {
                if (_hive.GetStatus(larva, caste) != ST14CasteStatus.Available)
                    continue;

                _hive.Evolve(larva, caste);
                break;
            }
        }
    }

    /// <summary>
    /// Castes the mind knows, the most needed first. Against walls and vehicles the hive wants what breaks them
    /// </summary>
    public List<ST14HiveCastePrototype> WantedCastes(bool elite)
    {
        var fortification = Input(ST14HiveInput.Fortification, null);
        var vehicles = Input(ST14HiveInput.Vehicles, null);
        var scored = new List<(ST14HiveCastePrototype Caste, float Score)>();
        foreach (var data in Mind.Castes)
        {
            if (data.Elite != elite || data.Role is ST14HiveRole.Larva or ST14HiveRole.Brain ||
                !_prototype.Resolve(data.Caste, out var caste) || caste.Entity == null)
                continue;

            var score = data.AgainstTroopers + data.AgainstFortification * fortification + data.AgainstVehicles * vehicles;

            // a swarm of one kind is easy to deal with
            var have = _areas.Values.Sum(a => a.Bugs.Count(b => b.Comp.Caste == data));
            scored.Add((caste, score / (1f + 0.15f * have)));
        }

        return scored.OrderByDescending(s => s.Score).Select(s => s.Caste).ToList();
    }

    /// <summary>
    /// The elite purse turns bugs into better ones, the expansion purse opens what is still closed
    /// </summary>
    private void RaiseElite()
    {
        var all = _areas.Values.SelectMany(a => a.Bugs).Where(b => b.Comp.Caste?.Role is not (null or ST14HiveRole.Larva or ST14HiveRole.Brain)).ToList();
        if (all.Count == 0 || all.Count(b => b.Comp.Caste!.Elite) >= all.Count * Mind.Economy.MaxEliteShare)
            return;

        foreach (var caste in WantedCastes(true))
        {
            var data = _castes[caste.ID];

            // the way to the caste is bought first; saving for it does not stop the next one from being raised
            if (!_hive.IsOpen(caste))
            {
                var missing = Math.Max(0, _hive.OpenCost(caste) - _hive.HivePoints);
                if (Blackboard.Phase > 0 && Spend(ST14HiveBudget.Expansion, missing * Mind.Economy.HivePointPrice))
                {
                    _hive.AddHivePoints(missing);
                    _hive.TryOpen(caste);
                }

                continue;
            }

            Entity<ST14HiveMemberComponent>? best = null;
            foreach (var (uid, bug) in all)
            {
                if (!bug.Led || bug.Pack != null || bug.Caste!.Elite || !NearQueen(bug.Area, bug.Position, Mind.Economy.FeedRange * 1.5f) ||
                    !TryComp<ST14HiveMemberComponent>(uid, out var member) ||
                    _hive.GetStatus((uid, member), caste) is not (ST14CasteStatus.Available or ST14CasteStatus.NotEnoughPoints))
                    continue;

                if (best == null || member.EvolutionPoints > best.Value.Comp.EvolutionPoints)
                    best = (uid, member);
            }

            if (best is not { } chosen)
                continue;

            // what the bug has earned in fights is for free
            var points = MathF.Max(0f, caste.Cost - chosen.Comp.EvolutionPoints);
            if (!Spend(ST14HiveBudget.Elite, data.Cost + points * Mind.Economy.PointPrice))
                return;

            _hive.AddEvolutionPoints(chosen.AsNullable(), points);
            _hive.Evolve(chosen, caste);
            return;
        }
    }

    #endregion

    #region Work

    /// <summary>
    /// Sends larvae to corpses and free bugs to the points nobody holds
    /// </summary>
    private void AssignWork()
    {
        var corpses = new List<(EntityUid Uid, ST14HiveArea Area, Vector2 Position)>();
        var mobs = EntityQueryEnumerator<HumanoidProfileComponent, MobStateComponent>();
        while (mobs.MoveNext(out var uid, out _, out var state))
        {
            if (_mobState.IsDead(uid, state) && !_rules.IsHive(uid) && !_container.IsEntityOrParentInContainer(uid) &&
                TryLocate(uid, out var on, out var position))
                corpses.Add((uid, on, position));
        }

        var eaters = new Dictionary<EntityUid, int>();
        var larvae = EntityQueryEnumerator<ST14BugLarvaComponent, ST14HiveBugMindComponent>();
        while (larvae.MoveNext(out _, out var larva, out var bug))
        {
            if (!bug.Led || larva.Biomass >= larva.BiomassNeeded)
            {
                bug.Work = null;
                continue;
            }

            bug.Work = null;
            var nearest = Mind.Micro.CorpseRange;
            foreach (var corpse in corpses)
            {
                // the larvae spread over the corpses, and stay away from guns
                var distance = corpse.Area == bug.Area ? (corpse.Position - bug.Position).Length() + eaters.GetValueOrDefault(corpse.Uid) * 6f : float.MaxValue;
                if (distance >= nearest || FirepowerAt(corpse.Area, corpse.Position) > 0.5f)
                    continue;

                nearest = distance;
                bug.Work = corpse.Uid;
            }

            if (bug.Work is { } eaten)
                eaters[eaten] = eaters.GetValueOrDefault(eaten) + 1;
        }

        foreach (var point in Blackboard.Points)
        {
            var needed = point.Holder == null && !Blackboard.Contacts.Values.Any(c => c.Area == point.Area && !c.Down &&
                (c.Position - point.Position).LengthSquared() < PlantSafety * PlantSafety);

            if (point.Planter is { } planter)
            {
                if (needed && TryComp<ST14HiveBugMindComponent>(planter, out var old) && old.Led && old.Area == point.Area && !old.Recovering)
                    continue;

                if (TryComp<ST14HiveBugMindComponent>(planter, out var freed) && freed.Work == point.Field)
                    freed.Work = null;

                point.Planter = null;
            }

            if (!needed)
                continue;

            Entity<ST14HiveBugMindComponent>? best = null;
            var nearest = PlantRange;
            foreach (var candidate in point.Area.Bugs)
            {
                var bug = candidate.Comp;
                var distance = (bug.Position - point.Position).Length();
                if (distance >= nearest || !bug.Led || bug.Work != null || bug.Recovering || bug.Caste?.Role is null or ST14HiveRole.Larva or ST14HiveRole.Brain ||
                    !HasComp<ST14NestPlanterComponent>(candidate))
                    continue;

                // a pack spares a bug only when it stands on the point it came for
                if (bug.Pack is { } pack && (pack.State is ST14HivePackState.Gathering or ST14HivePackState.Advancing || distance > 20f))
                    continue;

                nearest = distance;
                best = candidate;
            }

            if (best is not { } chosen)
                continue;

            chosen.Comp.Work = point.Field;
            point.Planter = chosen;
        }
    }

    #endregion
}
