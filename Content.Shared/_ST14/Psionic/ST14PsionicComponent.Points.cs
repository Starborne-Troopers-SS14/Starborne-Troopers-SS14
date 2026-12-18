using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._ST14.Psionic;

/// <summary>
/// Psi points and the overload. A power costs points; with too few the rest fills the overload, three segments of it:
/// interference, visions, and the shadow, a dark double of the psionic only it sees, that walks through walls after it
/// </summary>
public sealed partial class ST14PsionicComponent
{
    [DataField, AutoNetworkedField]
    public float Points = 100f;

    [DataField]
    public float MaxPoints = 100f;

    /// <summary>
    /// Points a second when the psionic walks or stands
    /// </summary>
    [DataField]
    public float Regen = 1f;

    /// <summary>
    /// The regen is multiplied by this when running, hurt lately, or overloaded at all; these stack
    /// </summary>
    [DataField]
    public float RegenSlowdown = 0.5f;

    [DataField]
    public float RunSpeed = 3.2f;

    [DataField]
    public TimeSpan HurtWindow = TimeSpan.FromSeconds(3);

    [ViewVariables]
    public TimeSpan LastHurt = TimeSpan.FromHours(-1);

    [DataField]
    public float PhantomCost = 35f;

    [DataField]
    public float PremonitionCost = 3f;

    /// <summary>
    /// 0 to 3; the whole part is the stage of the overload
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Overload;

    /// <summary>
    /// Points a power was short of that fill one segment of the overload
    /// </summary>
    [DataField]
    public float SegmentPoints = 35f;

    /// <summary>
    /// Segments a second the overload goes down once no power was used for a while
    /// </summary>
    [DataField]
    public float OverloadDecay = 1f / 60f;

    [DataField]
    public TimeSpan DecayDelay = TimeSpan.FromSeconds(10);

    [ViewVariables]
    public TimeSpan LastOverload = TimeSpan.FromHours(-1);

    /// <summary>
    /// The stage the psionic was told about last
    /// </summary>
    [ViewVariables]
    public int Stage;

    // --- stage 1: interference ---

    /// <summary>
    /// Blood units a second out of the nose from the first stage on
    /// </summary>
    [DataField]
    public float NoseBleed = 0.15f;

    [DataField]
    public SoundSpecifier? WhisperSound;

    [DataField]
    public TimeSpan WhisperInterval = TimeSpan.FromSeconds(14);

    [ViewVariables]
    public TimeSpan NextWhisper;

    // --- stage 2: visions ---

    /// <summary>
    /// Between false premonitions, a random time up to twice this
    /// </summary>
    [DataField]
    public TimeSpan FalseWarningInterval = TimeSpan.FromSeconds(9);

    [ViewVariables]
    public TimeSpan NextFalseWarning;

    // --- stage 3: the shadow ---

    [DataField, AutoNetworkedField]
    public bool ShadowActive;

    /// <summary>
    /// Where the shadow stands, world position on the map of the psionic
    /// </summary>
    [DataField, AutoNetworkedField]
    public Vector2 ShadowPosition;

    [DataField]
    public float ShadowSpeed = 2.9f;

    [DataField]
    public float ShadowStartDistance = 13f;

    [DataField]
    public float ShadowCatchRange = 0.7f;

    /// <summary>
    /// Outlive the shadow this long and it lets go, the overload falls back into the second stage
    /// </summary>
    [DataField]
    public TimeSpan ShadowDuration = TimeSpan.FromSeconds(45);

    [ViewVariables]
    public TimeSpan ShadowEnd;

    [ViewVariables]
    public TimeSpan NextShadowSync;

    [DataField]
    public TimeSpan KnockoutTime = TimeSpan.FromSeconds(20);

    [DataField]
    public float KnockoutDamage = 15f;

    [DataField]
    public SoundSpecifier? ShadowNearSound;

    [DataField]
    public SoundSpecifier? ShadowCatchSound;

    [ViewVariables]
    public TimeSpan NextShadowSound;
}
