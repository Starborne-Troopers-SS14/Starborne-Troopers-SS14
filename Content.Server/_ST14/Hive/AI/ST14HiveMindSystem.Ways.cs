using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors;
using Content.Shared._ST14.Sectors;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The ways of the swarm. A flow field is built once for a goal and serves everybody who goes there; a tick builds only a
/// few of them, whoever is late walks on by the old one
/// </summary>
public sealed partial class ST14HiveMindSystem
{
    /// <summary>
    /// Half of the side of a field for a chase
    /// </summary>
    private const int ChaseRadius = 22;

    private static readonly TimeSpan FieldMemory = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan FieldAge = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FieldRepair = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ChaseRepair = TimeSpan.FromSeconds(1.5);

    private readonly Dictionary<(EntityUid Grid, int Goal, int Kind), CachedField> _fields = new();
    private int _fieldsBuilt;

    /// <summary>
    /// Fields built since the server started, for the measurements
    /// </summary>
    public int FieldsBuilt { get; private set; }

    private sealed class CachedField
    {
        public ST14HiveFlowField? Field;
        public TimeSpan Built;
        public TimeSpan Used;

        /// <summary>
        /// The corridor left somebody out, so the next one covers the whole grid
        /// </summary>
        public bool Wide;

        /// <summary>
        /// The field at hand covers the whole grid already. Lags behind Wide when the tick had no time left to build it
        /// </summary>
        public bool BuiltWide;
    }

    private void DropOldFields(TimeSpan now)
    {
        foreach (var (key, cached) in _fields.ToList())
        {
            if (now - cached.Used > FieldMemory)
                _fields.Remove(key);
        }
    }

    /// <summary>
    /// The field to a place on the ground the bug is on. The caution makes it go round the guns
    /// </summary>
    private ST14HiveFlowField? FieldTo(ST14HiveBugMindComponent bug, Vector2 goal, float caution, TimeSpan now)
    {
        if (bug.Area is not { } area || _nav.GetNav(area.Grid) is not { } nav)
            return null;

        var node = nav.NearestFree(goal, 8);
        if (node < 0)
            return null;

        var key = (area.Grid, node, 1 + (int) MathF.Round(caution * 10f));
        return Cached(key, nav, bug.Position, now, wide =>
        {
            var goals = new List<int> { node };
            Func<Vector2, float>? danger = caution <= 0f || area.Influence == null ? null : position => FirepowerAt(area, position) * caution;
            return wide
                ? ST14HiveFlowField.Build(nav, goals, -1, danger: danger == null ? null : n => danger(nav.PositionOf(n)))
                : _nav.BuildField(nav, bug.Position, goals, danger);
        });
    }

    /// <summary>
    /// The field round a target near by. Small, so it can follow a target that runs
    /// </summary>
    private ST14HiveFlowField? ChaseField(ST14HiveBugMindComponent bug, Vector2 goal, TimeSpan now)
    {
        if (bug.Area is not { } area || _nav.GetNav(area.Grid) is not { } nav)
            return null;

        // every second corner, so a target shifting its feet does not need a new field
        var node = nav.NearestFree(new Vector2(MathF.Round(goal.X / 2f) * 2f, MathF.Round(goal.Y / 2f) * 2f), 4);
        if (node < 0)
            return null;

        return Cached((area.Grid, node, 0), nav, null, now, _ => ST14HiveFlowField.Build(nav, new List<int> { node }, ChaseRadius));
    }

    /// <summary>
    /// The field to the edge of the sector that leads into the next one
    /// </summary>
    private ST14HiveFlowField? EdgeField(ST14HiveBugMindComponent bug, int edge, TimeSpan now)
    {
        if (bug.Area is not { } area || _nav.GetNav(area.Grid) is not { } nav)
            return null;

        return Cached((area.Grid, -1 - edge, 1), nav, bug.Position, now, wide =>
        {
            var goals = EdgeNodes(nav, edge);
            return wide ? ST14HiveFlowField.Build(nav, goals, -1) : _nav.BuildField(nav, bug.Position, goals);
        });
    }

    /// <summary>
    /// The corners right before the storm along an edge
    /// </summary>
    private static List<int> EdgeNodes(ST14HiveNavGrid nav, int edge)
    {
        var goals = new List<int>();
        var normal = ST14SectorGeometry.EdgeNormal(edge);
        var along = new Vector2(-normal.Y, normal.X);
        const float line = ST14SectorGeometry.Apothem - ST14SectorTemplateCommand.StormDepth - 1f;
        for (var i = -38; i <= 38; i++)
        {
            var node = nav.NodeAt(ST14SectorGeometry.Center + normal * line + along * i);
            if (nav.CostOf(node) is > 0f and < 3f && !goals.Contains(node))
                goals.Add(node);
        }

        return goals;
    }

    private ST14HiveFlowField? Cached(
        (EntityUid, int, int) key,
        ST14HiveNavGrid nav,
        Vector2? start,
        TimeSpan now,
        Func<bool, ST14HiveFlowField?> build)
    {
        if (!_fields.TryGetValue(key, out var cached))
            _fields[key] = cached = new CachedField { Built = -FieldAge };

        cached.Used = now;
        var age = now - cached.Built;
        var stale = cached.Field == null || cached.Field.Nav != nav || age > FieldAge && key.Item3 != 0 ||
                    cached.Field.Version != nav.Version && age > (key.Item3 == 0 ? ChaseRepair : FieldRepair);

        // a corridor was laid from where the first bug stood, this one comes from elsewhere
        if (!stale && !cached.BuiltWide && start is { } from && float.IsPositiveInfinity(cached.Field!.DistanceFrom(from)))
        {
            cached.Wide = true;
            stale = true;
        }

        // a field over the whole sector is the work of a tick of its own
        var chase = key.Item3 == 0;
        if (!stale || (chase ? _fieldsBuilt >= Mind.FieldsPerTick : _fieldsBuilt > 0))
            return cached.Field?.Nav == nav ? cached.Field : null;

        _fieldsBuilt += chase ? 1 : Mind.FieldsPerTick;
        FieldsBuilt++;
        cached.Field = build(cached.Wide);
        cached.BuiltWide = cached.Wide;
        cached.Built = now;
        return cached.Field;
    }

    /// <summary>
    /// The next step towards a place, in this sector or another one. False when there is nowhere to go or no way yet
    /// </summary>
    private bool TryRoute(ST14HiveBugMindComponent bug, ST14HiveArea area, Vector2 goal, float caution, TimeSpan now, out Vector2 next)
    {
        next = bug.Position;
        if (bug.Area is not { } here)
            return false;

        if (here == area)
        {
            if (FieldTo(bug, goal, caution, now) is not { } field)
                return false;

            bug.LastField = field;
            return field.TryNext(bug.Position, out next);
        }

        if (!NextSector(here, area, out var edge, out _))
            return false;

        // at the storm: wade into it, the crossing takes the bug over
        var normal = ST14SectorGeometry.EdgeNormal(edge);
        if (Vector2.Dot(bug.Position - ST14SectorGeometry.Center, normal) >= ST14SectorGeometry.Apothem - ST14SectorTemplateCommand.StormDepth - 1.8f)
        {
            next = bug.Position + normal * 3f;
            return true;
        }

        if (EdgeField(bug, edge, now) is not { } way)
            return false;

        bug.LastField = way;
        return way.TryNext(bug.Position, out next);
    }
}
