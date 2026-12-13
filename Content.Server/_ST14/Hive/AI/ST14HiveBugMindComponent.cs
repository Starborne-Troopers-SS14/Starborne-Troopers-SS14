using System.Numerics;
using Content.Shared._ST14.Hive.AI;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// What a bug knows about itself right now. The HTN domain of the bug picks what to do by these
/// </summary>
[Flags]
public enum ST14HiveBugFacts : byte
{
    None = 0,

    /// <summary>
    /// A trooper in the claws
    /// </summary>
    Victim = 1 << 0,

    /// <summary>
    /// Hurt badly enough to pull back, only the castes worth saving do
    /// </summary>
    Hurt = 1 << 1,

    /// <summary>
    /// Somebody or something to attack
    /// </summary>
    Target = 1 << 2,

    /// <summary>
    /// A corpse to eat or a point to plant a nest on
    /// </summary>
    Work = 1 << 3,

    /// <summary>
    /// The pack is going somewhere
    /// </summary>
    Orders = 1 << 4,
}

/// <summary>
/// What a bug is doing, set by the plan it got from the HTN
/// </summary>
public enum ST14HiveBugBehaviour : byte
{
    Guard,
    March,
    Work,
    Fight,
    Retreat,
    Deliver,
}

/// <summary>
/// A bug led by the mind of the hive. Nothing here is set by hand or saved: a bug out of a saved sector is taken into
/// the swarm anew
/// </summary>
[RegisterComponent]
public sealed partial class ST14HiveBugMindComponent : Component
{
    [ViewVariables]
    public ST14HiveBugFacts Facts;

    [ViewVariables]
    public ST14HiveBugBehaviour Behaviour;

    [ViewVariables]
    public ST14HiveCasteData? Caste;

    [ViewVariables]
    public ST14HivePack? Pack;

    /// <summary>
    /// Where the bug is: the sector and the place on its ground
    /// </summary>
    [ViewVariables]
    public ST14HiveArea? Area;

    [ViewVariables]
    public Vector2 Position;

    /// <summary>
    /// On one of the levels above or below the ground of the sector
    /// </summary>
    [ViewVariables]
    public bool OffLevel;

    [ViewVariables]
    public TimeSpan? OffLevelSince;

    /// <summary>
    /// Whether the mind leads the bug: it is alive and nobody took it over
    /// </summary>
    [ViewVariables]
    public bool Led;

    [ViewVariables]
    public EntityUid? Target;

    [ViewVariables]
    public EntityUid? Attacker;

    [ViewVariables]
    public TimeSpan LastHurt;

    /// <summary>
    /// Pulled out of a fight: it keeps near the queens until it is healed
    /// </summary>
    [ViewVariables]
    public bool Recovering;

    /// <summary>
    /// The corpse or the resource point the bug is at
    /// </summary>
    [ViewVariables]
    public EntityUid? Work;

    [ViewVariables]
    public TimeSpan NextThink;

    [ViewVariables]
    public TimeSpan NextAbility;

    /// <summary>
    /// Where the bug is walking, on the ground of its sector; null stands still
    /// </summary>
    [ViewVariables]
    public Vector2? MoveTo;

    /// <summary>
    /// Push of the neighbours and the walls, kept between the thoughts
    /// </summary>
    [ViewVariables]
    public Vector2 Push;

    /// <summary>
    /// Part of the full speed
    /// </summary>
    [ViewVariables]
    public float Pace = 1f;

    [ViewVariables]
    public bool Moving;

    [ViewVariables]
    public Vector2 StuckAt;

    [ViewVariables]
    public TimeSpan StuckSince;

    [ViewVariables]
    public int StuckTimes;

    [ViewVariables]
    public Vector2 Sidestep;

    [ViewVariables]
    public TimeSpan SidestepUntil;

    /// <summary>
    /// Actions of the bug by prototype, looked up once
    /// </summary>
    [ViewVariables]
    public Dictionary<EntProtoId, EntityUid>? Actions;

    /// <summary>
    /// The way the bug walks by
    /// </summary>
    [ViewVariables]
    public ST14HiveFlowField? LastField;

    /// <summary>
    /// Since when it goes for the target, and when it last got a blow in
    /// </summary>
    [ViewVariables]
    public TimeSpan TargetSince;

    [ViewVariables]
    public TimeSpan LastStrike;

    /// <summary>
    /// The tunnel it has come through
    /// </summary>
    [ViewVariables]
    public EntityUid? Tunnelled;

    /// <summary>
    /// A target it could not get at, left alone for a while
    /// </summary>
    [ViewVariables]
    public EntityUid? Ignored;

    [ViewVariables]
    public TimeSpan IgnoredUntil;
}
