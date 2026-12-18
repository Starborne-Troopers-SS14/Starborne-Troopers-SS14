using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._ST14.ZLevelShooting;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ST14ZProjectileComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Target;

    /// <summary>
    /// The wall on the level of the target that stops the bullet before it gets there
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Wall;

    [DataField, AutoNetworkedField]
    public Vector2 Origin;

    [DataField, AutoNetworkedField]
    public float Distance;

    [DataField, AutoNetworkedField]
    public float From;

    [DataField, AutoNetworkedField]
    public float To;
}
