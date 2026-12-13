using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors;
using Content.Server._ST14.ZLevels.Layers;
using Content.Server.GameTicking;
using Content.Server.NPC.HTN;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The mind of the hive: it leads every bug nobody plays. It thinks on three levels, each at its own pace -
/// the strategy of the whole hive every couple of seconds (.Strategy, .Economy), the packs a few times a second (.Packs)
/// and the single bug many times a second (.Micro). They share one memory, the <see cref="Blackboard"/>, filled by the
/// senses of the bugs (.Senses). What a bug does with what it knows is decided by its HTN domain.
/// All numbers are in <see cref="ST14HiveMindPrototype"/>
/// </summary>
public sealed partial class ST14HiveMindSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedST14HiveSystem _rules = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14BugAbilitySystem _abilities = default!;
    [Dependency] private ST14HiveNavSystem _nav = default!;
    [Dependency] private ST14HiveSystem _hive = default!;
    [Dependency] private ST14SectorSystem _sectors = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private ST14ZLayerSystem _layers = default!;

    /// <summary>
    /// Everything the hive knows and has
    /// </summary>
    public readonly ST14HiveBlackboard Blackboard = new();

    /// <summary>
    /// The numbers the hive lives by
    /// </summary>
    public ST14HiveMindPrototype Mind { get; private set; } = default!;

    /// <summary>
    /// The hive runs on its own. Off, the bugs just stand
    /// </summary>
    public bool Enabled { get; private set; }

    /// <summary>
    /// How long the last tick of the mind took, for admins and the measurements
    /// </summary>
    [ViewVariables]
    public TimeSpan LastUpdate { get; private set; }

    private readonly Stopwatch _watch = new();

    private readonly Dictionary<EntityUid, ST14HiveArea> _areas = new();

    /// <summary>
    /// Which area a map belongs to and whether it is its ground. Forgotten every second, levels may be added
    /// </summary>
    private readonly Dictionary<EntityUid, (ST14HiveArea? Area, bool Ground)> _areaOf = new();

    private readonly Dictionary<ProtoId<ST14HiveCastePrototype>, ST14HiveCasteData> _castes = new();

    private TimeSpan _nextSense;
    private TimeSpan _nextInfluence;
    private TimeSpan _nextStrategy;
    private TimeSpan _nextTactics;
    private TimeSpan _nextEconomy;

    /// <summary>
    /// The hive has been set up for this battle
    /// </summary>
    private bool _started;

    public override void Initialize()
    {
        base.Initialize();

        // the input of a bug has to be there when the movers run
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));

        Subs.CVar(_cfg, ST14CVars.HiveAi, value => Enabled = value, true);
        Subs.CVar(_cfg, ST14CVars.HiveAiMind, _ => LoadMind());

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnCleanup);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevelChanged);

        SubscribeLocalEvent<ST14HiveBugMindComponent, MapInitEvent>(OnBugMapInit);
        SubscribeLocalEvent<ST14HiveBugMindComponent, ComponentShutdown>(OnBugShutdown);
        SubscribeLocalEvent<ST14HiveBugMindComponent, MobStateChangedEvent>(OnBugMobState);
        SubscribeLocalEvent<ST14HiveBugMindComponent, DamageChangedEvent>(OnBugDamaged);
        SubscribeLocalEvent<ST14HiveQueenComponent, DamageChangedEvent>(OnQueenDamaged);
        SubscribeLocalEvent<ST14ResourcePointHolderComponent, DamageChangedEvent>(OnNestDamaged);

        SubscribeLocalEvent<ST14HiveDamagedEvent>(OnHiveDamaged);
        SubscribeLocalEvent<ST14MarineSquadSpottedEvent>(OnSquadSpotted);

        LoadMind();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<ST14HiveMindPrototype>())
            LoadMind();
    }

    private void LoadMind()
    {
        var id = _cfg.GetCVar(ST14CVars.HiveAiMind);
        if (!_prototype.TryIndex<ST14HiveMindPrototype>(id, out var mind))
        {
            if (Mind != null)
                Log.Error($"There is no hive mind {id}, the hive keeps the old one");

            mind = Mind ?? _prototype.EnumeratePrototypes<ST14HiveMindPrototype>().First();
        }

        Mind = mind;
        _castes.Clear();
        foreach (var caste in mind.Castes)
        {
            _castes[caste.Caste] = caste;
        }
    }

    private void OnCleanup(RoundRestartCleanupEvent ev)
    {
        Forget();
    }

    /// <summary>
    /// The hive forgets the battle and starts over with whatever bugs there are
    /// </summary>
    public void Forget()
    {
        _started = false;
        Blackboard.Reset();
        _areas.Clear();
        _areaOf.Clear();
        _fields.Clear();
        _cooldowns.Clear();
        _noWay.Clear();
        _raising.Clear();
        _nav.Clear();
    }

    private void OnRunLevelChanged(GameRunLevelChangedEvent ev)
    {
        if (ev.New == GameRunLevel.InRound && Enabled)
            StartBattle(true);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!Enabled)
        {
            LastUpdate = TimeSpan.Zero;
            return;
        }

        _watch.Restart();
        Think();
        LastUpdate = _watch.Elapsed;
    }

    private void Think()
    {
        var now = _timing.CurTime;
        Gather(now);
        if (Blackboard.Population == 0 && _areas.Values.All(a => a.Queens.Count == 0))
            return;

        if (!_started)
            StartBattle(false);

        if (now >= _nextInfluence)
        {
            _nextInfluence = now + Mind.InfluenceInterval;
            UpdateKnowledge(now);
            UpdateInfluence(now);
        }

        if (now >= _nextSense)
        {
            _nextSense = now + Mind.SenseInterval;
            LookAround(now);
        }

        if (now >= _nextEconomy)
        {
            _nextEconomy = now + EconomyInterval;
            UpdateEconomy(now);
        }

        if (now >= _nextStrategy)
        {
            _nextStrategy = now + Mind.StrategyInterval;
            UpdateStrategy(now);
        }

        if (now >= _nextTactics)
        {
            _nextTactics = now + Mind.TacticsInterval;
            UpdatePacks(now);
        }

        _fieldsBuilt = 0;
        UpdateMicro(now);
        Move(now);
    }

    #region Bugs

    private void OnBugMapInit(Entity<ST14HiveBugMindComponent> ent, ref MapInitEvent args)
    {
        // a swarm hatched at once does not think at once
        ent.Comp.NextThink = _timing.CurTime + _random.NextFloat() * Mind.MicroInterval;
    }

    private void OnBugShutdown(Entity<ST14HiveBugMindComponent> ent, ref ComponentShutdown args)
    {
        LeavePack(ent);
    }

    private void OnBugMobState(Entity<ST14HiveBugMindComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        LeavePack(ent);
        Blackboard.Aggression = MathF.Min(1f, Blackboard.Aggression + 3f / Math.Max(10, Blackboard.Population));
    }

    /// <summary>
    /// Where every bug is this tick, and whether the mind leads it
    /// </summary>
    private void Gather(TimeSpan now)
    {
        foreach (var area in _areas.Values)
        {
            area.Bugs.Clear();
        }

        var population = 0;
        var query = EntityQueryEnumerator<ST14HiveBugMindComponent, ST14HiveMemberComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var bug, out var member, out var xform))
        {
            bug.Led = false;
            if (_mobState.IsDead(uid) || xform.MapUid is not { } map || !TryGetArea(map, xform.GridUid, out var area, out var ground))
            {
                bug.Area = null;
                continue;
            }

            population++;
            bug.Area = area;
            bug.Position = Vector2.Transform(_transform.GetWorldPosition(xform), area.ToLocal);
            bug.OffLevel = !ground;
            bug.Led = HasComp<ActiveNPCComponent>(uid) && !HasComp<ST14RidingComponent>(uid);
            bug.Caste ??= member.Caste is { } caste ? _castes.GetValueOrDefault(caste) : null;
            area.Bugs.Add((uid, bug));

            // played or put to sleep by an admin: the pack goes on without it
            if (!bug.Led && bug.Pack != null)
                LeavePack((uid, bug));
        }

        Blackboard.Population = population;
    }

    private void LeavePack(Entity<ST14HiveBugMindComponent> bug)
    {
        bug.Comp.Pack?.Members.Remove(bug);
        bug.Comp.Pack = null;
    }

    public float HealthLeft(EntityUid uid)
    {
        return _abilities.HealthLeft(uid) ?? 1f;
    }

    #endregion

    #region Areas

    /// <summary>
    /// The area a map belongs to: the sector for any of its levels, the map itself outside the war
    /// </summary>
    public bool TryGetArea(EntityUid map, EntityUid? grid, [NotNullWhen(true)] out ST14HiveArea? area, out bool ground)
    {
        if (_areaOf.TryGetValue(map, out var known) && (known.Area != null || grid == null))
        {
            (area, ground) = known;
            return area != null;
        }

        var main = _layers.GetLevels(map).GetValueOrDefault(0, map);
        ground = main == map;

        if (!_areas.TryGetValue(main, out area) || TerminatingOrDeleted(area.Grid))
        {
            var floor = _zLevels.TryGetLayerGrid(main, out var found) ? found.Value.Owner : ground ? grid : null;
            if (floor is not { } uid)
            {
                area = null;
                _areaOf[map] = (null, ground);
                return false;
            }

            area = new ST14HiveArea(main, uid, _sectors.CellOf(main));
            UpdateMatrix(area);
            _areas[main] = area;
        }

        _areaOf[map] = (area, ground);
        return true;
    }

    private void UpdateMatrix(ST14HiveArea area)
    {
        area.ToWorld = _transform.GetWorldMatrix(area.Grid);
        area.ToLocal = _transform.GetInvWorldMatrix(area.Grid);
        area.Rotation = _transform.GetWorldRotation(area.Grid);
    }

    /// <summary>
    /// Where something is on the ground of its sector
    /// </summary>
    public bool TryLocate(EntityUid uid, [NotNullWhen(true)] out ST14HiveArea? area, out Vector2 position)
    {
        position = default;
        var xform = Transform(uid);
        if (xform.MapUid is not { } map || !TryGetArea(map, xform.GridUid, out area, out _))
        {
            area = null;
            return false;
        }

        position = Vector2.Transform(_transform.GetWorldPosition(xform), area.ToLocal);
        return true;
    }

    /// <summary>
    /// Every second: the levels may have changed, queens die and come
    /// </summary>
    private void RefreshAreas()
    {
        _areaOf.Clear();
        foreach (var (map, area) in _areas.ToList())
        {
            if (TerminatingOrDeleted(map) || TerminatingOrDeleted(area.Grid))
            {
                _areas.Remove(map);
                continue;
            }

            area.Queens.Clear();
            UpdateMatrix(area);
        }

        var queens = EntityQueryEnumerator<ST14HiveQueenComponent, TransformComponent>();
        while (queens.MoveNext(out var uid, out _, out _))
        {
            if (!_mobState.IsDead(uid) && TryLocate(uid, out var area, out var position))
                area.Queens.Add((uid, position));
        }
    }

    public IEnumerable<ST14HiveArea> Areas => _areas.Values;

    #endregion
}

/// <summary>
/// A queen, a nest or the brain bug is being hurt. The whole swarm hears of it
/// </summary>
[ByRefEvent]
public readonly record struct ST14HiveDamagedEvent(EntityUid Uid, ST14HiveArea Area, Vector2 Position, float Damage);

/// <summary>
/// A squad of troopers came into sight of the swarm
/// </summary>
[ByRefEvent]
public readonly record struct ST14MarineSquadSpottedEvent(ST14HiveArea Area, Vector2 Position, int Size);
