using System.Numerics;
using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// The rain of shards: the bug throws them high up in a few volleys, they come down round the place its player pointed at
/// </summary>
[RegisterComponent]
public sealed partial class ST14ShardRainComponent : Component
{
    /// <summary>
    /// Shards it takes
    /// </summary>
    [DataField]
    public float Cost;

    /// <summary>
    /// The farthest place they reach, in tiles
    /// </summary>
    [DataField]
    public float Range = 15f;

    [DataField]
    public int Volleys = 3;

    [DataField]
    public TimeSpan VolleyInterval = TimeSpan.FromSeconds(0.7);

    /// <summary>
    /// Shards of one volley: one goes for the middle, the others round it
    /// </summary>
    [DataField]
    public int Shards = 7;

    /// <summary>
    /// How far from the middle they come down, in tiles
    /// </summary>
    [DataField]
    public float Spread = 1.4f;

    [DataField]
    public ST14ArcFlight Flight = new();

    /// <summary>
    /// What each shard does to those it comes down on
    /// </summary>
    [DataField]
    public DamageSpecifier Damage = new();

    [DataField]
    public float HitRadius = 0.7f;

    [DataField]
    public SoundSpecifier? Sound;

    [DataField]
    public SoundSpecifier? LandSound;

    [DataField]
    public EntProtoId Action = "ST14ActionShardRain";

    [DataField]
    public EntityUid? ActionEntity;
}

/// <summary>
/// A bug in the middle of its rain of shards
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class ST14RainingShardsComponent : Component
{
    [ViewVariables]
    public ST14Throw Throw;

    [ViewVariables]
    public int Left;

    [ViewVariables, AutoPausedField]
    public TimeSpan Next;
}

/// <summary>
/// The bug bristles: for some seconds shards fly off its back to all sides
/// </summary>
[RegisterComponent]
public sealed partial class ST14ShardBurstComponent : Component
{
    /// <summary>
    /// Shards it takes
    /// </summary>
    [DataField]
    public float Cost;

    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(2.5);

    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(0.3);

    /// <summary>
    /// How many fly at a time, evenly to all sides. Every next time they fly between the ways of the last
    /// </summary>
    [DataField]
    public int Shards = 8;

    /// <summary>
    /// How far they fly, in tiles, and how fast, in tiles a second
    /// </summary>
    [DataField]
    public float Range = 3f;

    [DataField]
    public float Speed = 10f;

    [DataField]
    public EntProtoId Shot = "ST14BugShardSmall";

    [DataField]
    public SoundSpecifier? Sound;

    [DataField]
    public EntProtoId Action = "ST14ActionShardBurst";

    [DataField]
    public EntityUid? ActionEntity;
}

/// <summary>
/// A bug the shards are flying off right now
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class ST14BurstingShardsComponent : Component
{
    [ViewVariables, AutoPausedField]
    public TimeSpan End;

    [ViewVariables, AutoPausedField]
    public TimeSpan Next;

    [ViewVariables]
    public int Turn;
}

/// <summary>
/// The bug strikes the ground, and spikes break out of it one after another, away from the bug. While they run its player
/// turns them left and right with the cursor. Walls, rocks and pits end their way
/// </summary>
[RegisterComponent]
public sealed partial class ST14GroundSpikesComponent : Component
{
    /// <summary>
    /// Shards it takes
    /// </summary>
    [DataField]
    public float Cost;

    /// <summary>
    /// How long their way is, in tiles, and how fast they run, in tiles a second
    /// </summary>
    [DataField]
    public float Range = 10f;

    [DataField]
    public float Speed = 8f;

    /// <summary>
    /// How far their way can be bent to one side from its beginning to its end, in degrees
    /// </summary>
    [DataField]
    public float MostTurn = 180f;

    /// <summary>
    /// How far apart the spikes break out, in tiles, and how far from the bug the first ones
    /// </summary>
    [DataField]
    public float Spacing = 0.45f;

    [DataField]
    public float Start = 0.9f;

    /// <summary>
    /// What they do to whoever they get, once for one strike, and how near that is, in tiles
    /// </summary>
    [DataField]
    public DamageSpecifier Damage = new();

    [DataField]
    public float HitRadius = 0.7f;

    [DataField]
    public TimeSpan Knockdown = TimeSpan.FromSeconds(1);

    [DataField]
    public EntProtoId Spikes = "ST14GroundSpikes";

    /// <summary>
    /// The bug strikes the ground, and the ground breaks open further on
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;

    [DataField]
    public SoundSpecifier? RunSound;

    [DataField]
    public EntProtoId Action = "ST14ActionGroundSpikes";

    [DataField]
    public EntityUid? ActionEntity;

    /// <summary>
    /// How its player has bent the way of the next spikes, see <see cref="ST14SpikesWay"/>
    /// </summary>
    [ViewVariables]
    public float Bend;
}

/// <summary>
/// A bug whose spikes are on their way
/// </summary>
[RegisterComponent]
public sealed partial class ST14SpikeWaveComponent : Component
{
    [ViewVariables]
    public ST14SpikesWay Way;

    /// <summary>
    /// The level they run on
    /// </summary>
    [ViewVariables]
    public EntityUid Map;

    /// <summary>
    /// How far it is to the next spikes
    /// </summary>
    [ViewVariables]
    public float ToNext;

    [ViewVariables]
    public int Count;

    /// <summary>
    /// Whom they have got already
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Hit = new();
}

/// <summary>
/// How far the spikes have got on their way, see <see cref="ST14GroundReachSystem.RunSpikes"/>. It is a piece of a circle, or
/// straight
/// </summary>
/// <param name="From">Where the bug struck, and the side it struck to</param>
/// <param name="Head">Where the foremost spikes are and which way they run</param>
/// <param name="Bend">How far they turn with every tile, in radians, to the left when it is more than zero</param>
/// <param name="Left">How many tiles they still can</param>
public readonly record struct ST14SpikesWay(Vector2 From, Angle First, Vector2 Head, Angle Side, float Bend, float Left);

/// <summary>
/// Spikes standing in one place. Each client puts a few pieces there, picked and placed by the number of the entity, so they
/// are the same for everybody
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentPause]
public sealed partial class ST14SpikesComponent : Component
{
    /// <summary>
    /// Whoever walks into them before this moment is hurt as well
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan Until;

    [ViewVariables]
    public EntityUid? Bug;

    [ViewVariables]
    public ST14GroundSpikesComponent? Ability;

    /// <summary>
    /// Whom the spikes of the same strike have got already
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Hit = new();

    /// <summary>
    /// The client has put the pieces there
    /// </summary>
    [ViewVariables]
    public bool Shown;
}
