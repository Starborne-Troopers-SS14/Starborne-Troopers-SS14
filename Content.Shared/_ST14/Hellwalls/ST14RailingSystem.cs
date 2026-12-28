using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Robust.Shared.Physics.Events;

namespace Content.Shared._ST14.Hellwalls;

/// <summary>
/// A railing keeps those who stand on a wall from stepping off it. It does not hold somebody the wall has just broken
/// down under: the railing that closes the gap appears right where they are and would throw them aside
/// </summary>
public sealed partial class ST14RailingSystem : EntitySystem
{
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;
    [Dependency] private EntityQuery<ST14ZPhysicsComponent> _zPhysQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14RailingComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnPreventCollide(Entity<ST14RailingComponent> ent, ref PreventCollideEvent args)
    {
        if (_zPhysQuery.TryComp(args.OtherEntity, out var body) && _zLevels.StandsOverNothing((args.OtherEntity, body)))
            args.Cancelled = true;
    }
}
