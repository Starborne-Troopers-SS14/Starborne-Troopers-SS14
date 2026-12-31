namespace Content.Shared._ST14.Sectors;

/// <summary>
/// A place on a sector map a hive queen may be put in when the sector starts from a fresh map
/// </summary>
[RegisterComponent]
public sealed partial class ST14SectorQueenSlotComponent : Component;

/// <summary>
/// A piece of a mountain. Where a mountain stands by an edge of a sector, on either side of it, nobody crosses into the
/// next sector; the battle map draws the ground it covers as a mountain
/// </summary>
[RegisterComponent]
public sealed partial class ST14MountainComponent : Component;

/// <summary>
/// Whose body this is in a sector save: the player comes back to it next round, in the same job
/// </summary>
[RegisterComponent]
public sealed partial class ST14SectorOwnerComponent : Component
{
    [DataField]
    public string UserId = string.Empty;

    [DataField]
    public string? Job;
}
