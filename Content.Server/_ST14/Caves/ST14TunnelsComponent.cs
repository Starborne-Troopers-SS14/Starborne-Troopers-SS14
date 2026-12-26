using System.Numerics;
using Content.Server._ST14.Sectors.Generator.Caves;

namespace Content.Server._ST14.Caves;

/// <summary>
/// The tunnels of the hive on the level under a sector: which there can be and how far each has been dug. It is saved with
/// the level, so the hive goes on where it left off
/// </summary>
[RegisterComponent]
public sealed partial class ST14TunnelsComponent : Component
{
    /// <summary>
    /// The rock the tunnels were thought out in, see <see cref="ST14TunnelNetwork"/>
    /// </summary>
    [DataField]
    public int Seed;

    /// <summary>
    /// How high the walls of the level are drawn, in tiles
    /// </summary>
    [DataField]
    public int Wall = 4;

    /// <summary>
    /// A free place in every cave, by the numbers the tunnels know them by
    /// </summary>
    [DataField]
    public List<Vector2> Caves = new();

    [DataField]
    public List<ST14Tunnel> Tunnels = new();

    /// <summary>
    /// The tunnel the hive is digging right now, null when it is resting or has dug them all
    /// </summary>
    [ViewVariables]
    public ST14Tunnel? Current;

    /// <summary>
    /// How many workers are still to come up out of the ground for it, and when the next one does. Without a tunnel that is
    /// when the hive goes on digging
    /// </summary>
    [ViewVariables]
    public int Wanted;

    [ViewVariables]
    public TimeSpan? Next;

    /// <summary>
    /// What is rock and what is open, read off the level when somebody first digs in it
    /// </summary>
    public ST14TunnelGround? Ground;
}

/// <summary>
/// A tunnel between two caves
/// </summary>
[DataDefinition]
public sealed partial class ST14Tunnel
{
    /// <summary>
    /// The caves it leads from and to
    /// </summary>
    [DataField]
    public int From;

    [DataField]
    public int To;

    /// <summary>
    /// The points it goes through, and the last of them that has been reached
    /// </summary>
    [DataField]
    public List<Vector2> Way = new();

    [DataField]
    public int Dug;

    public bool Done => Dug >= Way.Count - 1;
}
