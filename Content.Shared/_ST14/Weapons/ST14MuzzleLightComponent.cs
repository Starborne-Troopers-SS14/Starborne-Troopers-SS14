namespace Content.Shared._ST14.Weapons;

/// <summary>
/// The light of a muzzle flash. Nobody sees it on the ground by day, so its PointLight is a small one; the darker it is
/// around, the further it reaches: a shot in a cave lights up what is close by for a moment
/// </summary>
[RegisterComponent]
public sealed partial class ST14MuzzleLightComponent : Component
{
    /// <summary>
    /// How far it reaches in full darkness, in tiles
    /// </summary>
    [DataField]
    public float DarkRadius = 3.25f;

    /// <summary>
    /// How strong it is in full darkness
    /// </summary>
    [DataField]
    public float DarkEnergy = 2.6f;
}
