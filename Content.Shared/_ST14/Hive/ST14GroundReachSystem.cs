using System.Numerics;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._ST14.Hive;

/// <summary>
/// How far something gets that keeps to the ground: the breath of the spitter and the spikes of the shard. The walls and closed
/// gates of the engineers, big rocks and the rock of the caves stop it. The clients show it with this before the server does it
/// </summary>
public sealed partial class ST14GroundReachSystem : EntitySystem
{
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private ST14ArcSystem _arcs = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    /// The rock faces of the mountains have only the second one of these
    /// </summary>
    private const int Walls = (int) (CollisionGroup.Impassable | CollisionGroup.HighImpassable);

    /// <summary>
    /// How far apart the ground on the way is looked at, in tiles
    /// </summary>
    private const float Step = 0.2f;

    /// <param name="way">Its direction, of length one</param>
    /// <param name="underground">It runs in the ground itself, so where there is none, over a pit, it ends too</param>
    public float GetReach(EntityUid map, Vector2 start, Vector2 way, float range, bool underground = false)
    {
        if (range <= 0f || !_mapQuery.TryComp(map, out var mapComp))
            return 0f;

        var reach = range;
        foreach (var hit in _physics.IntersectRayWithPredicate(mapComp.MapId, new CollisionRay(start, way, Walls), range, uid => !IsWall(uid), false))
        {
            reach = MathF.Min(reach, hit.Distance);
        }

        // the rock between the caves is a kind of floor and no body
        var last = 0f;
        for (var at = MathF.Min(Step, reach); ; at = MathF.Min(at + Step, reach))
        {
            var here = start + way * at;
            if (_arcs.IsSolid(map, here) || underground && (!_zLevels.HasFloor(map, here) || _arcs.IsPit(map, here)))
                return last;

            last = at;
            if (at >= reach)
                return reach;
        }
    }

    /// <summary>
    /// Whether nothing stands between two points of a level
    /// </summary>
    public bool IsOpen(EntityUid map, Vector2 from, Vector2 to)
    {
        var way = to - from;
        var length = way.Length();
        return length < 0.05f || GetReach(map, from, way / length, length) >= length - 0.05f;
    }

    /// <summary>
    /// The most the way of the spikes can be bent, see <see cref="ST14SpikesWay"/>
    /// </summary>
    public static float GetMostBend(ST14GroundSpikesComponent spikes)
    {
        return MathHelper.DegreesToRadians(spikes.MostTurn) / spikes.Range;
    }

    /// <summary>
    /// The first spikes, before they have run anywhere. Null when there is no room for them
    /// </summary>
    /// <param name="side">Which way they begin</param>
    public ST14SpikesWay? StartSpikes(EntityUid map, Vector2 from, Angle side, float bend, ST14GroundSpikesComponent spikes)
    {
        var most = GetMostBend(spikes);
        var way = new ST14SpikesWay(from, side, from, side, Math.Clamp(bend, -most, most), spikes.Range);
        way = RunSpikes(map, way, spikes.Start);
        return way.Left > 0f ? way : null;
    }

    /// <summary>
    /// The spikes run on for so many tiles. They end when nothing is left of their way or something is in it
    /// </summary>
    public ST14SpikesWay RunSpikes(EntityUid map, ST14SpikesWay way, float distance)
    {
        var step = MathF.Min(distance, way.Left);
        // the straight line from one point of a circle to the next goes halfway between the sides there
        var line = new Angle(way.Side.Theta + way.Bend * step / 2f).ToWorldVec();
        var reach = GetReach(map, way.Head, line, step, true);
        return way with
        {
            Head = way.Head + line * reach,
            Side = new Angle(way.Side.Theta + way.Bend * step),
            Left = reach < step - 0.001f ? 0f : way.Left - step,
        };
    }

    private bool IsWall(EntityUid uid)
    {
        return _physicsQuery.TryComp(uid, out var body) && body.BodyType == BodyType.Static && !_mobQuery.HasComp(uid);
    }
}
