using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Weapons;

/// <summary>
/// A bullet that does not fly: the moment the gun fires it is where it hits, and what is seen of it is only for the eye.
/// Damage, hit sound and hit effect are still those of the projectile
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ST14InstantBulletComponent : Component
{
    /// <summary>
    /// The bullet the eye catches on its way from the barrel to the hit
    /// </summary>
    [DataField]
    public EntProtoId Tracer = "ST14TracerBullet";

    /// <summary>
    /// Tiles
    /// </summary>
    [DataField]
    public float Range = 50f;

    /// <summary>
    /// Up to here, in tiles, the bullet hits at full strength
    /// </summary>
    [DataField]
    public float FullDamageRange = 10f;

    /// <summary>
    /// From here on it hits at its weakest, between the two the damage falls evenly
    /// </summary>
    [DataField]
    public float MinDamageRange = 25f;

    /// <summary>
    /// The share of the damage left at the weakest
    /// </summary>
    [DataField]
    public float MinDamage = 0.4f;

    /// <param name="reach">How much further than usual the gun carries</param>
    public float DamageAt(float distance, float reach = 1f)
    {
        var from = FullDamageRange * reach;
        var to = MinDamageRange * reach;
        var part = to > from ? Math.Clamp((distance - from) / (to - from), 0f, 1f) : 0f;
        return MathHelper.Lerp(1f, MinDamage, part);
    }
}

/// <summary>
/// Somebody else fired: draw the trace of the bullet. The one who fired has drawn their own already
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14TracerEvent : EntityEventArgs
{
    public string Tracer = string.Empty;
    public NetEntity StartMap;
    public NetEntity EndMap;
    public Vector2 Start;
    public Vector2 End;
    public float StartHeight;
    public float EndHeight;
}

/// <summary>
/// The way of an instant bullet. The heights are in levels, each above its own map
/// </summary>
public record struct ST14ShotPath(
    EntityUid StartMap,
    EntityUid EndMap,
    Vector2 Start,
    Vector2 End,
    float StartHeight,
    float EndHeight,
    EntityUid? Hit);
