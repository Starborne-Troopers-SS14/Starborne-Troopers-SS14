using System.Numerics;
using Content.Server._ST14.Medicine;
using Content.Shared._ST14.EnergyFence;
using Content.Shared._ST14.Hellwalls;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Hive;

/// <summary>
/// The pools of acid the globs of the spitters leave on the ground
/// </summary>
public sealed partial class ST14AcidPoolSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14ArcSystem _arcs = default!;
    [Dependency] private ST14HiveSystem _hivePoints = default!;
    [Dependency] private ST14WoundSystem _wounds = default!;

    /// <summary>
    /// How often it is looked who stands in the acid
    /// </summary>
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(0.2);

    /// <summary>
    /// The acid burns and melts once in this time, by what it does in a second
    /// </summary>
    private static readonly TimeSpan BurnInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The first burn comes so soon after somebody steps in
    /// </summary>
    private static readonly TimeSpan FirstBurn = TimeSpan.FromSeconds(0.4);

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();
    private readonly List<ST14PoolTile> _tiles = new();
    private readonly List<EntityUid> _dry = new();

    /// <summary>
    /// A building melts once in a second, however many tiles of however many pools it stands in
    /// </summary>
    private readonly Dictionary<EntityUid, TimeSpan> _melted = new();

    private TimeSpan _next;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _next)
            return;

        // from the last time and not from now, or every round would be a tick of the game longer
        _next = now - _next > BurnInterval ? now + Tick : _next + Tick;
        UpdatePools(now);
        UpdateDry(now);
    }

    /// <summary>
    /// Acid comes down at a point and runs out over four tiles
    /// </summary>
    public void Spill(ST14Throw from, Vector2 point, EntProtoId pool, EntityUid? owner)
    {
        _arcs.GetPool(from, point, _tiles);
        var now = _timing.CurTime;
        foreach (var tile in _tiles)
        {
            var uid = Spawn(pool, new MapCoordinates(tile.Center, Transform(tile.Landing.Map).MapID));
            if (!TryComp<ST14AcidPoolComponent>(uid, out var comp))
                continue;

            comp.Start = now;
            comp.End = now + comp.Lifetime;
            comp.NextMelt = now + BurnInterval;
            comp.Quarter = tile.Quarter;
            comp.Holder = tile.Landing.Holder;
            comp.Spitter = owner;
            Dirty(uid, comp);

            var lift = EnsureComp<ST14LiftComponent>(uid);
            lift.Height = tile.Landing.Height;
            Dirty(uid, lift);
        }
    }

    private void UpdatePools(TimeSpan now)
    {
        var query = EntityQueryEnumerator<ST14AcidPoolComponent, ST14LiftComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var pool, out var lift, out var xform))
        {
            if (now >= pool.End || pool.Holder is { } holder && TerminatingOrDeleted(holder))
            {
                QueueDel(uid);
                continue;
            }

            var (center, rotation) = _transform.GetWorldPositionRotation(xform);
            _mobs.Clear();
            _lookup.GetEntitiesIntersecting(xform.MapID, Box2.CenteredAround(center, Vector2.One), _mobs);
            foreach (var mob in _mobs)
            {
                var off = (-rotation).RotateVec(_transform.GetWorldPosition(mob) - center);
                if (MathF.Max(MathF.Abs(off.X), MathF.Abs(off.Y)) <= 0.5f &&
                    pool.Covers(off) &&
                    !_hive.IsHive(mob) &&
                    !_mobState.IsDead(mob) &&
                    _arcs.IsAt(mob, lift.Height))
                    Soak(mob, pool, now);
            }

            if (now < pool.NextMelt)
                continue;

            pool.NextMelt += BurnInterval;
            Melt((uid, pool), xform, now);
        }
    }

    /// <summary>
    /// Somebody stands in the acid
    /// </summary>
    private void Soak(EntityUid uid, ST14AcidPoolComponent pool, TimeSpan now)
    {
        if (!TryComp<ST14InAcidComponent>(uid, out var acid))
        {
            acid = AddComp<ST14InAcidComponent>(uid);
            acid.NextBurn = now + FirstBurn;
            _popup.PopupEntity(Loc.GetString("st14-bug-acid-in"), uid, uid, PopupType.LargeCaution);
        }
        // on the seam of two tiles, or where two pools meet
        else if (acid.LastIn == now)
        {
            return;
        }

        acid.LastIn = now;
        acid.Time += Tick;
        if (now < acid.NextBurn)
            return;

        acid.NextBurn += BurnInterval;
        var strength = MathF.Min(pool.MostGrowth, 1f + pool.Growth * (float) acid.Time.TotalSeconds);
        var owner = pool.Spitter is { } bug && !TerminatingOrDeleted(bug) ? pool.Spitter : null;
        if (_damage.TryChangeDamage(uid, pool.Damage * strength, out var dealt, origin: owner) && owner is { } spitter)
            _hivePoints.AddDamagePoints(spitter, dealt);

        if (acid.Time >= pool.VenomAfter && _wounds.Envenom(uid, pool.VenomReagent, pool.Venom, pool.MostVenom) && !acid.Venomed)
        {
            acid.Venomed = true;
            _popup.PopupEntity(Loc.GetString("st14-bug-acid-venom"), uid, uid, PopupType.LargeCaution);
        }
    }

    /// <summary>
    /// Whoever is out of the acid recovers from it twice as fast as it got to them
    /// </summary>
    private void UpdateDry(TimeSpan now)
    {
        _dry.Clear();
        var query = EntityQueryEnumerator<ST14InAcidComponent>();
        while (query.MoveNext(out var uid, out var acid))
        {
            if (acid.LastIn == now)
                continue;

            acid.Time -= Tick * 2;
            if (acid.Time <= TimeSpan.Zero)
                _dry.Add(uid);
        }

        foreach (var uid in _dry)
        {
            RemComp<ST14InAcidComponent>(uid);
        }
    }

    /// <summary>
    /// The wall the acid lies on, and what stands in it, slowly melts
    /// </summary>
    private void Melt(Entity<ST14AcidPoolComponent> pool, TransformComponent xform, TimeSpan now)
    {
        // only the hive hurts the walls: the acid of a bug that is not there any more does nothing to them
        if (pool.Comp.Spitter is not { } owner || TerminatingOrDeleted(owner))
            return;

        if (pool.Comp.Holder is { } holder)
        {
            MeltOne(holder);
            return;
        }

        if (!TryComp<MapGridComponent>(xform.GridUid, out var grid))
            return;

        var standing = new List<EntityUid>();
        var anchored = _maps.GetAnchoredEntitiesEnumerator(xform.GridUid.Value, grid, _maps.CoordinatesToTile(xform.GridUid.Value, grid, xform.Coordinates));
        while (anchored.MoveNext(out var uid))
        {
            standing.Add(uid.Value);
        }

        foreach (var uid in standing)
        {
            MeltOne(uid);
        }

        return;

        void MeltOne(EntityUid uid)
        {
            if (TryComp<ST14BreakableWallComponent>(uid, out var wall))
                uid = wall.Whole ?? uid;
            else if (!HasComp<ST14EnergyPylonComponent>(uid))
                return;

            if (TerminatingOrDeleted(uid) || _melted.TryGetValue(uid, out var next) && now < next)
                return;

            // a tick early, or the same pool would miss its own next time
            _melted[uid] = now + BurnInterval - Tick;
            _damage.TryChangeDamage(uid, pool.Comp.Melt, ignoreResistances: true, origin: owner);
        }
    }}
