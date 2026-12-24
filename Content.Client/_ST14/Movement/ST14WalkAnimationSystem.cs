using Content.Shared._ST14.CCVar;
using Content.Client.Inventory;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Wieldable.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Content.Shared.Tag;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Movement;

/// <summary>
/// People move their legs, arms and body while they walk and breathe while they stand, faster and deeper after a run.
/// Each client draws it for itself from how fast every person moves on its screen, so nothing is sent over the network
/// and other players do not jitter from prediction. The person is rigged like a cut-out doll: every 32x32 layer of it
/// gets the same <c>ST14Walk</c> shader, which turns the legs at the hip, knee and ankle and the arms at the shoulder
/// and elbow inside each layer, so the clothes go with the limbs under them, no sprite is redrawn and nothing leaves the
/// sprite. Held items, things hanging on the body and the bare chest only rise and fall with it. The steps follow the
/// footstep sounds: a foot touches the ground when one plays.
/// </summary>
public sealed partial class ST14WalkAnimationSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    private static readonly ProtoId<ShaderPrototype> WalkShader = "ST14Walk";
    private static readonly ProtoId<ShaderPrototype> DisplacedShader = "DisplacedDraw";
    private static readonly ProtoId<TagPrototype> FootstepSoundTag = "FootstepSound";

    /// <summary>
    /// Whether the atlas UV grows downwards with the rows of a frame
    /// </summary>
    private const float UvFlipY = -1f;

    /// <summary>
    /// Only layers of this size are moved, the shader knows where legs and arms are in it
    /// </summary>
    private static readonly Vector2i LayerSize = new(32, 32);

    /// <summary>
    /// Slower than the first speed, in tiles per second, one stands, from the second one on the steps are whole, see
    /// <see cref="StepShare"/>
    /// </summary>
    private const float StandSpeed = 0.3f;
    private const float StepSpeed = 1f;

    /// <summary>
    /// Faster than this share of the walking speed, a person runs
    /// </summary>
    private const float RunShare = 1.15f;

    /// <summary>
    /// A person who moved further in one frame was teleported
    /// </summary>
    private const float TeleportDistance = 2f;

    /// <summary>
    /// How fast the measured speed follows the real one. The bugs measure theirs the same way
    /// </summary>
    public const float SpeedSmoothing = 20f;

    private const float EaseRate = 7f;
    private const float FarShade = 0.65f;

    /// <summary>
    /// How much quicker than a plain swing the legs pass each other: 0 is a plain swing, more than 0.5 overshoots
    /// </summary>
    private const float PassQuickness = 0.4f;

    /// <summary>
    /// Pixels from the hip to the ground: the body goes down this much times one minus the cosine of the leg turn,
    /// so the foot on the ground stays on it
    /// </summary>
    private const float LegLength = 10f;

    /// <summary>
    /// The far foot follows the bent knee by this share, so it does not point down
    /// </summary>
    private const float FootFollow = 0.4f;

    /// <summary>
    /// The thigh of the leg carried forward rises by this share of its knee bend, so the knee leads the step
    /// </summary>
    private const float ThighFollow = 0.45f;

    /// <summary>
    /// Degrees the elbows are always bent seen from the side, and how much more the forward swing bends them
    /// </summary>
    private const float ElbowWalk = 12f;
    private const float ElbowRun = 20f;
    private const float ElbowSwing = 0.3f;

    /// <summary>
    /// Seen from the front an arm swinging forward turns in at the shoulder by this share of the side swing, and the
    /// forearm by the second share
    /// </summary>
    private const float FrontShoulder = 0.24f;
    private const float FrontElbow = 0.5f;

    /// <summary>
    /// Seen from the front or the back, pixels a hand rises when its arm swings away from the camera, and comes down
    /// when it swings towards it
    /// </summary>
    private const float HandAway = 2.5f;
    private const float HandToward = 1f;

    /// <summary>
    /// Seen from the back an arm swings more to the front, where the trunk covers it, than to the back
    /// </summary>
    private const float BackViewForward = 1.2f;
    private const float BackViewBackward = 0.35f;

    /// <summary>
    /// Seen from the back the forearm of an arm in front bends in by this share, so the hand goes behind the trunk
    /// </summary>
    private const float BackViewElbow = 1.6f;

    /// <summary>
    /// Seen from the front or the back, pixels between the foot ahead and the foot behind: the one further from the
    /// camera stands higher
    /// </summary>
    private const float FrontStrideWalk = 1.5f;
    private const float FrontStrideRun = 2f;

    /// <summary>
    /// How fast someone who has stopped begins to breathe, and how fast it is gone when they go, in shares of the whole
    /// breath a second
    /// </summary>
    private const float CalmRate = 1.5f;
    private const float StirRate = 6f;

    /// <summary>
    /// Breaths a second, calm and out of breath
    /// </summary>
    private const float BreathRateCalm = 0.3f;
    private const float BreathRateTired = 0.7f;

    /// <summary>
    /// Pixels the body sinks with a breath, calm and out of breath
    /// </summary>
    private const float BreathDepthCalm = 1f;
    private const float BreathDepthTired = 1.5f;

    /// <summary>
    /// Seconds of running until one is wholly out of breath, and seconds until that is over
    /// </summary>
    private const float TireTime = 12f;
    private const float RecoverTime = 7f;

    /// <summary>
    /// The first person begins to breathe here, each next one further by this share of a breath
    /// </summary>
    private const double BreathSpread = 0.618034;

    /// <summary>
    /// Share of a breath the head and the arms follow the body later by
    /// </summary>
    private const float HeadLag = 0.07f;
    private const float ArmLag = 0.1f;

    /// <summary>
    /// Degrees an empty arm goes out to the side when breathing in, seen from the front or the back, and forward when
    /// breathing out, seen from the side
    /// </summary>
    private const float BreathArmOut = 2.4f;
    private const float BreathArmForward = 1.6f;

    /// <summary>
    /// Layers that only rise and fall with the body: held items and things hanging on it
    /// </summary>
    private readonly HashSet<int> _heldLayers = new();

    /// <summary>
    /// Layers that step with the body, in drawing order: each gets an arm copy on top
    /// </summary>
    private readonly List<int> _walkLayers = new();

    /// <summary>
    /// Layers with a displacement map: the index of the layer to its key and the index of the map layer
    /// </summary>
    private readonly Dictionary<int, (object Key, int Map)> _displacedLayers = new();

    private const string ArmLayerKey = "st14-walk-arm-";

    /// <summary>
    /// Under each arm copy lies a layer that is not drawn but gives the copy its displacement map
    /// </summary>
    private const string ArmMapLayerKey = "st14-walk-arm-map-";
    private const string MapParameter = "displacementMap";
    private const string MapUvParameter = "displacementUV";

    /// <summary>
    /// Inventory slots whose things hang on the body and do not step with the legs
    /// </summary>
    private static readonly HashSet<string> RigidSlots = new()
    {
        "back", "suitstorage", "belt", "pocket1", "pocket2", "id", "neck", "capsule",
    };

    private bool _enabled;
    private float _legsWalk;
    private float _legsRun;
    private float _kneeWalk;
    private float _kneeRun;
    private float _armsWalk;
    private float _armsRun;
    private float _liftWalk;
    private float _liftRun;
    private float _cadence;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, ST14CVars.WalkAnimation, value => _enabled = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimLegsWalk, value => _legsWalk = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimLegsRun, value => _legsRun = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimKneeWalk, value => _kneeWalk = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimKneeRun, value => _kneeRun = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimArmsWalk, value => _armsWalk = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimArmsRun, value => _armsRun = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimLiftWalk, value => _liftWalk = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimLiftRun, value => _liftRun = value, true);
        Subs.CVar(_cfg, ST14CVars.WalkAnimCadence, value => _cadence = value, true);

        SubscribeLocalEvent<ST14WalkAnimationComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ST14WalkAnimationComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnStartup(Entity<ST14WalkAnimationComponent> ent, ref ComponentStartup args)
    {
        ent.Comp.Breath = (float) (ent.Owner.Id * BreathSpread % 1);
    }

    private void OnShutdown(Entity<ST14WalkAnimationComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            RemoveShader((ent, ent.Comp, sprite));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (frameTime <= 0f)
            return;

        var eyeRotation = _eye.CurrentEye.Rotation;
        var local = _player.LocalEntity;

        var query = EntityQueryEnumerator<HumanoidProfileComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite, out var xform))
        {
            if (!_enabled)
            {
                if (TryComp<ST14WalkAnimationComponent>(uid, out var old))
                    RemoveShader((uid, old, sprite));

                continue;
            }

            var walk = EnsureComp<ST14WalkAnimationComponent>(uid);
            Track((uid, walk, xform), frameTime, uid == local);

            // someone lying is drawn as always
            var walking = walk.Amount > 0f;
            if (!walking && !CanWalk(uid))
            {
                walk.Calm = 0f;
                RemoveShader((uid, walk, sprite));
                continue;
            }

            // Someone standing keeps the shader: it takes the same pixel in every layer, or a line of skin may show through
            // at the edge of the clothes
            ApplyShader((uid, walk, sprite), walking, out var rightHeld, out var leftHeld);

            // off the map are the people shown in windows, those may be drawn from another side than they face
            if (xform.MapID == MapId.Nullspace)
            {
                SetRest(walk);
                continue;
            }

            // A weapon held in both hands is carried steady: both arms stay still, it rises and falls with the body
            if (IsWielding(uid))
            {
                rightHeld = true;
                leftHeld = true;
            }

            SetPose(walk, sprite, xform, eyeRotation, walking, rightHeld, leftHeld);
        }
    }

    /// <summary>
    /// Measures how fast the person moves on this screen and moves its step on
    /// </summary>
    private void Track(Entity<ST14WalkAnimationComponent, TransformComponent> ent, float frameTime, bool isLocal)
    {
        var (uid, walk, xform) = ent;
        var position = xform.Coordinates;
        var last = walk.LastPosition;
        walk.LastPosition = position;

        // measured on the floor the person stands on: the floor of a flying ship moves too, but that is not walking
        var moved = 0f;
        if (last is { } previous && position.TryDistance(EntityManager, previous, out var way) && way <= TeleportDistance)
            moved = way;

        walk.Speed += (moved / frameTime - walk.Speed) * MathF.Min(1f, frameTime * SpeedSmoothing);

        var steps = CanWalk(uid) ? StepShare(walk.Speed) : 0f;
        var ease = frameTime * EaseRate;
        walk.Amount += Math.Clamp(steps - walk.Amount, -ease, ease);

        walk.Tired = Math.Clamp(walk.Tired + frameTime * (steps > 0f && walk.Sprinting ? 1f / TireTime : -1f / RecoverTime), 0f, 1f);
        walk.Breath = (walk.Breath + frameTime * MathHelper.Lerp(BreathRateCalm, BreathRateTired, walk.Tired)) % 1f;
        walk.Calm = Math.Clamp(walk.Calm + frameTime * (steps > 0f ? -StirRate : CalmRate), 0f, 1f);

        if (steps <= 0f)
            return;

        var mobMover = CompOrNull<MobMoverComponent>(uid);
        var walkDistance = mobMover?.StepSoundMoveDistanceWalking ?? 1.5f;
        var runDistance = mobMover?.StepSoundMoveDistanceRunning ?? 2f;

        if (isLocal && TryComp<InputMoverComponent>(uid, out var mover))
        {
            walk.Sprinting = mover.Sprinting;

            // The own steps follow the footstep sounds exactly: a sound plays when the counter wraps. Without
            // footsteps the counter stands still, then the steps are counted here like for everyone else
            if (mobMover != null && MathHelper.CloseTo(_cadence, 1f) && _tags.HasTag(uid, FootstepSoundTag))
            {
                var needed = walk.Sprinting ? runDistance : walkDistance;
                var fraction = Math.Clamp(mobMover.StepSoundDistance / needed, 0f, 1f);
                var parity = MathF.Floor(walk.Phase);
                if (fraction < walk.LastStepFraction - 0.5f)
                    parity = 1f - parity;

                walk.LastStepFraction = fraction;
                walk.Phase = parity + fraction;
                return;
            }
        }
        else
        {
            // The sprint key of others is not known here, running is told apart by speed
            var walkSpeed = CompOrNull<MovementSpeedModifierComponent>(uid)?.CurrentWalkSpeed ?? 2.5f;
            walk.Sprinting = walk.Speed > walkSpeed * RunShare;
        }

        var stepLength = (walk.Sprinting ? runDistance : walkDistance) / MathF.Max(0.1f, _cadence);
        walk.Phase = (walk.Phase + moved / stepLength) % 2f;
    }

    private bool IsWielding(EntityUid uid)
    {
        if (!TryComp<HandsComponent>(uid, out var hands))
            return false;

        foreach (var held in _hands.EnumerateHeld((uid, hands)))
        {
            if (TryComp<WieldableComponent>(held, out var wieldable) && wieldable.Wielded)
                return true;
        }

        return false;
    }

    /// <summary>
    /// How whole the steps are at this speed: 0 standing, 1 walking. In between they are shorter, so who stops puts the
    /// legs down while still sliding and does not freeze in the middle of a step
    /// </summary>
    public static float StepShare(float speed)
    {
        return Math.Clamp((speed - StandSpeed) / (StepSpeed - StandSpeed), 0f, 1f);
    }

    private bool CanWalk(EntityUid uid)
    {
        return _mobState.IsAlive(uid) && !_standing.IsDown(uid);
    }

    private static void SetRest(ST14WalkAnimationComponent walk)
    {
        Rest(walk.Shader!);
        Rest(walk.ItemShader!);
        foreach (var displaced in walk.Displaced.Values)
        {
            Rest(displaced.Shader);
        }

        static void Rest(ShaderInstance shader)
        {
            shader.SetParameter("mode", 2f);
            shader.SetParameter("mirror", 0f);
            shader.SetParameter("bob", 0f);
            shader.SetParameter("uvFlipY", UvFlipY);
        }
    }

    private void SetPose(ST14WalkAnimationComponent walk, SpriteComponent sprite, TransformComponent xform,
        Angle eyeRotation, bool walking, bool rightHeld, bool leftHeld)
    {
        if (walk.Shader is not { } shader || walk.ItemShader is not { } itemShader || walk.ArmShader is not { } armShader)
            return;

        // The layers and their arm copies share the pose
        void Set(string name, float value)
        {
            shader.SetParameter(name, value);
            armShader.SetParameter(name, value);
            foreach (var displaced in walk.Displaced.Values)
            {
                displaced.Shader.SetParameter(name, value);
                displaced.ArmShader.SetParameter(name, value);
            }
        }

        void SetMode(float mode)
        {
            if (!walking)
                mode = 4f;

            shader.SetParameter("mode", mode);
            armShader.SetParameter("mode", 3f);
            foreach (var displaced in walk.Displaced.Values)
            {
                displaced.Shader.SetParameter("mode", displaced.Rigid ? 2f : mode);
                displaced.ArmShader.SetParameter("mode", 3f);
            }
        }

        var dir = GetDirection(sprite, _transform.GetWorldRotation(xform) + eyeRotation);

        var amount = walk.Amount;
        var run = walk.Sprinting;
        var swing = MathF.Sin(MathF.PI * walk.Phase);
        var reach = MathF.Cos(MathF.PI * walk.Phase);

        // The legs stay apart longer and pass each other quicker, so the boots do not lie on each other
        reach *= 1f + PassQuickness * (1f - reach * reach);

        // The near leg (seen from the side) or the leg in the left half of the frame is ahead while reach is
        // positive and is carried forward, knee bent, while swing is negative
        var leg = Deg(run ? _legsRun : _legsWalk) * amount * reach;
        var knee = Deg(run ? _kneeRun : _kneeWalk) * amount;
        var arm = Deg(run ? _armsRun : _armsWalk) * amount * reach;
        var bob = LegLength * (1f - MathF.Cos(leg));

        // A breath goes over the end of the last step and the beginning of the first one, so nothing snaps
        var calm = walk.Calm * walk.Calm * (3f - 2f * walk.Calm);
        var depth = calm * MathHelper.Lerp(BreathDepthCalm, BreathDepthTired, walk.Tired);
        var breath = depth * Wave(walk.Breath);
        var armBreath = depth * Wave(walk.Breath - ArmLag);
        bob += breath;

        Set("bob", bob);
        Set("head", depth * Wave(walk.Breath - HeadLag) - breath);
        Set("farShade", FarShade);
        Set("uvFlipY", UvFlipY);
        Set("mirror", dir == Direction.West ? 1f : 0f);

        itemShader.SetParameter("mode", 2f);
        itemShader.SetParameter("mirror", 0f);
        itemShader.SetParameter("bob", bob);
        itemShader.SetParameter("uvFlipY", UvFlipY);

        if (dir is Direction.East or Direction.West)
        {
            // The near side is the right one facing east and the left one facing west. An arm that holds something
            // stays still, an empty one swings against the leg on its side
            var nearHeld = dir == Direction.East ? rightHeld : leftHeld;
            var farHeld = dir == Direction.East ? leftHeld : rightHeld;
            var kneeA = knee * MathF.Max(0f, -swing);
            var kneeB = knee * MathF.Max(0f, swing);
            var elbow = Deg(run ? ElbowRun : ElbowWalk) * amount;
            var armA = nearHeld ? 0f : Deg(BreathArmForward) * armBreath - arm;
            var armB = farHeld ? 0f : arm;

            SetMode(1f);
            Set("sideView", 1f);
            Set("freeA", nearHeld ? 0f : 1f);
            Set("freeB", 0f);
            Set("legA", leg + kneeA * ThighFollow);
            Set("kneeA", kneeA);
            Set("footA", kneeA * FootFollow);
            Set("legB", -leg + kneeB * ThighFollow);
            Set("kneeB", kneeB);
            Set("footB", kneeB * FootFollow);
            Set("armA", armA);
            Set("elbowA", nearHeld ? 0f : elbow + MathF.Max(0f, armA) * ElbowSwing);
            Set("armB", armB);
            Set("elbowB", farHeld ? 0f : elbow + MathF.Max(0f, armB) * ElbowSwing);
            Set("liftA", 0f);
            Set("liftB", 0f);
            Set("handA", 0f);
            Set("handB", 0f);
            Set("coveredA", 0f);
            Set("coveredB", 0f);
            return;
        }

        // Seen from the front or the back the legs take turns to lift, and an arm swinging forward turns in towards
        // the body. Seen from the front the right hand is on the left of the frame, seen from the back on the right
        var lift = (run ? _liftRun : _liftWalk) * amount;
        var stride = (run ? FrontStrideRun : FrontStrideWalk) * amount * 0.5f;
        var (heldA, heldB) = dir == Direction.North ? (leftHeld, rightHeld) : (rightHeld, leftHeld);
        var fromBack = dir == Direction.North;
        var forwardShare = fromBack ? BackViewForward : 1f;
        var backwardShare = fromBack ? BackViewBackward : 1f;
        var shareA = reach > 0f ? forwardShare : backwardShare;
        var shareB = reach < 0f ? forwardShare : backwardShare;
        var shoulder = arm * FrontShoulder;
        var open = Deg(BreathArmOut) * (depth - armBreath);
        var forearm = MathF.Abs(arm) * (fromBack ? BackViewElbow : FrontElbow);

        SetMode(0f);
        Set("sideView", 0f);
        Set("freeA", heldA ? 0f : 1f);
        Set("freeB", heldB ? 0f : 1f);
        Set("armA", heldA ? 0f : shoulder * shareA - open);
        Set("elbowA", heldA || reach <= 0f ? 0f : forearm);
        Set("armB", heldB ? 0f : shoulder * shareB + open);
        Set("elbowB", heldB || reach >= 0f ? 0f : -forearm);
        Set("coveredA", fromBack && reach > 0f ? 1f : 0f);
        Set("coveredB", fromBack && reach < 0f ? 1f : 0f);

        // An arm swinging forward goes away from the camera seen from the back and comes towards it seen from the
        // front: away its hand rises, towards it the hand comes down a little
        var forward = amount * reach;
        var away = dir == Direction.North ? 1f : -1f;
        Set("handA", heldA ? 0f : HandShift(forward * away * (reach > 0f ? 1f : backwardShare)));
        Set("handB", heldB ? 0f : HandShift(-forward * away * (reach < 0f ? 1f : backwardShare)));

        // The legs go against the arms on their side
        Set("liftA", stride * (1f - reach * away) + lift * MathF.Max(0f, swing));
        Set("liftB", stride * (1f + reach * away) + lift * MathF.Max(0f, -swing));
        Set("legA", 0f);
        Set("legB", 0f);
        Set("kneeA", 0f);
        Set("kneeB", 0f);
        Set("footA", 0f);
        Set("footB", 0f);
    }

    /// <summary>
    /// Pixels the hand moves down for a swing away from the camera (positive) or towards it (negative)
    /// </summary>
    private static float HandShift(float away)
    {
        return away > 0f ? -HandAway * away : -HandToward * away;
    }

    /// <summary>
    /// The one of the four sides a sprite turned by this angle on the screen is drawn from
    /// </summary>
    public static Direction GetDirection(SpriteComponent sprite, Angle rotation)
    {
        if (sprite.EnableDirectionOverride)
            return sprite.DirectionOverride;

        return SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, rotation.Reduced().FlipPositive()) switch
        {
            RsiDirection.North => Direction.North,
            RsiDirection.East => Direction.East,
            RsiDirection.West => Direction.West,
            _ => Direction.South,
        };
    }

    /// <summary>
    /// From 0 to 1 and back in one turn
    /// </summary>
    private static float Wave(float turns)
    {
        return 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * turns);
    }

    private static float Deg(float degrees)
    {
        return degrees * MathF.PI / 180f;
    }

    /// <summary>
    /// Gives the walk shader to every layer that has no shader of its own, the item shader to held and hanging items, and tells
    /// which hands hold something. The arm copies are there only while the person walks
    /// </summary>
    private void ApplyShader(Entity<ST14WalkAnimationComponent, SpriteComponent> ent, bool walking, out bool rightHeld, out bool leftHeld)
    {
        var (uid, walk, sprite) = ent;
        walk.Shader ??= ProtoMan.Index(WalkShader).InstanceUnique();
        walk.ItemShader ??= ProtoMan.Index(WalkShader).InstanceUnique();
        walk.ArmShader ??= ProtoMan.Index(WalkShader).InstanceUnique();

        rightHeld = false;
        leftHeld = false;
        _heldLayers.Clear();

        if (TryComp<HandsComponent>(uid, out var hands))
        {
            foreach (var (location, keys) in hands.RevealedLayers)
            {
                if (keys.Count == 0)
                    continue;

                rightHeld |= location == HandLocation.Right;
                leftHeld |= location == HandLocation.Left;

                foreach (var key in keys)
                {
                    if (_sprite.LayerMapTryGet((uid, sprite), key, out var held, false))
                        _heldLayers.Add(held);
                }
            }
        }

        // The bare chest of someone walking stays whole: seen from the side the near arm lies over it, and the arm is a
        // layer of its own
        if (walking && _sprite.LayerMapTryGet((uid, sprite), HumanoidVisualLayers.Chest, out var chest, false))
            _heldLayers.Add(chest);

        // Guns on the back or in the suit storage, the backpack and the belt hang on the body, not on the legs
        if (TryComp<InventorySlotsComponent>(uid, out var slots))
        {
            foreach (var (slot, keys) in slots.VisualLayerKeys)
            {
                if (!RigidSlots.Contains(slot))
                    continue;

                foreach (var key in keys)
                {
                    if (_sprite.LayerMapTryGet((uid, sprite), key, out var worn, false))
                        _heldLayers.Add(worn);
                }
            }
        }

        FindDisplaced((uid, walk, sprite));

        _walkLayers.Clear();
        var index = 0;
        foreach (var spriteLayer in sprite.AllLayers)
        {
            var rigid = _heldLayers.Contains(index);
            var want = rigid ? walk.ItemShader : walk.Shader;
            var displaced = _displacedLayers.TryGetValue(index, out var map) ? walk.Displaced[map.Key] : null;
            if (displaced != null)
            {
                displaced.Rigid = rigid;
                want = displaced.Shader;
            }

            if (spriteLayer is SpriteComponent.Layer layer &&
                layer.Shader != walk.ArmShader &&
                layer.CopyToShaderParameters == null &&
                layer.PixelSize == LayerSize &&
                (layer.Shader == null && layer.ShaderPrototype == null || displaced != null || IsOurs(walk, layer.Shader)))
            {
                if (layer.Shader != want)
                    sprite.LayerSetShader(index, want, WalkShader.Id);

                if (!rigid)
                    _walkLayers.Add(index);
            }

            index++;
        }

        walk.Applied = true;
        if (walking)
            SyncArmLayers((uid, walk, sprite));
        else
            RemoveArmLayers((uid, walk, sprite));
    }

    /// <summary>
    /// Finds the layers with a displacement map: such a layer has a shader of its own that would keep it from
    /// stepping, so the walk shader takes the map over
    /// </summary>
    private void FindDisplaced(Entity<ST14WalkAnimationComponent, SpriteComponent> ent)
    {
        var (uid, walk, sprite) = ent;
        _displacedLayers.Clear();

        var index = -1;
        foreach (var spriteLayer in sprite.AllLayers)
        {
            index++;
            if (spriteLayer is not SpriteComponent.Layer { CopyToShaderParameters: { } copy } ||
                copy.ParameterTexture != MapParameter ||
                !sprite.LayerMapTryGet(copy.LayerKey, out var target) ||
                !_sprite.TryGetLayer((uid, sprite), target, out var layer, false) ||
                layer.ShaderPrototype != DisplacedShader &&
                !(walk.Displaced.TryGetValue(copy.LayerKey, out var known) && layer.Shader == known.Shader))
            {
                continue;
            }

            if (!walk.Displaced.ContainsKey(copy.LayerKey))
            {
                var proto = ProtoMan.Index(WalkShader);
                var added = new ST14WalkDisplacedLayer(proto.InstanceUnique(), proto.InstanceUnique());
                added.Shader.SetParameter("displaced", 1f);
                added.ArmShader.SetParameter("displaced", 1f);
                walk.Displaced.Add(copy.LayerKey, added);
            }

            _displacedLayers[target] = (copy.LayerKey, index);
        }
    }

    /// <summary>
    /// Keeps one arm copy on top of the sprite for every layer that steps with the body, looking the same as it
    /// </summary>
    private void SyncArmLayers(Entity<ST14WalkAnimationComponent, SpriteComponent> ent)
    {
        var (uid, walk, sprite) = ent;
        var entity = (uid, sprite);

        while (walk.ArmLayers > _walkLayers.Count)
        {
            RemoveArmLayer(ent);
        }

        while (walk.ArmLayers < _walkLayers.Count)
        {
            var map = _sprite.AddLayer(entity, new SpriteComponent.Layer(sprite)
            {
                CopyToShaderParameters = new SpriteComponent.CopyToShaderParameters(ArmLayerKey + walk.ArmLayers)
                {
                    ParameterTexture = MapParameter,
                    ParameterUV = MapUvParameter,
                },
            });
            _sprite.LayerSetVisible(entity, map, false);
            _sprite.LayerMapSet(entity, ArmMapLayerKey + walk.ArmLayers, map);

            var copy = _sprite.AddLayer(entity, new SpriteComponent.Layer(sprite));
            _sprite.LayerMapSet(entity, ArmLayerKey + walk.ArmLayers, copy);
            sprite.LayerSetShader(copy, walk.ArmShader!, WalkShader.Id);
            walk.ArmLayers++;
        }

        for (var i = 0; i < _walkLayers.Count; i++)
        {
            if (!_sprite.LayerMapTryGet(entity, ArmLayerKey + i, out var copyIndex, false) ||
                !_sprite.TryGetLayer(entity, copyIndex, out var copy, false) ||
                !_sprite.TryGetLayer(entity, _walkLayers[i], out var source, false))
            {
                continue;
            }

            var shader = walk.ArmShader!;
            SpriteComponent.Layer? sourceMap = null;
            if (_displacedLayers.TryGetValue(_walkLayers[i], out var displaced) &&
                _sprite.TryGetLayer(entity, displaced.Map, out sourceMap, false))
            {
                shader = walk.Displaced[displaced.Key].ArmShader;
            }

            if (_sprite.LayerMapTryGet(entity, ArmMapLayerKey + i, out var mapIndex, false) &&
                _sprite.TryGetLayer(entity, mapIndex, out var map, false))
            {
                if (sourceMap != null && (map.RSI != sourceMap.RSI || map.State != sourceMap.State))
                    _sprite.LayerSetRsi(entity, mapIndex, sourceMap.RSI, sourceMap.State);

                if (map.Visible != (sourceMap != null))
                    _sprite.LayerSetVisible(entity, mapIndex, sourceMap != null);
            }

            if (copy.RSI != source.RSI || copy.State != source.State)
                _sprite.LayerSetRsi(entity, copyIndex, source.RSI, source.State);

            if (copy.Texture != source.Texture)
                _sprite.LayerSetTexture(entity, copyIndex, source.Texture);

            if (copy.Color != source.Color)
                _sprite.LayerSetColor(entity, copyIndex, source.Color);

            if (copy.Visible != source.Visible)
                _sprite.LayerSetVisible(entity, copyIndex, source.Visible);

            if (copy.Offset != source.Offset)
                _sprite.LayerSetOffset(entity, copyIndex, source.Offset);

            if (copy.Scale != source.Scale)
                _sprite.LayerSetScale(entity, copyIndex, source.Scale);

            if (copy.DirOffset != source.DirOffset)
                _sprite.LayerSetDirOffset(entity, copyIndex, source.DirOffset);

            if (copy.Shader != shader)
                sprite.LayerSetShader(copyIndex, shader, WalkShader.Id);
        }
    }

    private void RemoveArmLayers(Entity<ST14WalkAnimationComponent, SpriteComponent> ent)
    {
        while (ent.Comp1.ArmLayers > 0)
        {
            RemoveArmLayer(ent);
        }
    }

    private void RemoveArmLayer(Entity<ST14WalkAnimationComponent, SpriteComponent> ent)
    {
        var (uid, walk, sprite) = ent;
        walk.ArmLayers--;
        _sprite.RemoveLayer((uid, sprite), ArmMapLayerKey + walk.ArmLayers, false);
        _sprite.RemoveLayer((uid, sprite), ArmLayerKey + walk.ArmLayers, false);
    }

    private static bool IsOurs(ST14WalkAnimationComponent walk, ShaderInstance? shader)
    {
        return shader != null && (shader == walk.Shader || shader == walk.ItemShader);
    }

    private void RemoveShader(Entity<ST14WalkAnimationComponent, SpriteComponent> ent)
    {
        var (uid, walk, sprite) = ent;
        RemoveArmLayers(ent);
        if (!walk.Applied)
            return;

        var index = 0;
        foreach (var spriteLayer in sprite.AllLayers)
        {
            if (spriteLayer is SpriteComponent.Layer layer && IsOurs(walk, layer.Shader))
                sprite.LayerSetShader(index, null, null);

            index++;
        }

        // Clothes with a displacement map get back the shader that only fits them to the body
        foreach (var (key, displaced) in walk.Displaced)
        {
            if (sprite.LayerMapTryGet(key, out var fitted) &&
                _sprite.TryGetLayer((uid, sprite), fitted, out var layer, false) &&
                layer.Shader == displaced.Shader)
            {
                sprite.LayerSetShader(fitted, DisplacedShader.Id);
            }
        }

        walk.Applied = false;
    }
}
