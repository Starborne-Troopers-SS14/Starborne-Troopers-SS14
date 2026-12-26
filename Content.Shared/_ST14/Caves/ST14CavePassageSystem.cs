using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Ghost.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Shared._ST14.Caves;

/// <summary>
/// Takes whoever walks through the mouth of a cave to the level it leads to: troopers, bugs, and whatever is dragged or
/// thrown in. The client moves its own player at once, so there is no wait for the server at the mouth
/// </summary>
public sealed partial class ST14CavePassageSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private readonly HashSet<EntityUid> _near = new();
    private readonly List<(EntityUid Body, int Levels)> _passing = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _passing.Clear();
        var query = EntityQueryEnumerator<ST14CavePassageComponent, TransformComponent>();
        while (query.MoveNext(out _, out var passage, out var xform))
        {
            var area = passage.Area.Translated(_transform.GetWorldPosition(xform));
            if (_net.IsClient)
            {
                if (_player.LocalEntity is { } own && Passes(own, xform.MapUid, area))
                    _passing.Add((own, passage.Levels));

                continue;
            }

            _near.Clear();
            _lookup.GetEntitiesIntersecting(xform.MapID, area, _near, LookupFlags.Dynamic);
            foreach (var body in _near)
            {
                if (Passes(body, xform.MapUid, area))
                    _passing.Add((body, passage.Levels));
            }
        }

        foreach (var (body, levels) in _passing)
        {
            if (!_zLevels.TryMove(body, levels))
                continue;

            var ev = new ST14CavePassedEvent(levels);
            RaiseLocalEvent(body, ref ev, true);
        }
    }

    /// <summary>
    /// Whether something with a body of its own has its middle in the area. Ghosts go up and down as they like, and what
    /// somebody carries comes along with them
    /// </summary>
    private bool Passes(EntityUid uid, EntityUid? map, Box2 area)
    {
        var xform = Transform(uid);
        return xform.MapUid == map &&
               !xform.Anchored &&
               (xform.ParentUid == xform.GridUid || xform.ParentUid == xform.MapUid) &&
               area.Contains(_transform.GetWorldPosition(xform)) &&
               _physicsQuery.TryComp(uid, out var physics) && physics.BodyType != BodyType.Static &&
               !_ghostQuery.HasComp(uid);
    }
}
