using System.Numerics;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype.Array;
using Robust.Shared.Utility;

namespace Content.Shared._ST14.Hive;

/// <summary>
/// The joints of a walking bug sprite: which pixels are which part and where every leg bends. The client turns the parts
/// of the sprite with it, no extra frames are drawn
/// </summary>
[Prototype("st14WalkRig")]
public sealed partial class ST14WalkRigPrototype : IPrototype, IInheritingPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <inheritdoc />
    [ParentDataField(typeof(AbstractPrototypeIdArraySerializer<ST14WalkRigPrototype>))]
    public string[]? Parents { get; private set; }

    /// <inheritdoc />
    [NeverPushInheritance]
    [AbstractDataField]
    public bool Abstract { get; private set; }

    /// <summary>
    /// The picture of the parts, each whole and in a column of its own, see walk_rigs.yml
    /// </summary>
    [DataField(required: true)]
    public ResPath Parts;

    /// <summary>
    /// The west view is not just the mirror of the east one: the picture has a fourth row for it, seen in the mirror. The
    /// joints are those of the east view
    /// </summary>
    [DataField]
    public bool West;

    /// <summary>
    /// Pixels in a side of the sprite frame
    /// </summary>
    [DataField]
    public int Size = 64;

    /// <summary>
    /// The sprite states with a larva on the back
    /// </summary>
    [DataField]
    public HashSet<string> RiderStates = new();

    /// <summary>
    /// The states of the layer that shows the whole bug with its proboscis out
    /// </summary>
    [DataField]
    public HashSet<string> TubeStates = new();

    /// <summary>
    /// How often the legs go round between two footstep sounds
    /// </summary>
    [DataField]
    public float CyclesPerSound = 1f;

    /// <summary>
    /// How much longer the steps of a running bug are
    /// </summary>
    [DataField]
    public float RunStride = 1.25f;

    /// <summary>
    /// Pixels the body sinks in the middle of a step
    /// </summary>
    [DataField]
    public float Bob = 1f;

    /// <summary>
    /// How fast the bug gets into its step and out of it, in shares of the whole step a second
    /// </summary>
    [DataField]
    public float Ease = 7f;

    /// <summary>
    /// How much the flesh stays behind when the bug starts, stops or turns, for the views that have flesh. 1 is a real
    /// weight on a spring
    /// </summary>
    [DataField]
    public float Slosh;

    /// <summary>
    /// How many times a second the flesh swings after that, and how soon it calms down: 0 never, 1 at once
    /// </summary>
    [DataField]
    public float SloshRate = 2.2f;

    [DataField]
    public float SloshDamping = 0.2f;

    /// <summary>
    /// For a bug that never walks: how many times a second its pose goes round by itself. 0 for the others
    /// </summary>
    [DataField]
    public float Idle;

    /// <summary>
    /// How many times a second the pose of a standing bug goes round: it breathes, moves its claws and looks about. 0 for
    /// a bug that stands still
    /// </summary>
    [DataField]
    public float Rest;

    /// <summary>
    /// Breaths in one such round
    /// </summary>
    [DataField]
    public int Breaths = 2;

    /// <summary>
    /// Pixels the body of a standing bug sinks with each breath
    /// </summary>
    [DataField]
    public float Breath;

    /// <summary>
    /// South, north and east. West is the mirror of east. A bug that is seen from one side only has just the south
    /// </summary>
    [DataField(required: true)]
    public Dictionary<Direction, ST14WalkRigView> Views = new();
}

[DataDefinition]
public sealed partial class ST14WalkRigView
{
    /// <summary>
    /// The part that only rises and falls with the step. 0 when there is none
    /// </summary>
    [DataField]
    public int Body;

    /// <summary>
    /// The lower part of the body the legs are on. 0 when it is one with the body
    /// </summary>
    [DataField]
    public int Pelvis;

    /// <summary>
    /// The part a larva on the back sits on
    /// </summary>
    [DataField]
    public int Rider;

    /// <summary>
    /// The part the proboscis comes out of
    /// </summary>
    [DataField]
    public int Tube;

    /// <summary>
    /// Parts drawn on the left half of the sprite only, the right half is their mirror
    /// </summary>
    [DataField]
    public HashSet<int> Twins = new();

    /// <summary>
    /// Parts the swells do not touch
    /// </summary>
    [DataField]
    public HashSet<int> Unswollen = new();

    /// <summary>
    /// Places that swell and shrink as the bug breathes, no more than five. A bug that walks does so only while it stands
    /// </summary>
    [DataField]
    public List<ST14WalkRigSwell> Swells = new();

    /// <summary>
    /// How a queen lays a larva
    /// </summary>
    [DataField]
    public ST14WalkRigBirth? Birth;

    /// <summary>
    /// Claws, tails and folds of the body
    /// </summary>
    [DataField]
    public List<ST14WalkRigSwaying> Swaying = new();

    [DataField]
    public List<ST14WalkRigLeg> Legs = new();

    [DataField]
    public List<ST14WalkRigFoot> Feet = new();

    /// <summary>
    /// Set for a soft body: its flesh flows, the parts only add to that
    /// </summary>
    [DataField]
    public ST14WalkRigFlesh? Flesh;
}

[DataDefinition]
public sealed partial class ST14WalkRigSwaying
{
    [DataField(required: true)]
    public int Part;

    /// <summary>
    /// The point the part turns around
    /// </summary>
    [DataField]
    public Vector2 Pivot;

    /// <summary>
    /// The part sways between these angles, in degrees
    /// </summary>
    [DataField]
    public Vector2 Angle;

    /// <summary>
    /// The part goes from minus this many pixels to plus this many along with the angle
    /// </summary>
    [DataField]
    public Vector2 Move;

    /// <summary>
    /// How many times the part sways in one round of the legs
    /// </summary>
    [DataField]
    public int Rate = 1;

    /// <summary>
    /// Share of the cycle the part is behind the legs by
    /// </summary>
    [DataField]
    public float Lag;

    /// <summary>
    /// The part this one hangs on, it is swayed first. 0 for the body
    /// </summary>
    [DataField]
    public int Parent;

    /// <summary>
    /// What the part does while the bug stands
    /// </summary>
    [DataField]
    public ST14WalkRigRest? Rest;

    /// <summary>
    /// Degrees the part turns more, and pixels it goes further, when the bug strains, and how many seconds later than the
    /// others it does so, see <see cref="ST14WalkRigBirth"/>
    /// </summary>
    [DataField]
    public float Strain;

    [DataField]
    public Vector2 StrainMove;

    [DataField]
    public float StrainLag;

    /// <summary>
    /// What this part does by itself during a birth. Without a birth it stays as in the first key
    /// </summary>
    [DataField]
    public List<ST14WalkRigKey> Keys = new();
}

/// <summary>
/// What a swaying part does while the bug stands. The round here is the one of the standing pose
/// </summary>
[DataDefinition]
public sealed partial class ST14WalkRigRest
{
    /// <summary>
    /// The part goes from the first of these angles to the second one and back, in degrees
    /// </summary>
    [DataField]
    public Vector2 Angle;

    /// <summary>
    /// Pixels the part goes from its place and back along with the angle
    /// </summary>
    [DataField]
    public Vector2 Move;

    /// <summary>
    /// How many times it does so in one round
    /// </summary>
    [DataField]
    public int Rate = 1;

    /// <summary>
    /// Share of a round the part is late by
    /// </summary>
    [DataField]
    public float Lag;

    /// <summary>
    /// The share of its time the part takes to go there and back, then it waits. Much less than 1 is a twitch
    /// </summary>
    [DataField]
    public float Share = 1f;
}

/// <summary>
/// Where a part is at this second of a birth. It goes smoothly from key to key
/// </summary>
[DataDefinition]
public sealed partial class ST14WalkRigKey
{
    [DataField(required: true)]
    public float Time;

    [DataField]
    public Vector2 Move;

    [DataField]
    public float Angle;

    /// <summary>
    /// How much larger than drawn the part is. 0 hides it
    /// </summary>
    [DataField]
    public Vector2 Scale = Vector2.One;
}

/// <summary>
/// A round place of the body that swells and shrinks: a breathing chest, a mouth
/// </summary>
[DataDefinition]
public sealed partial class ST14WalkRigSwell
{
    [DataField(required: true)]
    public Vector2 Place;

    [DataField(required: true)]
    public float Radius;

    /// <summary>
    /// It goes between these: 0 as drawn, 0.5 twice as large in the middle, less than 0 smaller
    /// </summary>
    [DataField(required: true)]
    public Vector2 Strength;

    [DataField]
    public int Rate = 1;

    [DataField]
    public float Lag;

    /// <summary>
    /// How much stronger it is when the bug strains
    /// </summary>
    [DataField]
    public float Strain;
}

/// <summary>
/// The birth of a larva: the queen strains in throes, the larva goes through her sac as a bulge and comes out of the tail.
/// The parts that open and the larva itself have <see cref="ST14WalkRigSwaying.Keys"/>
/// </summary>
[DataDefinition]
public sealed partial class ST14WalkRigBirth
{
    /// <summary>
    /// The second, then how hard she strains at it: 1 is a throe, less than 0 a deep breath before it
    /// </summary>
    [DataField(required: true)]
    public List<Vector2> Strain = new();

    /// <summary>
    /// The way of the bulge
    /// </summary>
    [DataField]
    public List<ST14WalkRigBulge> Bulge = new();
}

[DataDefinition]
public sealed partial class ST14WalkRigBulge
{
    [DataField(required: true)]
    public float Time;

    [DataField(required: true)]
    public Vector2 Place;

    [DataField(required: true)]
    public float Radius;

    [DataField]
    public float Strength;
}

/// <summary>
/// A leg: the thigh goes from the hip to the knee, the middle part from the knee to the top joint and the shin from there
/// to the foot. The foot steps, the other joints go along with it by their share of its way, like on a leg that turns
/// round the hip towards the viewer. The bones reach from joint to joint, so they get a little longer and shorter
/// </summary>
[DataDefinition]
public sealed partial class ST14WalkRigLeg
{
    /// <summary>
    /// 0 when the thigh is hidden behind the body
    /// </summary>
    [DataField]
    public int Thigh;

    /// <summary>
    /// 0 when it can not be told from the thigh
    /// </summary>
    [DataField]
    public int Middle;

    [DataField(required: true)]
    public int Shin;

    [DataField(required: true)]
    public Vector2 Hip;

    /// <summary>
    /// The same as the hip when it is not set
    /// </summary>
    [DataField]
    public Vector2? Knee;

    [DataField(required: true)]
    public Vector2 Top;

    [DataField(required: true)]
    public Vector2 Foot;

    /// <summary>
    /// The share of the way of the foot the knee and the top joint go. The rest of it they go with the body
    /// </summary>
    [DataField]
    public float KneeFollow;

    [DataField(required: true)]
    public float TopFollow;

    /// <summary>
    /// How far from its standing place the foot comes down, and how far from it it leaves the ground
    /// </summary>
    [DataField(required: true)]
    public Vector2 Front;

    [DataField(required: true)]
    public Vector2 Back;

    /// <summary>
    /// Pixels the foot rises while it is carried forward
    /// </summary>
    [DataField]
    public float Lift = 4f;

    /// <summary>
    /// The pictures of its parts are upright, from <see cref="StraightJoint"/> down, <see cref="StraightScale"/> times as
    /// fine as the sprite, and are drawn on the pixel grid of the sprite. For the thin black legs on the far side: a
    /// slanting line of pixels gets ragged when it is turned
    /// </summary>
    [DataField]
    public bool Straight;

    /// <summary>
    /// Share of the cycle this leg is ahead by, 0.5 for the other pair of legs
    /// </summary>
    [DataField]
    public float Phase;

    /// <summary>
    /// Where the joint nearer to the body is in the picture of a straight part
    /// </summary>
    public static readonly Vector2 StraightJoint = new(32f, 5f);

    public const float StraightScale = 2f;
}

/// <summary>
/// A small foot of one piece: it stands while the body goes over it, then it is carried forward
/// </summary>
[DataDefinition]
public sealed partial class ST14WalkRigFoot
{
    [DataField(required: true)]
    public int Part;

    /// <summary>
    /// Where the foot stands
    /// </summary>
    [DataField]
    public Vector2 Foot;

    /// <summary>
    /// Where the leg comes out of the body, it always points there. Without it the part is only carried to and fro, so
    /// one part can hold many small feet that step together
    /// </summary>
    [DataField]
    public Vector2? Hip;

    /// <summary>
    /// From its standing place the foot goes this far forward and as far back
    /// </summary>
    [DataField(required: true)]
    public Vector2 Reach;

    /// <summary>
    /// Pixels the foot rises while it is carried forward
    /// </summary>
    [DataField]
    public float Lift = 1f;

    /// <summary>
    /// Steps in one round of the bug
    /// </summary>
    [DataField]
    public int Rate = 1;

    /// <summary>
    /// Share of its step this foot is ahead by
    /// </summary>
    [DataField]
    public float Phase;
}

/// <summary>
/// How the flesh of a soft body flows. The ground holds it: everything here is in pixels at the top of the body and gets
/// less towards the ground
/// </summary>
[DataDefinition]
public sealed partial class ST14WalkRigFlesh
{
    /// <summary>
    /// How much each part goes with the flesh: 1 wholly, parts that are not here not at all
    /// </summary>
    [DataField(required: true)]
    public Dictionary<int, float> Soft = new();

    /// <summary>
    /// x of the middle of the body
    /// </summary>
    [DataField(required: true)]
    public float Middle;

    /// <summary>
    /// y of the ground
    /// </summary>
    [DataField(required: true)]
    public float Ground;

    [DataField(required: true)]
    public float Height;

    [DataField(required: true)]
    public float Width;

    /// <summary>
    /// The heave that runs through the body: how far it takes the flesh along and up
    /// </summary>
    [DataField]
    public Vector2 Heave;

    /// <summary>
    /// The share of a round the heave is behind by for each pixel to the right and each pixel up
    /// </summary>
    [DataField]
    public Vector2 HeaveLag;

    /// <summary>
    /// How far the body sways to the sides, and the share of a round its top is behind the ground by
    /// </summary>
    [DataField]
    public float Sway;

    [DataField]
    public float SwayLag;

    /// <summary>
    /// How far the body sinks under its own weight twice in a round
    /// </summary>
    [DataField]
    public float Squash;

    /// <summary>
    /// For each pixel the flesh is pressed down its sides go out by this much
    /// </summary>
    [DataField]
    public float Bulge;

    /// <summary>
    /// How far a standing bug leans to the front and back once in a round of its standing pose, and how far it sinks with
    /// each breath
    /// </summary>
    [DataField]
    public Vector2 Breath;
}
