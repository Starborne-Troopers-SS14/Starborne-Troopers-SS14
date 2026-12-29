using Robust.Shared.GameStates;

namespace Content.Shared._ST14.Hellwalls;

/// <summary>
/// Marks the spot where a tile of a wall has just come down: every client that sees it throws the debris and the dust
/// for itself
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ST14WallCollapseComponent : Component;
