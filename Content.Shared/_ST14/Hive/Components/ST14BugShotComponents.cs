using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// A bug that shoots with its own body: every shot of its gun is paid out of its <see cref="ST14BugReserveComponent"/>
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ST14ReserveAmmoProviderComponent : AmmoProviderComponent
{
    [DataField(required: true)]
    public EntProtoId Proto;

    [DataField]
    public float Cost = 1f;
}

/// <summary>
/// The plain shot of a bug has a button of its own. While it is on the left button of the mouse shoots, as long as it is held.
/// The button of the combat mode is for the claws, as with every other bug. Only one of the two is on at a time
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ST14BugShooterComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool On;

    [DataField(required: true)]
    public EntProtoId Action;

    [DataField, AutoNetworkedField]
    public EntityUid? ActionEntity;
}

/// <summary>
/// Spit or a shard on its way: it flies past everybody of the hive
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ST14HiveShotComponent : Component;

/// <summary>
/// A shard in flight: the client gives it one of the three drawn ones
/// </summary>
[RegisterComponent]
public sealed partial class ST14ShardLookComponent : Component;

/// <summary>
/// On an action its player aims at a place or at somebody: the client shows where it goes and picks the target on every
/// level that is in sight
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ST14BugAimComponent : Component
{
    [DataField]
    public ST14BugAim Kind;
}

/// <summary>
/// Something lies higher than the floor of its level, on top of a wall: it is drawn so much further up
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ST14LiftComponent : Component
{
    /// <summary>
    /// In levels
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Height;
}

public enum ST14BugAim : byte
{
    /// <summary>
    /// Straight at somebody, on any level
    /// </summary>
    Shot,

    /// <summary>
    /// A glob of acid in an arc
    /// </summary>
    Acid,

    /// <summary>
    /// Shards in an arc
    /// </summary>
    Shards,

    /// <summary>
    /// The cone the breath fills
    /// </summary>
    Breath,

    /// <summary>
    /// Spikes that run over the ground
    /// </summary>
    Spikes,
}
