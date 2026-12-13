using System.Linq;
using System.Numerics;
using Content.Server.Destructible;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Gatherable.Components;
using Content.Shared.Physics;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// Keeps the walking grids of the swarm up to date and finds the ways over them. The whole grid is read once, after that
/// only what is built, broken or moved
/// </summary>
public sealed partial class ST14HiveNavSystem : EntitySystem
{
    /// <summary>
    /// Corners in one side of a cell of the rough search
    /// </summary>
    private const int Coarse = 4;

    /// <summary>
    /// Tougher than this is as good as rock
    /// </summary>
    private const float MaxHealth = 4000f;

    [Dependency] private DestructibleSystem _destructible = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<OccluderComponent> _occluderQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private readonly Dictionary<EntityUid, ST14HiveNavGrid> _grids = new();
    private readonly Dictionary<EntityUid, Occupant> _occupants = new();
    private readonly HashSet<EntityUid> _dirty = new();
    private readonly HashSet<EntityUid> _found = new();

    /// <summary>
    /// What a solid thing takes up on its grid
    /// </summary>
    private sealed record Occupant(EntityUid Grid, List<Vector2i> Tiles, ST14HiveNavTile Flags, float Toughness);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CollisionChangeEvent>(OnCollisionChange);
        SubscribeLocalEvent<CollisionLayerChangeEvent>(OnLayerChange);
        SubscribeLocalEvent<PhysicsBodyTypeChangedEvent>(OnBodyType);
        SubscribeLocalEvent<AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
        SubscribeLocalEvent<GridRemovalEvent>(OnGridRemoved);
    }

    #region Keeping up

    private void OnCollisionChange(ref CollisionChangeEvent ev)
    {
        if (_grids.Count > 0 && (ev.Body.BodyType == BodyType.Static || _occupants.ContainsKey(ev.BodyUid)))
            _dirty.Add(ev.BodyUid);
    }

    private void OnLayerChange(ref CollisionLayerChangeEvent ev)
    {
        if (_grids.Count > 0 && (ev.Body.Comp.BodyType == BodyType.Static || _occupants.ContainsKey(ev.Body)))
            _dirty.Add(ev.Body);
    }

    private void OnBodyType(ref PhysicsBodyTypeChangedEvent ev)
    {
        if (_grids.Count > 0 && (ev.New == BodyType.Static || ev.Old == BodyType.Static))
            _dirty.Add(ev.Entity);
    }

    private void OnAnchorChanged(ref AnchorStateChangedEvent ev)
    {
        if (_grids.Count > 0)
            _dirty.Add(ev.Entity);
    }

    private void OnTileChanged(ref TileChangedEvent ev)
    {
        if (!_grids.TryGetValue(ev.Entity, out var nav))
            return;

        foreach (var change in ev.Changes)
        {
            // somebody built past the margin: the grid is read anew when it is next asked for
            if (!nav.Contains(change.GridIndices))
            {
                Forget(ev.Entity);
                return;
            }

            nav.SetFloor(change.GridIndices, !change.NewTile.IsEmpty);
        }
    }

    private void OnGridRemoved(GridRemovalEvent ev)
    {
        Forget(ev.EntityUid);
    }

    private void Forget(EntityUid grid)
    {
        if (!_grids.Remove(grid))
            return;

        foreach (var uid in _occupants.Where(o => o.Value.Grid == grid).Select(o => o.Key).ToList())
        {
            _occupants.Remove(uid);
        }
    }

    public void Clear()
    {
        _grids.Clear();
        _occupants.Clear();
        _dirty.Clear();
    }

    private void Flush()
    {
        if (_dirty.Count == 0)
            return;

        foreach (var uid in _dirty)
        {
            Release(uid);
            if (!TerminatingOrDeleted(uid) && TryComp(uid, out TransformComponent? xform) &&
                _grids.TryGetValue(xform.ParentUid, out var nav))
            {
                Take(nav, uid, xform);
            }
        }

        _dirty.Clear();
    }

    /// <summary>
    /// Reads a small area again, for whatever changed without saying so
    /// </summary>
    public void Refresh(EntityUid grid, Vector2 local, float range)
    {
        if (!_grids.ContainsKey(grid))
            return;

        _found.Clear();
        _lookup.GetLocalEntitiesIntersecting(grid, new Box2(local - new Vector2(range), local + new Vector2(range)), _found);
        foreach (var uid in _found)
        {
            if (_occupants.ContainsKey(uid) || _physicsQuery.TryComp(uid, out var body) && body.BodyType == BodyType.Static)
                _dirty.Add(uid);
        }
    }

    private void Release(EntityUid uid)
    {
        if (!_occupants.Remove(uid, out var old) || !_grids.TryGetValue(old.Grid, out var nav))
            return;

        foreach (var tile in old.Tiles)
        {
            nav.Occupy(tile, old.Flags, old.Toughness, false);
        }
    }

    private void Take(ST14HiveNavGrid nav, EntityUid uid, TransformComponent xform)
    {
        // a living barricade stands for seconds and is made of the swarm itself
        if (!_physicsQuery.TryComp(uid, out var body) || body.BodyType != BodyType.Static || !body.CanCollide ||
            !_fixturesQuery.TryComp(uid, out var fixtures) || HasComp<ST14BarricadeShieldComponent>(uid))
            return;

        var local = new Transform(xform.LocalPosition, xform.LocalRotation);
        Box2? bounds = null;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard ||
                (fixture.CollisionLayer & (int) CollisionGroup.MobMask) == 0 &&
                (fixture.CollisionMask & (int) CollisionGroup.MobLayer) == 0)
                continue;

            for (var i = 0; i < fixture.Shape.ChildCount; i++)
            {
                var box = fixture.Shape.ComputeAABB(local, i);
                bounds = bounds?.Union(box) ?? box;
            }
        }

        var flags = _occluderQuery.TryComp(uid, out var occluder) && occluder.Enabled ? ST14HiveNavTile.Opaque : ST14HiveNavTile.None;
        var tiles = new List<Vector2i>();
        var toughness = 0f;
        if (bounds is { } solid)
        {
            // a hair over the edge of a tile does not take the tile
            var shrink = MathF.Min(0.08f, MathF.Min(solid.Width, solid.Height) / 2f);
            var min = ST14HiveNavGrid.TileOf(solid.BottomLeft + new Vector2(shrink));
            var max = ST14HiveNavGrid.TileOf(solid.TopRight - new Vector2(shrink + 0.001f));
            for (var y = min.Y; y <= Math.Max(min.Y, max.Y); y++)
            {
                for (var x = min.X; x <= Math.Max(min.X, max.X); x++)
                {
                    tiles.Add(new Vector2i(x, y));
                }
            }

            if (Toughness(uid) is { } price)
            {
                flags |= ST14HiveNavTile.Breakable;
                toughness = price;
            }
            else
            {
                flags |= ST14HiveNavTile.Blocked;
            }
        }
        else if (flags != ST14HiveNavTile.None)
        {
            tiles.Add(ST14HiveNavGrid.TileOf(xform.LocalPosition));
        }
        else
        {
            return;
        }

        foreach (var tile in tiles)
        {
            nav.Occupy(tile, flags, toughness, true);
        }

        _occupants[uid] = new Occupant(nav.Grid, tiles, flags, toughness);
    }

    /// <summary>
    /// How many tiles of walking bringing this down is worth, null when claws do nothing to it: rock, the storm, the
    /// queens of the hive itself
    /// </summary>
    private float? Toughness(EntityUid uid)
    {
        if (HasComp<ST14HiveQueenComponent>(uid) || HasComp<GatherableComponent>(uid) || !HasComp<DamageableComponent>(uid) ||
            !HasComp<DestructibleComponent>(uid))
            return null;

        // a door is pried open quicker than a wall comes down
        if (HasComp<DoorComponent>(uid))
            return 8f;

        var health = _destructible.DestroyedAt(uid).Float();
        return health > MaxHealth ? null : Math.Clamp(health / 12f, 4f, 60f);
    }

    /// <summary>
    /// Whether the swarm can break this
    /// </summary>
    public bool IsBreakable(EntityUid uid)
    {
        return Toughness(uid) != null;
    }

    #endregion

    /// <summary>
    /// The walking grid of a map grid, read in full the first time
    /// </summary>
    public ST14HiveNavGrid? GetNav(EntityUid gridUid)
    {
        if (_grids.TryGetValue(gridUid, out var nav))
        {
            Flush();
            return nav;
        }

        if (!TryComp<MapGridComponent>(gridUid, out var grid))
            return null;

        // counted from the tiles: a map that is its own grid has no bounds
        var min = new Vector2i(int.MaxValue, int.MaxValue);
        var max = new Vector2i(int.MinValue, int.MinValue);
        var tiles = _map.GetAllTiles(gridUid, grid).Select(t => t.GridIndices).ToList();
        if (tiles.Count == 0)
            return null;

        foreach (var tile in tiles)
        {
            min = Vector2i.ComponentMin(min, tile);
            max = Vector2i.ComponentMax(max, tile);
        }

        const int margin = 4;
        nav = new ST14HiveNavGrid(gridUid, min - new Vector2i(margin, margin), max.X - min.X + 1 + margin * 2, max.Y - min.Y + 1 + margin * 2);
        foreach (var tile in tiles)
        {
            nav.SetFloor(tile, true);
        }

        var children = Transform(gridUid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (TryComp(child, out TransformComponent? xform))
                Take(nav, child, xform);
        }

        // what waited for the other grids is put in order as usual, this one has just been read
        _grids[gridUid] = nav;
        return nav;
    }

    #region Ways

    /// <summary>
    /// A field that leads a pack to a goal over the whole grid. A rough A* over cells of four tiles finds the corridor
    /// first, the fine field is laid only inside it; with no rough way the whole grid is searched
    /// </summary>
    /// <param name="nav">The walking grid</param>
    /// <param name="start">Where the pack is, the corridor starts here</param>
    /// <param name="goals">Corners to come to, any of them will do</param>
    /// <param name="danger">Extra cost of a place of the grid</param>
    public ST14HiveFlowField? BuildField(ST14HiveNavGrid nav, Vector2 start, List<int> goals, Func<Vector2, float>? danger = null)
    {
        if (goals.Count == 0)
            return null;

        Func<int, float>? cost = danger == null ? null : node => danger(nav.PositionOf(node));
        if (Corridor(nav, start, goals, danger) is { } corridor)
        {
            var field = ST14HiveFlowField.Build(nav, goals, -1, node => corridor.Contains(CellOf(nav, node)), cost);
            if (!float.IsPositiveInfinity(field.DistanceFrom(start)))
                return field;
        }

        return ST14HiveFlowField.Build(nav, goals, -1, danger: cost);
    }

    private static int CellOf(ST14HiveNavGrid nav, int node)
    {
        var across = nav.Stride / Coarse + 1;
        return node / nav.Stride / Coarse * across + node % nav.Stride / Coarse;
    }

    /// <summary>
    /// A* over the cells, widened by a cell on every side. Null when the cells do not connect
    /// </summary>
    private static HashSet<int>? Corridor(ST14HiveNavGrid nav, Vector2 start, List<int> goals, Func<Vector2, float>? danger)
    {
        var across = nav.Stride / Coarse + 1;
        var down = nav.Height / Coarse + 1;
        var first = nav.NearestFree(start, 4);
        if (first < 0)
            return null;

        var from = CellOf(nav, first);
        var ends = goals.Select(goal => CellOf(nav, goal)).ToHashSet();
        var target = nav.PositionOf(goals[goals.Count / 2]);

        var cost = new Dictionary<int, float> { [from] = 0f };
        var came = new Dictionary<int, int>();
        var prices = new Dictionary<int, float>();
        var queue = new PriorityQueue<int, float>();
        queue.Enqueue(from, 0f);

        var end = -1;
        while (queue.TryDequeue(out var cell, out _))
        {
            if (ends.Contains(cell))
            {
                end = cell;
                break;
            }

            var x = cell % across;
            var y = cell / across;
            for (var i = 0; i < 4; i++)
            {
                var nx = x + (i == 0 ? 1 : i == 1 ? -1 : 0);
                var ny = y + (i == 2 ? 1 : i == 3 ? -1 : 0);
                if (nx < 0 || ny < 0 || nx >= across || ny >= down)
                    continue;

                var next = ny * across + nx;
                if (!prices.TryGetValue(next, out var price))
                    prices[next] = price = CellCost(nav, nx, ny, danger);

                if (price < 0f)
                    continue;

                var total = cost[cell] + price;
                if (cost.TryGetValue(next, out var known) && known <= total)
                    continue;

                cost[next] = total;
                came[next] = cell;

                // with many ends there is no one place to aim at, so it spreads evenly
                var middle = new Vector2((nx + 0.5f) * Coarse + nav.Origin.X, (ny + 0.5f) * Coarse + nav.Origin.Y);
                queue.Enqueue(next, total + (ends.Count > 4 ? 0f : (target - middle).Length()));
            }
        }

        if (end < 0)
            return null;

        var corridor = new HashSet<int>();
        for (var cell = end;; cell = came[cell])
        {
            var x = cell % across;
            var y = cell / across;
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (x + dx >= 0 && y + dy >= 0 && x + dx < across && y + dy < down)
                        corridor.Add((y + dy) * across + x + dx);
                }
            }

            if (cell == from)
                break;
        }

        return corridor;
    }

    private static float CellCost(ST14HiveNavGrid nav, int cellX, int cellY, Func<Vector2, float>? danger)
    {
        var free = 0;
        var total = 0f;
        for (var y = 0; y < Coarse; y++)
        {
            for (var x = 0; x < Coarse; x++)
            {
                var cost = nav.CostOf(nav.Node(cellX * Coarse + x, cellY * Coarse + y));
                if (cost < 0f)
                    continue;

                free++;
                total += cost;
            }
        }

        if (free == 0)
            return -1f;

        // the fewer free corners the harder it is to get through
        var price = total / free * Coarse * (2f - free / (float) (Coarse * Coarse));
        if (danger != null)
            price += danger(new Vector2((cellX + 0.5f) * Coarse + nav.Origin.X, (cellY + 0.5f) * Coarse + nav.Origin.Y)) * Coarse;

        return price;
    }

    #endregion
}
