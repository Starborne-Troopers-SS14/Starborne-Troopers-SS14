namespace Content.Shared._ST14.Weapons;

/// <summary>
/// Makes the bullets of this gun hit harder or softer than the same cartridge does from another one
/// </summary>
[RegisterComponent]
public sealed partial class ST14GunDamageComponent : Component
{
    [DataField]
    public float Multiplier = 1f;

    /// <summary>
    /// How much further the bullets keep their strength
    /// </summary>
    [DataField]
    public float Reach = 1f;
}
