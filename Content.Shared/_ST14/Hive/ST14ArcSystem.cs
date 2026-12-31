using System.Numerics;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.Terrain;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Hive;

/// <summary>
/// Where the things the bugs throw high up come down. The client shows the place with it before the throw and the server
/// throws by it, so both come to the same. In the open they fly over walls and rocks and fall on whatever is on top: the
/// walkway of a wall or the ground. In a cave there is a ceiling over the rock, so nothing gets past the rock there
/// </summary>
public sealed partial class ST14ArcSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private EntityQuery<ST14MountainComponent> _mountainQuery = default!;
    [Dependency] private EntityQuery<ST14PitComponent> _pitQuery = default!;
    [Dependency] private EntityQuery<ST14ZPhysicsComponent> _zPhysQuery = default!;

    /// <summary>
    /// The floor under solid rock, see <c>ST14CaveSystem</c>
    /// </summary>
    private static readonly ProtoId<ContentTileDefinition> SolidRock = "ST14FloorCaveRock";

    /// <summary>
    /// How far apart the way is looked at for rock, and how far before it things come down, in tiles
    /// </summary>
    private const float Step = 0.2f;

    /// <summary>
    /// Somebody this far over or under a place, in levels, is not there
    /// </summary>
    private const float SameHeight = 0.6f;

    private readonly HashSet<EntityUid> _found = new();

    /// <summary>
    /// A throw at a point, as seen from above. Further than its range it goes for the end of that way
    /// </summary>
    public ST14Throw Aim(EntityUid bug, Vector2 point, float range)
    {
        var xform = Transform(bug);
        if (xform.MapUid is not { } map)
            return default;

        var start = _transform.GetWorldPosition(xform);
        var way = point - start;
        if (way.Length() > range)
            point = start + way.Normalized() * range;

        var open = _zLevels.GetOpenLevelsAbove(map, start);
        var height = _zPhysQuery.TryComp(bug, out var zPhys) ? zPhys.LocalPosition : 0f;
        var aim = new ST14Throw(map, start, height, open, point, default, false);

        if (Reach(aim, point) is var end && end != point)
            return aim with { End = end };

        if (!_zLevels.TryGetLanding(map, open, point, out var landing) || IsRock(landing, point))
            return aim;

        return aim with { Landing = landing, Lands = true };
    }

    /// <summary>
    /// How far on the way to the point something thrown gets: under a ceiling the rock stops it
    /// </summary>
    public Vector2 Reach(ST14Throw from, Vector2 point)
    {
        if (from.Open > 0)
            return point;

        var way = point - from.Start;
        var length = way.Length();
        var last = from.Start;
        for (var at = Step; at < length; at += Step)
        {
            var here = from.Start + way * (at / length);
            if (IsSolid(from.Map, here))
                return last;

            last = here;
        }

        return IsSolid(from.Map, point) ? last : point;
    }

    /// <summary>
    /// The tiles of a pool two tiles across round the point: where each lies, and the quarter of the pool it is. A tile of
    /// it may fall on top of a wall and the next one beside its foot. There is none in rock or over a pit
    /// </summary>
    public void GetPool(ST14Throw from, Vector2 point, List<ST14PoolTile> pool)
    {
        pool.Clear();
        if (!_zLevels.TryGetLanding(from.Map, from.Open, point, out var middle))
            return;

        // by the tiles of the ground there, which may be turned: the deck of a ship
        var gridUid = middle.Holder is { } holder ? Transform(holder).GridUid : middle.Tile.GridUid;
        if (!TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        var local = _maps.WorldToLocal(gridUid.Value, grid, point);
        var corner = new Vector2(MathF.Floor(local.X + 0.5f), MathF.Floor(local.Y + 0.5f));
        for (var x = 0; x <= 1; x++)
        for (var y = 0; y <= 1; y++)
        {
            var center = _maps.LocalToWorld(gridUid.Value, grid, corner + new Vector2(x - 0.5f, y - 0.5f));
            if (Reach(from, center) != center ||
                !_zLevels.TryGetLanding(from.Map, from.Open, center, out var landing) ||
                IsRock(landing, center) ||
                IsHole(landing, center))
                continue;

            pool.Add(new ST14PoolTile(landing, center, new Vector2i(x, y)));
        }
    }

    /// <summary>
    /// Whether a body on the level of the landing is at the height of it: on top of the wall and not behind it
    /// </summary>
    public bool IsAt(EntityUid uid, float height)
    {
        return MathF.Abs((_zPhysQuery.TryComp(uid, out var zPhys) ? zPhys.LocalPosition : 0f) - height) < SameHeight;
    }

    /// <summary>
    /// The rock between the caves
    /// </summary>
    public bool IsSolid(EntityUid map, Vector2 point)
    {
        return _maps.TryFindGridAt(map, point, out var gridUid, out var grid) &&
               _maps.TryGetTileRef(gridUid, grid, point, out var tile) &&
               _tiles[tile.Tile.TypeId].ID == SolidRock;
    }

    /// <summary>
    /// The face of a mountain, or the rock between the caves
    /// </summary>
    private bool IsRock(ST14Landing landing, Vector2 point)
    {
        return landing.Holder == null && (IsSolid(landing.Map, point) || Covers(landing.Map, point, _mountainQuery));
    }

    private bool IsHole(ST14Landing landing, Vector2 point)
    {
        return landing.Holder == null && IsPit(landing.Map, point);
    }

    public bool IsPit(EntityUid map, Vector2 point)
    {
        return Covers(map, point, _pitQuery);
    }

    private bool Covers<T>(EntityUid map, Vector2 point, EntityQuery<T> query) where T : IComponent
    {
        _found.Clear();
        // not by the middles of things: a rock is much wider than a tile
        _lookup.GetEntitiesIntersecting(Transform(map).MapID, Box2.CenteredAround(point, new Vector2(0.4f)), _found, LookupFlags.Static | LookupFlags.Sensors);
        foreach (var uid in _found)
        {
            if (query.HasComp(uid))
                return true;
        }

        return false;
    }
}

/// <summary>
/// A throw from one place at another
/// </summary>
/// <param name="Map">The level it is thrown from</param>
/// <param name="Height">How high over the floor of that level the thrower stands, in levels</param>
/// <param name="Open">How many levels of open air there are over the thrower</param>
/// <param name="End">Where it is aimed at, or where the rock stops it</param>
/// <param name="Landing">What it comes down on</param>
/// <param name="Lands">False when it cannot get there: there is rock in the way or at the place itself</param>
public readonly record struct ST14Throw(EntityUid Map, Vector2 Start, float Height, int Open, Vector2 End, ST14Landing Landing, bool Lands);

/// <param name="Center">The middle of the tile</param>
/// <param name="Quarter">Which quarter of the pool it is: 0 for the left and the lower half, 1 for the right and the upper</param>
public readonly record struct ST14PoolTile(ST14Landing Landing, Vector2 Center, Vector2i Quarter);

/// <summary>
/// How something thrown high up flies
/// </summary>
[DataDefinition]
public sealed partial class ST14ArcFlight
{
    /// <summary>
    /// How long it is in the air: this long, and some more for every tile of the way
    /// </summary>
    [DataField]
    public TimeSpan Time = TimeSpan.FromSeconds(0.7);

    [DataField]
    public TimeSpan TimePerTile = TimeSpan.FromSeconds(0.06);

    /// <summary>
    /// How high the middle of its way is, in tiles on the screen, and how much higher for every tile of the way
    /// </summary>
    [DataField]
    public float Rise = 1f;

    [DataField]
    public float RisePerTile = 0.22f;

    public TimeSpan GetTime(float distance)
    {
        return Time + TimePerTile * distance;
    }

    public float GetRise(float distance)
    {
        return Rise + RisePerTile * distance;
    }
}

/// <summary>
/// Something is thrown high up: every client in sight draws it flying. What it does when it comes down is up to the server
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14ArcShotsEvent : EntityEventArgs
{
    public ST14ArcLook Look;
    public NetEntity Map;
    public Vector2 Start;
    public float Height;
    public List<ST14ArcShot> Shots = new();
}

[Serializable, NetSerializable]
public readonly record struct ST14ArcShot(NetEntity Map, Vector2 End, float Height, float Rise, TimeSpan Delay, TimeSpan Time);

[Serializable, NetSerializable]
public enum ST14ArcLook : byte
{
    Acid,
    Shard,
}
