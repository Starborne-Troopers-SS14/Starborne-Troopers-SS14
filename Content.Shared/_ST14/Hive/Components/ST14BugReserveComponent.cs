using Robust.Shared.GameStates;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// What a bug spends on its abilities: stamina, acid, the neuro of the brain bug or the shards on a back. It comes back by
/// itself at an even pace, so only how much there was at one moment is kept and sent, the rest is counted from it, see
/// <see cref="ST14BugReserveSystem"/>. It has nothing to do with the stamina of people: a bug cannot be worn out
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(ST14BugReserveSystem))]
public sealed partial class ST14BugReserveComponent : Component
{
    [DataField]
    public ST14BugReserve Kind = ST14BugReserve.Stamina;

    [DataField(required: true)]
    public float Max;

    /// <summary>
    /// How long it takes to fill up from nothing
    /// </summary>
    [DataField]
    public TimeSpan FillTime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How much there was at <see cref="Since"/>. Null for a full one nothing was taken from yet
    /// </summary>
    [DataField, AutoNetworkedField]
    public float? Amount;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan Since;
}

public enum ST14BugReserve : byte
{
    Stamina,
    Acid,
    Neuro,
    Shards,
}
