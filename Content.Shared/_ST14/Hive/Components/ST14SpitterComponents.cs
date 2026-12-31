using System.Numerics;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// The spitter throws a glob of acid high over everything in the way. It has to stand still while it gathers it. Where the
/// glob comes down it burns whoever is right there and leaves a pool, see <see cref="ST14AcidPoolComponent"/>
/// </summary>
[RegisterComponent]
public sealed partial class ST14AcidLobComponent : Component
{
    /// <summary>
    /// Acid it takes, paid when the glob flies: a bug that was made to move before that has lost nothing
    /// </summary>
    [DataField]
    public float Cost;

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The farthest place it reaches, in tiles
    /// </summary>
    [DataField]
    public float Range = 12f;

    /// <summary>
    /// How long the bug gathers the glob
    /// </summary>
    [DataField]
    public TimeSpan WindUp = TimeSpan.FromSeconds(3);

    [DataField]
    public ST14ArcFlight Flight = new();

    /// <summary>
    /// What it does to whoever it falls on, and how near to the middle that is, in tiles
    /// </summary>
    [DataField]
    public DamageSpecifier Damage = new();

    [DataField]
    public float HitRadius = 0.8f;

    [DataField]
    public EntProtoId Pool = "ST14AcidPool";

    /// <summary>
    /// The bug begins to gather the glob, throws it, and it bursts
    /// </summary>
    [DataField]
    public SoundSpecifier? WindUpSound;

    [DataField]
    public SoundSpecifier? Sound;

    [DataField]
    public SoundSpecifier? LandSound;

    [DataField]
    public EntProtoId Action = "ST14ActionAcidLob";

    [DataField]
    public EntityUid? ActionEntity;
}

/// <summary>
/// A spitter gathering a glob: its mouth is full, nothing else comes out of it meanwhile
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ST14LobbingComponent : Component
{
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan Start;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan End;
}

/// <summary>
/// The crushing spit: it hits one trooper with all it has, and those right beside with half of that
/// </summary>
[RegisterComponent]
public sealed partial class ST14CrushSpitComponent : Component
{
    [DataField]
    public float Cost;

    [DataField]
    public EntProtoId Shot = "ST14BugCrushSpit";

    /// <summary>
    /// Tiles a second
    /// </summary>
    [DataField]
    public float Speed = 15f;

    [DataField]
    public SoundSpecifier? Sound;

    [DataField]
    public EntProtoId Action = "ST14ActionCrushSpit";

    [DataField]
    public EntityUid? ActionEntity;
}

/// <summary>
/// On the crushing spit in flight: how it is shared out. The one it hits takes all of its damage, the others near take a
/// part of that each. With a wall, a gate, stairs or a pylon of the engineers in reach it hurts one trooper only, also when
/// it hits that building: then the one behind it
/// </summary>
[RegisterComponent]
public sealed partial class ST14CrushShotComponent : Component
{
    /// <summary>
    /// How near the others have to stand, in tiles from the middle of the one that was hit
    /// </summary>
    [DataField]
    public float Radius = 1.2f;

    /// <summary>
    /// What the others take of the damage
    /// </summary>
    [DataField]
    public float Share = 0.5f;

    /// <summary>
    /// The most troopers it hurts, the one it hit included
    /// </summary>
    [DataField]
    public int MaxTargets = 5;

    [DataField]
    public SoundSpecifier? Sound;

    /// <summary>
    /// It has burst already
    /// </summary>
    [ViewVariables]
    public bool Spent;
}

/// <summary>
/// The breath of the spitter: for some seconds caustic smoke comes out of its mouth in a cone. It goes slower meanwhile, and
/// the smoke turns after the cursor of its player. The smoke burns, and what settles on the skin goes on doing harm
/// </summary>
[RegisterComponent]
public sealed partial class ST14AcidBreathComponent : Component
{
    [DataField]
    public float Cost;

    /// <summary>
    /// How far from the middle of the bug the acid gets, in tiles, and how wide the cone is, in degrees
    /// </summary>
    [DataField]
    public float Range = 5f;

    [DataField]
    public float Width = 46f;

    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How many times slower the bug is while it breathes
    /// </summary>
    [DataField]
    public float Slowdown = 1.5f;

    /// <summary>
    /// How fast it turns after the cursor, in degrees a second
    /// </summary>
    [DataField]
    public float TurnSpeed = 170f;

    /// <summary>
    /// What a second in the stream does
    /// </summary>
    [DataField]
    public DamageSpecifier Damage = new();

    /// <summary>
    /// What the toxins on the skin do every second, in the stream and out of it
    /// </summary>
    [DataField]
    public DamageSpecifier Toxins = new();

    /// <summary>
    /// How much longer they stay for every second in the stream, and the longest they do
    /// </summary>
    [DataField]
    public TimeSpan ToxinsPerSecond = TimeSpan.FromSeconds(3);

    [DataField]
    public TimeSpan MostToxins = TimeSpan.FromSeconds(12);

    [DataField]
    public SoundSpecifier? StartSound;

    /// <summary>
    /// The roar of the stream, it lasts as long as the breath
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;

    [DataField]
    public EntProtoId Action = "ST14ActionAcidBreath";

    [DataField]
    public EntityUid? ActionEntity;
}

/// <summary>
/// A spitter breathing out acid right now. Which way is where it faces
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
public sealed partial class ST14BreathingComponent : Component
{
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan Start;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan End;

    [DataField, AutoNetworkedField]
    public float Slowdown = 1f;

    [ViewVariables]
    public EntityUid? Roar;
}

/// <summary>
/// Somebody the breath of a spitter got to: they burn while they are in it, and the toxins on their skin do harm for some time
/// after that
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentPause]
public sealed partial class ST14ToxicSkinComponent : Component
{
    /// <summary>
    /// How much longer the toxins stay
    /// </summary>
    [ViewVariables]
    public TimeSpan Left;

    [ViewVariables]
    public DamageSpecifier Toxins = new();

    /// <summary>
    /// The last moment they were in the stream
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan LastIn;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextBurn;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextToxins;

    /// <summary>
    /// The spitter whose breath it was
    /// </summary>
    [ViewVariables]
    public EntityUid? Spitter;
}

/// <summary>
/// One of the four tiles a pool of acid lies on. The longer somebody stands in acid, the more it hurts, and after a while the venom of the
/// hive gets into their blood. The walls, gates, stairs and pylons of the engineers slowly melt in it. The hive walks
/// through it unharmed
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
public sealed partial class ST14AcidPoolComponent : Component
{
    /// <summary>
    /// What it does in the first second
    /// </summary>
    [DataField]
    public DamageSpecifier Damage = new();

    /// <summary>
    /// Every second in it adds this share of the first one, until it hurts this many times as much
    /// </summary>
    [DataField]
    public float Growth = 0.25f;

    [DataField]
    public float MostGrowth = 4f;

    /// <summary>
    /// What it does every second to a building
    /// </summary>
    [DataField]
    public DamageSpecifier Melt = new();

    /// <summary>
    /// After this long in it every second puts so much venom into the blood, but no more than there is to be in it
    /// </summary>
    [DataField]
    public TimeSpan VenomAfter = TimeSpan.FromSeconds(4);

    [DataField]
    public float Venom = 0.7f;

    [DataField]
    public float MostVenom = 9f;

    [DataField]
    public ProtoId<ReagentPrototype> VenomReagent = "ST14BugVenom";

    [DataField]
    public TimeSpan Lifetime = TimeSpan.FromSeconds(15);

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan Start;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan End;

    /// <summary>
    /// Which quarter of the pool this is: 0 for the left and the lower half, 1 for the right and the upper
    /// </summary>
    [DataField, AutoNetworkedField]
    public Vector2i Quarter;

    /// <summary>
    /// How far it reaches from its middle, in tiles, and how much further up that middle is for those who stand in it than for
    /// the acid itself: the feet are lower than the middle of a body. The buildings melt on all of the four tiles
    /// </summary>
    [DataField]
    public Vector2 Size = new(1f, 0.85f);

    [DataField]
    public float Feet = 0.2f;

    /// <summary>
    /// What it lies on top of, a wall or stairs. It is gone together with them
    /// </summary>
    [ViewVariables]
    public EntityUid? Holder;

    /// <summary>
    /// The spitter it came from
    /// </summary>
    [ViewVariables]
    public EntityUid? Spitter;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextMelt;

    /// <summary>
    /// Whether somebody stands in the acid, by how far they are from the middle of this tile
    /// </summary>
    public bool Covers(Vector2 off)
    {
        var from = off + Quarter - new Vector2(0.5f, 0.5f + Feet);
        return (from / Size).LengthSquared() <= 1f;
    }
}

/// <summary>
/// Somebody who stands in acid, or stood there a moment ago
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class ST14InAcidComponent : Component
{
    /// <summary>
    /// How long already. Out of the acid it goes back twice as fast
    /// </summary>
    [DataField]
    public TimeSpan Time;

    [DataField, AutoPausedField]
    public TimeSpan NextBurn;

    [DataField, AutoPausedField]
    public TimeSpan LastIn;

    /// <summary>
    /// They were told that there is venom in the acid
    /// </summary>
    [DataField]
    public bool Venomed;
}
