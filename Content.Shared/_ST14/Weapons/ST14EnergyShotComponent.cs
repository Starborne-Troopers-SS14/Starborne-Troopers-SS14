namespace Content.Shared._ST14.Weapons;

/// <summary>
/// The charge of an energy weapon, not a bullet. It does the same damage as any other shot; only the bugs feel the
/// difference, see <see cref="Hive.ST14BugArmorSystem"/>
/// </summary>
[RegisterComponent]
public sealed partial class ST14EnergyShotComponent : Component;
