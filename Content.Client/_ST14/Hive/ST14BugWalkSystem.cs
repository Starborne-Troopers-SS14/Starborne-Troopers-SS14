using System.Numerics;
using Content.Client._ST14.Movement;
using Content.Client.DamageState;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Throwing;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Hive;

/// <summary>
/// Bugs move their legs and claws while they walk. Like with people, each client draws it for itself from how fast the
/// bug moves on its screen. The sprite is turned part by part in the <c>ST14BugWalk</c> shader after the joints of
/// <see cref="ST14WalkRigPrototype"/>: the feet step over the ground and the joints of a leg go along with its foot.
/// Two legs across from each other step together, a pair comes down when a footstep sound plays. A soft body also flows:
/// a heave runs through its flesh, and the flesh does not keep up when the bug starts, stops or turns. A bug that stands
/// breathes, moves its claws and looks about. The queen does not walk: she breathes and moves her arms, and strains when
/// she lays a larva
/// </summary>
public sealed partial class ST14BugWalkSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private static readonly ProtoId<ShaderPrototype> WalkShader = "ST14BugWalk";

    /// <summary>
    /// How many parts the shader knows
    /// </summary>
    public const int Parts = 24;

    /// <summary>
    /// How many swells the shader knows
    /// </summary>
    public const int Swells = 6;

    /// <summary>
    /// In the pictures of the bugs that carry larvae or have a proboscis this column is the larva and the next one the
    /// proboscis, so they have no more parts than that
    /// </summary>
    private const int RiderColumn = 20;

    /// <summary>
    /// How the shader draws a part: on the pixel grid of the sprite, on both halves of it, or without the swells
    /// </summary>
    private const float KindGrid = 1f;
    private const float KindTwin = 2f;
    private const float KindUnswollen = 3f;

    /// <summary>
    /// The layers are drawn this much larger while the shader is on, the same number as ROOM in the shader
    /// </summary>
    public const float Room = 1.4f;

    /// <summary>
    /// Share of the cycle the body is behind the legs by
    /// </summary>
    private const float BodyLag = 0.05f;

    /// <summary>
    /// A bug that moved further in one frame was teleported
    /// </summary>
    private const float TeleportDistance = 2f;

    private const float EaseRate = 7f;

    /// <summary>
    /// How fast a bug that has stopped gets into its standing pose, and how fast it leaves it to go, in shares of the
    /// whole pose a second
    /// </summary>
    private const float CalmRate = 1.2f;
    private const float StirRate = 6f;

    /// <summary>
    /// The first bug begins to breathe here, each next one further by this share of a round
    /// </summary>
    private const double RestSpread = 0.618034;

    /// <summary>
    /// The flesh of a soft body never gets further from its place than this share of the sprite
    /// </summary>
    private const float MaxSlosh = 0.052f;

    /// <summary>
    /// Flesh that is nearer to its place than this, in tiles, and slower, in tiles per second, has calmed down
    /// </summary>
    private const float CalmSlosh = 0.001f;
    private const float CalmSloshSpeed = 0.02f;

    /// <summary>
    /// The swinging is counted in steps no longer than this, in seconds
    /// </summary>
    private const float SloshStep = 0.01f;

    /// <summary>
    /// How fast the legs are drawn to the footstep sounds
    /// </summary>
    private const float SoundPull = 4f;

    /// <summary>
    /// Share of the cycle a foot is on the ground, walking and running
    /// </summary>
    private const float StandWalk = 0.5f;
    private const float StandRun = 0.4f;

    /// <summary>
    /// A part smaller than this is not drawn
    /// </summary>
    private const float MinScale = 0.02f;

    private bool _enabled;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, ST14CVars.WalkAnimation, value => _enabled = value, true);
        SubscribeLocalEvent<ST14BugWalkVisualsComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ST14BugWalkVisualsComponent, ComponentShutdown>(OnShutdown);

        // after the footsteps have counted the way of this frame
        UpdatesAfter.Add(typeof(ST14BugFootstepSystem));
    }

    private void OnStartup(Entity<ST14BugWalkVisualsComponent> ent, ref ComponentStartup args)
    {
        ent.Comp.Rest = (float) (ent.Owner.Id * RestSpread % 1);
    }

    private void OnShutdown(Entity<ST14BugWalkVisualsComponent> ent, ref ComponentShutdown args)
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
        var query = EntityQueryEnumerator<ST14BugWalkComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var bug, out var sprite, out var xform))
        {
            if (!ProtoMan.Resolve(bug.Rig, out var rig))
                continue;

            var walk = EnsureComp<ST14BugWalkVisualsComponent>(uid);
            Track((uid, walk, xform), rig, frameTime);

            // A standing bug is drawn from the parts too, so nothing changes in the picture when it starts to walk.
            // The corpse is another picture, it must not get the pose. Off the map are the bugs shown in windows: the
            // larger layers would make them smaller there
            if (!_enabled || xform.MapID == MapId.Nullspace || !_mobState.IsAlive(uid))
            {
                walk.Amount = 0f;
                walk.Calm = 0f;
                walk.Slosh = Vector2.Zero;
                walk.SloshSpeed = Vector2.Zero;
                RemoveShader((uid, walk, sprite));
                continue;
            }

            var direction = rig.Views.Count == 1
                ? Direction.South
                : ST14WalkAnimationSystem.GetDirection(sprite, _transform.GetWorldRotation(xform) + eyeRotation);
            if (!rig.Views.TryGetValue(direction == Direction.West ? Direction.East : direction, out var view))
                continue;

            ApplyShader((uid, walk, sprite), rig);
            SetPose(walk, rig, view, direction, eyeRotation);

            var rides = _sprite.LayerMapTryGet((uid, sprite), DamageStateVisualLayers.Base, out var body, false) &&
                        _sprite.LayerGetRsiState((uid, sprite), body).Name is { } state &&
                        rig.RiderStates.Contains(state);
            walk.Shader!.SetParameter("rider", rides ? (float) view.Rider : 0f);
            walk.TubeShader?.SetParameter("rider", rides ? (float) view.Rider : 0f);
            walk.TubeShader?.SetParameter("tube", (float) view.Tube);
        }
    }

    /// <summary>
    /// Measures how fast the bug moves on this screen and moves its legs on
    /// </summary>
    private void Track(Entity<ST14BugWalkVisualsComponent, TransformComponent> ent, ST14WalkRigPrototype rig, float frameTime)
    {
        var (uid, walk, xform) = ent;
        if (rig.Idle > 0f)
        {
            walk.Amount = MathF.Min(1f, walk.Amount + frameTime * rig.Ease);
            walk.Cycle = (walk.Cycle + frameTime * rig.Idle) % 1f;
            walk.Birth += frameTime;
            return;
        }

        var way = Vector2.Zero;
        if (walk.LastPosition is { } last && last.IsValid(EntityManager))
        {
            // the place it stood at may have moved too, with the ship the bug stands on: that is not walking
            var from = _transform.ToMapCoordinates(last);
            var to = _transform.ToMapCoordinates(xform.Coordinates);
            if (from.MapId == to.MapId)
                way = to.Position - from.Position;

            if (way.Length() > TeleportDistance)
                way = Vector2.Zero;
        }

        var moved = way.Length();
        walk.LastPosition = xform.Coordinates;
        walk.Speed += (moved / frameTime - walk.Speed) * MathF.Min(1f, frameTime * ST14WalkAnimationSystem.SpeedSmoothing);

        // a bug in a leap does not touch the ground
        var leaps = HasComp<ThrownItemComponent>(uid);
        var steps = leaps ? 0f : ST14WalkAnimationSystem.StepShare(walk.Speed);
        var ease = frameTime * rig.Ease;
        walk.Amount += Math.Clamp(steps - walk.Amount, -ease, ease);
        walk.Calm = Math.Clamp(walk.Calm + frameTime * (leaps || steps > 0f ? -StirRate : CalmRate), 0f, 1f);
        walk.Rest = (walk.Rest + frameTime * rig.Rest) % 1f;

        if (rig.Slosh > 0f)
            Slosh(walk, rig, way, frameTime);

        if (steps <= 0f || !TryComp<ST14BugFootstepsComponent>(uid, out var sounds))
            return;

        // the same way the footsteps tell running from walking
        var walkSpeed = CompOrNull<MovementSpeedModifierComponent>(uid)?.CurrentWalkSpeed ?? 2.5f;
        var running = walk.Speed > walkSpeed * 1.15f;
        walk.Run = Math.Clamp(walk.Run + (running ? frameTime : -frameTime) * EaseRate, 0f, 1f);

        if (moved > 0.001f)
        {
            var ahead = Vector2.Dot(way / moved, _transform.GetWorldRotation(xform).ToWorldVec());
            walk.Backwards = ahead < (walk.Backwards ? 0f : -0.3f);
        }

        // The legs go on with the way itself and are only drawn to the footstep sounds, so nothing jumps when the
        // bug starts to run and the next sound is suddenly further away
        var needed = running ? sounds.RunDistance : sounds.WalkDistance;
        var side = walk.Backwards ? -1f : 1f;
        var cycle = walk.Cycle + side * moved / needed * rig.CyclesPerSound;
        var off = side * sounds.Distance / needed * rig.CyclesPerSound - cycle;
        off -= MathF.Round(off);
        cycle += off * MathF.Min(1f, frameTime * SoundPull);
        walk.Cycle = cycle - MathF.Floor(cycle);
    }

    /// <summary>
    /// The flesh is a weight on a spring: the bug goes from under it, then it catches up and swings past
    /// </summary>
    private static void Slosh(ST14BugWalkVisualsComponent walk, ST14WalkRigPrototype rig, Vector2 way, float frameTime)
    {
        var velocity = way / frameTime;
        var rate = 2f * MathF.PI * rig.SloshRate;
        var time = MathF.Min(frameTime, 0.1f);
        var steps = (int) MathF.Ceiling(time / SloshStep);
        var step = time / steps;
        for (var i = 0; i < steps; i++)
        {
            var pull = -walk.Slosh * rate * rate - (walk.SloshSpeed - velocity) * 2f * rig.SloshDamping * rate;
            walk.SloshSpeed += pull * step;
            walk.Slosh += (walk.SloshSpeed - velocity) * step;
        }

        // a jerk of the connection must not leave it swinging for long
        var limit = MaxSlosh * rig.Size / EyeManager.PixelsPerMeter / rig.Slosh;
        if (walk.Slosh.Length() > limit)
            walk.Slosh *= limit / walk.Slosh.Length();

        // calm flesh lies exactly in its place, so a standing bug is not redrawn a hair off
        if (way == Vector2.Zero &&
            walk.Slosh.LengthSquared() < CalmSlosh * CalmSlosh &&
            walk.SloshSpeed.LengthSquared() < CalmSloshSpeed * CalmSloshSpeed)
        {
            walk.Slosh = Vector2.Zero;
            walk.SloshSpeed = Vector2.Zero;
        }
    }

    private void SetPose(ST14BugWalkVisualsComponent walk, ST14WalkRigPrototype rig, ST14WalkRigView view, Direction direction,
        Angle eyeRotation)
    {
        var cycle = walk.Cycle;
        var amount = walk.Amount;
        var pose = walk.Pose;

        // the walk fades out and the standing pose in, there is no moment when one is swapped for the other
        var calm = walk.Calm * walk.Calm * (3f - 2f * walk.Calm);
        var breath = new Vector2(0f, rig.Breath * Wave(walk.Rest * rig.Breaths) * calm);

        for (var i = 1; i <= Parts; i++)
        {
            SetPart(pose, i, 0f, Vector2.Zero, Vector2.Zero, Vector2.One);
            walk.Kind[i - 1] = view.Twins.Contains(i) ? KindTwin : view.Unswollen.Contains(i) ? KindUnswollen : 0f;
        }

        // she who never walks has only one round, and it is the one she breathes in
        if (rig.Idle > 0f)
            SetSwells(walk, view, cycle, amount);
        else
            SetSwells(walk, view, walk.Rest, calm);

        if (view.Flesh is { } flesh)
            SetFlesh(walk, rig, flesh, calm, direction, eyeRotation);

        // lowest while the feet pass each other
        var step = new Vector2(0f, rig.Bob * Wave((cycle - BodyLag) * 2f) * amount);
        var bob = step + breath;
        if (view.Body != 0)
            SetPart(pose, view.Body, 0f, Vector2.Zero, bob, Vector2.One);

        foreach (var swaying in view.Swaying)
        {
            var turns = cycle * swaying.Rate - swaying.Lag;
            var wave = Wave(turns);
            var strain = GetStrain(walk, view, swaying.StrainLag);
            var angle = MathHelper.Lerp(swaying.Angle.X, swaying.Angle.Y, wave) * amount + swaying.Strain * strain;
            var move = swaying.Move * (wave * 2f - 1f) * amount + swaying.StrainMove * strain;
            var scale = Vector2.One;
            if (swaying.Keys.Count > 0)
            {
                var time = walk.Birth ?? 0f;
                angle += Curve(swaying.Keys, static key => key.Time, static key => new Vector2(key.Angle, 0f), time).X;
                move += Curve(swaying.Keys, static key => key.Time, static key => key.Move, time);
                scale = Curve(swaying.Keys, static key => key.Time, static key => key.Scale, time);
            }

            if (swaying.Rest is { } rest)
            {
                var there = Twitch(walk.Rest * rest.Rate - rest.Lag, rest.Share);
                angle += MathHelper.Lerp(rest.Angle.X, rest.Angle.Y, there) * calm;
                move += rest.Move * there * calm;
            }

            angle *= MathF.PI / 180f;
            var place = swaying.Pivot + bob + move;

            // a part on another one goes along with its turn
            if (swaying.Parent != 0)
            {
                var parent = walk.Turns[swaying.Parent];
                place = parent.Place + Turn(swaying.Pivot + move - parent.Pivot, parent.Angle);
                angle += parent.Angle;
            }

            walk.Turns[swaying.Part] = (angle, swaying.Pivot, place);
            SetPart(pose, swaying.Part, angle, swaying.Pivot, place, scale);
        }

        var hips = step;
        if (view.Pelvis != 0)
        {
            hips = new Vector2(0f, rig.Bob * Wave(cycle * 2f) * amount);
            SetPart(pose, view.Pelvis, 0f, Vector2.Zero, hips + breath, Vector2.One);
        }

        foreach (var leg in view.Legs)
        {
            SetLeg(walk, leg, rig.RunStride, hips, breath);
        }

        foreach (var foot in view.Feet)
        {
            var (ahead, up) = Step((cycle * foot.Rate + foot.Phase) % 1f, walk.Run);
            ahead *= MathHelper.Lerp(1f, rig.RunStride, walk.Run);
            var place = foot.Foot + (foot.Reach * ahead - new Vector2(0f, up * foot.Lift)) * amount;
            var angle = foot.Hip is { } hip ? Angle(place - hip) - Angle(foot.Foot - hip) : 0f;
            SetPart(pose, foot.Part, angle, foot.Foot, place, Vector2.One);
        }

        GivePose(walk, rig, direction);
    }

    private static void GivePose(ST14BugWalkVisualsComponent walk, ST14WalkRigPrototype rig, Direction direction)
    {
        Give(walk.Shader!);
        Give(walk.OverlayShader!);
        if (walk.TubeShader != null)
            Give(walk.TubeShader);

        void Give(ShaderInstance shader)
        {
            shader.SetParameter("pose", walk.Pose);
            shader.SetParameter("kind", walk.Kind);
            shader.SetParameter("view", direction switch
            {
                Direction.South => 0f,
                Direction.North => 1f,
                Direction.West when rig.West => 3f,
                _ => 2f,
            });
            shader.SetParameter("mirror", direction == Direction.West ? 1f : 0f);
        }
    }

    /// <summary>
    /// Tells the shader which places of the body are swollen now, and the bulge of a larva on its way out
    /// </summary>
    private static void SetSwells(ST14BugWalkVisualsComponent walk, ST14WalkRigView view, float round, float amount)
    {
        if (view.Swells.Count == 0 && view.Birth == null)
            return;

        var count = 0;
        foreach (var swell in view.Swells)
        {
            var wave = Wave(round * swell.Rate - swell.Lag);
            var strength = MathHelper.Lerp(swell.Strength.X, swell.Strength.Y, wave) * amount +
                           swell.Strain * GetStrain(walk, view, 0f);
            Add(swell.Place, new Vector2(swell.Radius, strength));
        }

        if (walk.Birth is { } time && view.Birth is { Bulge.Count: > 0 } birth)
        {
            Add(Curve(birth.Bulge, static key => key.Time, static key => key.Place, time),
                Curve(birth.Bulge, static key => key.Time, static key => new Vector2(key.Radius, key.Strength), time));
        }

        while (count < Swells)
        {
            Add(Vector2.Zero, Vector2.UnitX);
        }

        Give(walk.Shader!);
        Give(walk.OverlayShader!);
        if (walk.TubeShader != null)
            Give(walk.TubeShader);

        void Add(Vector2 place, Vector2 radiusAndStrength)
        {
            if (count >= Swells)
                return;

            walk.Swells[count * 2] = place;
            walk.Swells[count * 2 + 1] = radiusAndStrength;
            count++;
        }

        void Give(ShaderInstance shader)
        {
            shader.SetParameter("swells", walk.Swells);
            shader.SetParameter("swollen", 1f);
        }
    }

    /// <summary>
    /// How hard the queen strains now, or strained this many seconds ago
    /// </summary>
    private static float GetStrain(ST14BugWalkVisualsComponent walk, ST14WalkRigView view, float lag)
    {
        if (walk.Birth is not { } time || view.Birth is not { } birth)
            return 0f;

        return Curve(birth.Strain, static key => key.X, static key => key, time - lag).Y;
    }

    /// <summary>
    /// The value at this time on a curve through the keys. It stands still only at the ends and where it turns back, and
    /// never goes past a key
    /// </summary>
    private static Vector2 Curve<T>(List<T> keys, Func<T, float> getTime, Func<T, Vector2> getValue, float time)
    {
        var next = 0;
        while (next < keys.Count && time >= getTime(keys[next]))
        {
            next++;
        }

        if (next == 0)
            return getValue(keys[0]);

        if (next == keys.Count)
            return getValue(keys[^1]);

        var last = next - 1;
        var from = last > 0 ? Slope(GetSpeed(last), GetSpeed(next)) : Vector2.Zero;
        var to = next < keys.Count - 1 ? Slope(GetSpeed(next), GetSpeed(next + 1)) : Vector2.Zero;

        var length = getTime(keys[next]) - getTime(keys[last]);
        var t = (time - getTime(keys[last])) / length;
        return Vector2.Lerp(getValue(keys[last]), getValue(keys[next]), t * t * (3f - 2f * t)) +
               from * length * t * (1f - t) * (1f - t) -
               to * length * t * t * (1f - t);

        Vector2 GetSpeed(int key)
        {
            return (getValue(keys[key]) - getValue(keys[key - 1])) / (getTime(keys[key]) - getTime(keys[key - 1]));
        }
    }

    /// <summary>
    /// How steep the curve is at a key, from the speeds before and after it
    /// </summary>
    private static Vector2 Slope(Vector2 before, Vector2 after)
    {
        return new Vector2(Slope(before.X, after.X), Slope(before.Y, after.Y));
    }

    private static float Slope(float before, float after)
    {
        return before * after <= 0f ? 0f : 2f * before * after / (before + after);
    }

    /// <summary>
    /// Tells the shader how the flesh of a soft body flows now
    /// </summary>
    private static void SetFlesh(ST14BugWalkVisualsComponent walk, ST14WalkRigPrototype rig, ST14WalkRigFlesh flesh, float calm,
        Direction direction, Angle eyeRotation)
    {
        for (var i = 0; i < Parts; i++)
        {
            walk.Soft[i] = flesh.Soft.GetValueOrDefault(i + 1);
        }

        // from the world to the picture: bugs always stand upright on the screen, down is positive there
        var lean = eyeRotation.RotateVec(walk.Slosh) * rig.Slosh * EyeManager.PixelsPerMeter;
        lean = new Vector2(direction == Direction.West ? -lean.X : lean.X, -lean.Y);
        lean += flesh.Breath * new Vector2(MathF.Sin(2f * MathF.PI * walk.Rest), Wave(walk.Rest * rig.Breaths)) * calm;

        var amount = walk.Amount;
        Give(walk.Shader!);
        Give(walk.OverlayShader!);
        if (walk.TubeShader != null)
            Give(walk.TubeShader);

        void Give(ShaderInstance shader)
        {
            shader.SetParameter("soft", walk.Soft);
            shader.SetParameter("flesh", new Vector4(flesh.Middle, flesh.Ground, flesh.Height, flesh.Width / 2f));
            shader.SetParameter("heave", new Vector4(flesh.Heave.X * amount, flesh.Heave.Y * amount, flesh.HeaveLag.X, flesh.HeaveLag.Y));
            shader.SetParameter("sway", new Vector4(flesh.Sway * amount, flesh.SwayLag, flesh.Squash * amount, flesh.Bulge));
            shader.SetParameter("cycle", walk.Cycle);
            shader.SetParameter("lean", lean);
        }
    }

    /// <summary>
    /// First the foot stands and the body goes over it, then it is carried forward. It lifts off and comes down with the
    /// speed of the ground, so it does not jerk. Ahead goes from 1 to -1 on the ground, up is 1 at the top of the way back
    /// </summary>
    private static (float Ahead, float Up) Step(float cycle, float run)
    {
        var stand = MathHelper.Lerp(StandWalk, StandRun, run);
        if (cycle <= stand)
            return (1f - 2f * cycle / stand, 0f);

        var t = (cycle - stand) / (1f - stand);
        var slope = -(1f - stand) / stand;
        var ahead = -1f + slope * t + (6f - 3f * slope) * t * t + (2f * slope - 4f) * t * t * t;
        return (ahead, MathF.Sin(t * MathF.PI));
    }

    /// <summary>
    /// The foot steps, the hip goes with the body and the joints between them along with both. A breath bends only the hip
    /// and the knee of a near leg: its shin stands, and the thin far legs would crawl from pixel to pixel
    /// </summary>
    private static void SetLeg(ST14BugWalkVisualsComponent walk, ST14WalkRigLeg leg, float runStride, Vector2 hips, Vector2 breath)
    {
        if (leg.Straight)
            breath = Vector2.Zero;

        var (ahead, up) = Step((walk.Cycle + leg.Phase) % 1f, walk.Run);
        ahead *= MathHelper.Lerp(1f, runStride, walk.Run);
        var way = (Vector2.Lerp(leg.Back, leg.Front, ahead * 0.5f + 0.5f) - new Vector2(0f, up * leg.Lift)) * walk.Amount;

        var hipRest = leg.Hip;
        var kneeRest = leg.Knee ?? hipRest;
        var hip = hipRest + hips + breath;
        var knee = kneeRest + Vector2.Lerp(hips, way, leg.KneeFollow) + breath * (1f - leg.KneeFollow);
        var top = leg.Top + Vector2.Lerp(hips, way, leg.TopFollow);

        Bone(leg.Thigh, hipRest, kneeRest, hip, knee);
        Bone(leg.Middle, kneeRest, leg.Top, knee, top);
        Bone(leg.Shin, leg.Top, leg.Foot, top, leg.Foot + way);

        void Bone(int part, Vector2 fromRest, Vector2 toRest, Vector2 from, Vector2 to)
        {
            if (part == 0)
                return;

            if (leg.Straight)
            {
                walk.Kind[part - 1] = KindGrid;
                var length = (toRest - fromRest).Length() * ST14WalkRigLeg.StraightScale;
                var joint = ST14WalkRigLeg.StraightJoint;
                SetBone(walk.Pose, part, joint, joint + new Vector2(0f, length), from, to, ST14WalkRigLeg.StraightScale);
                return;
            }

            SetBone(walk.Pose, part, fromRest, toRest, from, to, 1f);
        }
    }

    /// <summary>
    /// The part turns around its pivot, which moves to the given place, and gets larger or smaller. The shader gets the
    /// way back
    /// </summary>
    private static void SetPart(Vector2[] pose, int part, float angle, Vector2 pivot, Vector2 place, Vector2 scale)
    {
        // hidden: every point of the screen is outside its picture
        if (scale.X < MinScale || scale.Y < MinScale)
        {
            pose[part * 3 - 3] = Vector2.Zero;
            pose[part * 3 - 2] = Vector2.Zero;
            pose[part * 3 - 1] = -Vector2.One;
            return;
        }

        var (sin, cos) = MathF.SinCos(angle);
        SetPose(pose, part, new Vector2(cos, sin) / scale.X, new Vector2(-sin, cos) / scale.Y, pivot, place);
    }

    /// <summary>
    /// The part goes from joint to joint. It keeps its width, only its length changes. The scale is how many times its
    /// picture is finer than the sprite
    /// </summary>
    private static void SetBone(Vector2[] pose, int part, Vector2 fromRest, Vector2 toRest, Vector2 from, Vector2 to, float scale)
    {
        var lengthRest = (toRest - fromRest).Length();
        var length = (to - from).Length();
        var alongRest = (toRest - fromRest) / lengthRest;
        var along = (to - from) / length;
        var across = new Vector2(-along.Y, along.X) * scale;

        along *= lengthRest / length;
        SetPose(pose, part, along * alongRest.X - across * alongRest.Y, along * alongRest.Y + across * alongRest.X, fromRest, from);
    }

    /// <summary>
    /// For a point of the screen the rest point of the part is x along the first vector, y along the second one, and the
    /// shift that takes the place of the pivot back to the pivot
    /// </summary>
    private static void SetPose(Vector2[] pose, int part, Vector2 x, Vector2 y, Vector2 pivot, Vector2 place)
    {
        pose[part * 3 - 3] = x;
        pose[part * 3 - 2] = y;
        pose[part * 3 - 1] = pivot - new Vector2(Vector2.Dot(place, x), Vector2.Dot(place, y));
    }

    /// <summary>
    /// From 0 to 1 and back in one turn
    /// </summary>
    private static float Wave(float turns)
    {
        return 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * turns);
    }

    /// <summary>
    /// The same in this share of the turn, then nothing until the next one
    /// </summary>
    private static float Twitch(float turns, float share)
    {
        var turn = turns - MathF.Floor(turns);
        return turn < share ? Wave(turn / share) : 0f;
    }

    private static Vector2 Turn(Vector2 v, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }

    private static float Angle(Vector2 v)
    {
        return MathF.Atan2(v.Y, v.X);
    }

    private void ApplyShader(Entity<ST14BugWalkVisualsComponent, SpriteComponent> ent, ST14WalkRigPrototype rig)
    {
        var (uid, walk, sprite) = ent;
        walk.Shader ??= MakeShader(rig, 1f);
        walk.OverlayShader ??= MakeShader(rig, 0f);
        if (rig.TubeStates.Count > 0)
            walk.TubeShader ??= MakeShader(rig, 1f);

        if (!_sprite.LayerMapTryGet((uid, sprite), DamageStateVisualLayers.Base, out var body, false) ||
            !_sprite.TryGetLayer((uid, sprite), body, out var bodyLayer, false))
        {
            return;
        }

        // the wounds and the proboscis are drawn on the same frames as the body. Other layers, like the stars of the
        // stunned, are not a part of the bug
        var index = 0;
        foreach (var spriteLayer in sprite.AllLayers)
        {
            if (spriteLayer is SpriteComponent.Layer { Shader: null, ShaderPrototype: null } layer &&
                layer.ActualRsi == bodyLayer.ActualRsi &&
                layer.PixelSize == new Vector2i(rig.Size, rig.Size))
            {
                var tube = layer.State.Name is { } state && rig.TubeStates.Contains(state);
                var want = index == body ? walk.Shader : tube ? walk.TubeShader : walk.OverlayShader;
                sprite.LayerSetShader(index, want, WalkShader.Id);
                _sprite.LayerSetScale((uid, sprite), index, layer.Scale * Room);
            }

            index++;
        }

        walk.Applied = true;
    }

    private ShaderInstance MakeShader(ST14WalkRigPrototype rig, float body)
    {
        var shader = ProtoMan.Index(WalkShader).InstanceUnique();
        var parts = _resources.GetResource<TextureResource>(rig.Parts).Texture;
        shader.SetParameter("partTiles", parts);
        var columns = parts.Width / rig.Size;
        shader.SetParameter("columns", (float) columns);
        shader.SetParameter("rows", (float) (parts.Height / rig.Size));
        shader.SetParameter("count", (float) Math.Min(columns, rig.RiderStates.Count + rig.TubeStates.Count > 0 ? RiderColumn : Parts));
        shader.SetParameter("body", body);
        shader.SetParameter("size", (float) rig.Size);

        // must be set for every shader: a parameter that is not set keeps the value of the shader drawn before
        shader.SetParameter("rider", 0f);
        shader.SetParameter("tube", 0f);
        shader.SetParameter("soft", new float[Parts]);
        shader.SetParameter("flesh", Vector4.Zero);
        shader.SetParameter("heave", Vector4.Zero);
        shader.SetParameter("sway", Vector4.Zero);
        shader.SetParameter("cycle", 0f);
        shader.SetParameter("lean", Vector2.Zero);
        shader.SetParameter("swollen", 0f);
        return shader;
    }

    private void RemoveShader(Entity<ST14BugWalkVisualsComponent, SpriteComponent> ent)
    {
        var (uid, walk, sprite) = ent;
        if (!walk.Applied)
            return;

        var index = 0;
        foreach (var spriteLayer in sprite.AllLayers)
        {
            if (spriteLayer is SpriteComponent.Layer layer && walk.IsWalkLayer(layer))
            {
                sprite.LayerSetShader(index, null, null);
                _sprite.LayerSetScale((uid, sprite), index, layer.Scale / Room);
            }

            index++;
        }

        walk.Applied = false;
    }
}
