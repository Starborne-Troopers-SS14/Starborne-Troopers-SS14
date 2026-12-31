using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// Last rush: a blow that would kill the bug does not. Instead it rages for a few seconds, untouchable and
/// hitting twice as hard, and only then dies. The more stamina it has left, the longer that lasts. Once per life
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ST14LastRushComponent : Component
{
    /// <summary>
    /// How long a bug without any stamina rages
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Every whole <see cref="Step"/> of stamina it has left at the killing blow makes the rage longer by this
    /// </summary>
    [DataField]
    public TimeSpan TimePerStep = TimeSpan.FromSeconds(1);

    [DataField]
    public float Step = 10f;

    [DataField]
    public float DamageMultiplier = 2f;

    [DataField]
    public SoundSpecifier? Sound;

    [DataField, AutoNetworkedField]
    public bool Used;

    [DataField, AutoNetworkedField]
    public bool Active;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan End;
}
