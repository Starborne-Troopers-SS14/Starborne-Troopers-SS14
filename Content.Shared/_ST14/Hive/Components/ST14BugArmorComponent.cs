using Robust.Shared.GameStates;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// The plates of a bug. They take a share of every bullet on themselves and wear off by as much; once they are gone the
/// bullets go deeper. They grow again when nobody has hit the bug for a while. Only bullets: fire, energy weapons and
/// everything else go past them
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(ST14BugArmorSystem))]
public sealed partial class ST14BugArmorComponent : Component
{
    [DataField(required: true)]
    public float Max;

    /// <summary>
    /// The share of a bullet the plates take, 0.25 is a quarter
    /// </summary>
    [DataField]
    public float Share = 0.1f;

    /// <summary>
    /// The share of a bullet the bug still shrugs off when the plates are gone
    /// </summary>
    [DataField]
    public float BrokenShare;

    /// <summary>
    /// How long the plates take to grow anew from nothing
    /// </summary>
    [DataField]
    public TimeSpan FillTime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// They only grow once nothing has hit the bug for this long
    /// </summary>
    [DataField]
    public TimeSpan Rest = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How much of them there was at <see cref="Since"/>, from then on they grow. Null for whole ones
    /// </summary>
    [DataField, AutoNetworkedField]
    public float? Amount;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan Since;
}

/// <summary>
/// How hard different weapons hit a bug: 1.1 is ten percent more than others would take, 0.9 ten percent less
/// </summary>
[RegisterComponent]
public sealed partial class ST14BugResistanceComponent : Component
{
    /// <summary>
    /// The share of any shot that gets through the hide, whatever gun it came out of. It is what says how many magazines a
    /// bug takes, the others below only tell the weapons apart
    /// </summary>
    [DataField]
    public float Guns = 1f;

    [DataField]
    public float Bullets = 1f;

    /// <summary>
    /// The charges of the E-Pulse guns, see <see cref="Weapons.ST14EnergyShotComponent"/>
    /// </summary>
    [DataField]
    public float Energy = 1f;

    /// <summary>
    /// Burning and any other heat
    /// </summary>
    [DataField]
    public float Fire = 1f;
}
