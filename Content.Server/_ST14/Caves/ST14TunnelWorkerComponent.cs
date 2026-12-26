namespace Content.Server._ST14.Caves;

/// <summary>
/// A bug that digs the tunnels of the hive. Nobody plays it and it has no mind of its own: it stands at the end of the
/// tunnel, digs and goes on as far as it has dug. It does not hunt, but bites whoever comes within its reach
/// </summary>
[RegisterComponent]
public sealed partial class ST14TunnelWorkerComponent : Component
{
    /// <summary>
    /// The time from one blow at the rock to the next, and how many of them it takes until a stretch of a tile and a half
    /// gives way
    /// </summary>
    [DataField]
    public TimeSpan Swing = TimeSpan.FromSeconds(1);

    [DataField]
    public int Swings = 10;

    /// <summary>
    /// How near somebody has to come to be bitten, in tiles
    /// </summary>
    [DataField]
    public float Reach = 1.6f;

    /// <summary>
    /// The tunnel it digs, and how far off the middle of it the bug stands, in tiles
    /// </summary>
    [ViewVariables]
    public ST14Tunnel? Tunnel;

    [ViewVariables]
    public float Side;

    [ViewVariables]
    public int Done;

    [ViewVariables]
    public TimeSpan Next;

    /// <summary>
    /// How near it has got to its place, and how long it goes on trying to get nearer
    /// </summary>
    [ViewVariables]
    public float Nearest = float.MaxValue;

    [ViewVariables]
    public TimeSpan Tries;

    [ViewVariables]
    public bool Moves;

    /// <summary>
    /// Whether somebody is within its reach, and when it looks again
    /// </summary>
    [ViewVariables]
    public bool Bites;

    [ViewVariables]
    public TimeSpan NextLook;

    /// <summary>
    /// When it goes back into the ground, null while there is something to dig
    /// </summary>

    [ViewVariables]
    public TimeSpan? Leaves;
}
