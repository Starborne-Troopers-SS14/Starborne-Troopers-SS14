using System.Numerics;
using Content.Shared.Actions;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Caves;

/// <summary>
/// A bug that can dig tunnels through the rock between the caves. While it is set to, it digs wherever it presses against
/// the rock
/// </summary>
[RegisterComponent]
public sealed partial class ST14TunnelDiggerComponent : Component
{
    [DataField]
    public EntProtoId Action = "ST14ActionBugDig";

    [DataField]
    public EntityUid? ActionEntity;

    /// <summary>
    /// The time from one blow at the rock to the next, and how many of them it takes until a stretch of about a tile and a
    /// half gives way
    /// </summary>
    [DataField]
    public TimeSpan Swing = TimeSpan.FromSeconds(0.6);

    [DataField]
    public int Swings = 4;

    /// <summary>
    /// Evolution points for every stretch, and for a tunnel that joins caves that were not joined before
    /// </summary>
    [DataField]
    public float Points = 0.5f;

    [DataField]
    public float JoinPoints = 15f;

    [ViewVariables]
    public bool Digging;

    [ViewVariables]
    public int Done;

    [ViewVariables]
    public TimeSpan Next;
}

public sealed partial class ST14BugDigActionEvent : InstantActionEvent;

/// <summary>
/// Stones and dust where somebody digs, for everybody who sees the place
/// </summary>
/// <param name="way">Where the digger is going, the stones fly the other way</param>
/// <param name="falls">The rock gives way, it is not just scratched</param>
[Serializable, NetSerializable]
public sealed class ST14DigEffectEvent(NetCoordinates at, Vector2 way, bool falls) : EntityEventArgs
{
    public readonly NetCoordinates At = at;
    public readonly Vector2 Way = way;
    public readonly bool Falls = falls;
}
