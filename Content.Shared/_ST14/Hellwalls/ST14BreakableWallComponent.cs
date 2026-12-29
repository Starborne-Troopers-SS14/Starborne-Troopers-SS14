using Robust.Shared.GameStates;

namespace Content.Shared._ST14.Hellwalls;

/// <summary>
/// A wall, stairs or a gate of the engineers. The bugs of the hive can break it down, nobody else leaves a scratch on it.
/// Gates and stairs are made of several entities: their pieces carry this too and pass every blow on to the whole.
/// How much it takes is the threshold of its <c>Destructible</c>, see walls_durability.yml
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class ST14BreakableWallComponent : Component
{
    /// <summary>
    /// The gate or the stairs this is a piece of, null for a thing that stands by itself
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public EntityUid? Whole;

    /// <summary>
    /// How much of its strength is gone: 0 for a sound one, at 1 it falls. The server counts it from the damage, the
    /// client draws the cracks by it
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public float Wear;

    /// <summary>
    /// What this is made of besides itself. Only the server knows it
    /// </summary>
    [ViewVariables]
    public List<EntityUid> Pieces = new();

    /// <summary>
    /// How much of the usual evolution points a blow at it is worth. It stands for minutes, with all of them a bug would
    /// grow up at it in no time
    /// </summary>
    [DataField]
    public float EvolutionShare = 1f;

    /// <summary>
    /// Which cracks go over its picture
    /// </summary>
    [DataField]
    public ST14WallCracks Cracks = ST14WallCracks.Wall;
}

public enum ST14WallCracks : byte
{
    /// <summary>
    /// The face of the wall and the walkway over it
    /// </summary>
    Wall,

    /// <summary>
    /// The two leaves of a gate, they take the cracks along when they open
    /// </summary>
    Gate,

    /// <summary>
    /// Something longer than a tile
    /// </summary>
    Flight,
}
