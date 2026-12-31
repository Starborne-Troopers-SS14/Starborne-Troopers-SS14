using System.Numerics;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.CombatMode;
using Content.Shared.MouseRotator;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Network;

namespace Content.Shared._ST14.Hive;

/// <summary>
/// The breath of a spitter: a stream of acid under pressure, narrow at the mouth and wide at its end. Whatever has left the
/// mouth flies straight on from there, so the stream trails behind when the bug turns or walks. The server and every client
/// work it out by the same rules from where the bug is and faces, nothing of the stream itself is sent: whoever sees themselves
/// in it is in it
/// </summary>
public sealed partial class ST14BreathSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14GroundReachSystem _reach = default!;

    /// <summary>
    /// How far before the middle of the bug its mouth is, in tiles, and how fast the acid leaves it, in tiles a second
    /// </summary>
    public const float Mouth = 0.5f;
    public const float Speed = 9f;

    /// <summary>
    /// The stream is worked out in so many pieces
    /// </summary>
    public const int Pieces = 16;

    /// <summary>
    /// How far to its sides the stream reaches at the mouth, in tiles, and how much of the cone it fills further out
    /// </summary>
    public const float Narrowest = 0.12f;
    private const float Filled = 0.85f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14BreathingComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ST14BreathingComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ST14BreathingComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<ST14BreathingComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<ST14BreathingComponent, ShotAttemptedEvent>(OnShot);
    }

    private void OnStartup(Entity<ST14BreathingComponent> ent, ref ComponentStartup args)
    {
        Follow(ent);
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnState(Entity<ST14BreathingComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnShutdown(Entity<ST14BreathingComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
            return;

        ent.Comp.Slowdown = 1f;
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
        if (_net.IsClient)
            return;

        // in combat mode it goes on facing the cursor, as roughly as before
        RemComp<MouseRotatorComponent>(ent);
        if (_combat.IsInCombatMode(ent))
            EnsureComp<MouseRotatorComponent>(ent);
        else
            RemComp<NoRotateOnMoveComponent>(ent);
    }

    private void OnSpeed(Entity<ST14BreathingComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Slowdown > 0f)
            args.ModifySpeed(1f / ent.Comp.Slowdown, 1f / ent.Comp.Slowdown);
    }

    /// <summary>
    /// Nothing else comes out of its mouth meanwhile
    /// </summary>
    private void OnShot(Entity<ST14BreathingComponent> ent, ref ShotAttemptedEvent args)
    {
        args.Cancel();
    }

    /// <summary>
    /// The bug turns after the cursor, not faster than it can. Switching the combat mode takes that off, so the server asks
    /// for it again and again
    /// </summary>
    public void Follow(EntityUid bug)
    {
        if (_net.IsClient || !TryComp<ST14AcidBreathComponent>(bug, out var breath))
            return;

        EnsureComp<NoRotateOnMoveComponent>(bug);
        var rotator = EnsureComp<MouseRotatorComponent>(bug);
        if (!rotator.Simple4DirMode)
            return;

        rotator.Simple4DirMode = false;
        rotator.AngleTolerance = Angle.FromDegrees(3);
        rotator.RotationSpeed = breath.TurnSpeed;
        Dirty(bug, rotator);
    }

    #region The stream

    /// <summary>
    /// How much wider to each side the stream gets with every tile
    /// </summary>
    public static float GetSlope(ST14AcidBreathComponent breath)
    {
        return MathF.Tan(MathHelper.DegreesToRadians(breath.Width / 2f)) * Filled;
    }

    /// <summary>
    /// How far it is from the mouth to the end of the stream, in tiles, and how long the acid takes for that
    /// </summary>
    public static float GetLength(ST14AcidBreathComponent breath)
    {
        return MathF.Max(0.5f, breath.Range - Mouth);
    }

    public static TimeSpan GetFlight(ST14AcidBreathComponent breath)
    {
        return TimeSpan.FromSeconds(GetLength(breath) / Speed);
    }

    /// <summary>
    /// What comes out of the mouth of a bug at this moment
    /// </summary>
    public ST14Spurt? GetSpurt(EntityUid bug, TimeSpan now)
    {
        var xform = Transform(bug);
        if (xform.MapUid is not { } map)
            return null;

        var (position, rotation) = _transform.GetWorldPositionRotation(xform);
        var height = TryComp<ST14ZPhysicsComponent>(bug, out var zPhys) ? zPhys.LocalPosition : 0f;
        return new ST14Spurt(now, map, height, position, rotation.ToWorldVec());
    }

    /// <summary>
    /// The breath goes on: remembers the moment and forgets what has got to the end of the stream
    /// </summary>
    public void Breathe(ST14AcidStream stream, ST14AcidBreathComponent breath, ST14Spurt spurt)
    {
        // on another level it begins anew
        if (stream.Spurts.Count > 0 && stream.Spurts[^1].Map != spurt.Map)
        {
            stream.Spurts.Clear();
            stream.Start = spurt.Time;
        }

        stream.Spurts.Add(spurt);
        var gone = 0;
        while (gone < stream.Spurts.Count - 1 && stream.Spurts[gone + 1].Time < spurt.Time - GetFlight(breath))
        {
            gone++;
        }

        stream.Spurts.RemoveRange(0, gone);
    }

    /// <summary>
    /// The middle of the stream piece by piece from the mouth to its end, as if it had been there all the time and would go on
    /// </summary>
    public void GetMiddle(ST14AcidStream stream, ST14AcidBreathComponent breath, TimeSpan now, Span<Vector2> middle)
    {
        for (var i = 0; i < middle.Length; i++)
        {
            var far = GetLength(breath) * i / (middle.Length - 1);
            var spurt = stream.Get(now - TimeSpan.FromSeconds(far / Speed));
            middle[i] = spurt.From + spurt.Way * (Mouth + far);
        }
    }

    /// <summary>
    /// How far along the stream a place is, in tiles, and how far beside its middle, when it is 1 at the edge. Past the end the
    /// stream goes straight on
    /// </summary>
    public static (float Along, float Side) Find(ReadOnlySpan<Vector2> middle, ST14AcidBreathComponent breath, Vector2 place)
    {
        var slope = GetSlope(breath);
        var best = (Along: 0f, Side: float.MaxValue);
        for (var i = 0; i < middle.Length - 1; i++)
        {
            var piece = middle[i + 1] - middle[i];
            var off = place - middle[i];
            var most = i == middle.Length - 2 ? float.MaxValue : 1f;
            var part = Math.Clamp(Vector2.Dot(off, piece) / MathF.Max(piece.LengthSquared(), 0.000001f), 0f, most);
            var along = (i + part) * GetLength(breath) / (middle.Length - 1);
            var side = (off - piece * part).Length() / (Narrowest + slope * along);
            if (side < best.Side)
                best = (along, side);
        }

        return best;
    }

    /// <summary>
    /// The outline of the cone as it would be now, with the walls in the way: the mouth, then the far edge from side to side
    /// </summary>
    public void GetCone(Entity<ST14AcidBreathComponent?> bug, Angle facing, int pieces, List<Vector2> outline)
    {
        outline.Clear();
        if (!Resolve(bug, ref bug.Comp, false) || Transform(bug).MapUid is not { } map)
            return;

        var position = _transform.GetWorldPosition(bug);
        outline.Add(position + facing.ToWorldVec() * (Mouth * 0.6f));
        for (var i = 0; i <= pieces; i++)
        {
            var way = (facing + Angle.FromDegrees(bug.Comp.Width * (i / (float) pieces - 0.5f))).ToWorldVec();
            outline.Add(position + way * _reach.GetReach(map, position, way, bug.Comp.Range));
        }
    }

    #endregion
}

/// <summary>
/// What came out of the mouth of a bug at one moment
/// </summary>
/// <param name="Height">How high over the floor of its level the bug was, in levels</param>
/// <param name="From">Where the middle of the bug was, and the way it faced, of length one</param>
public readonly record struct ST14Spurt(TimeSpan Time, EntityUid Map, float Height, Vector2 From, Vector2 Way);

/// <summary>
/// The breath of one bug: all that has left its mouth and is still flying
/// </summary>
public sealed class ST14AcidStream
{
    /// <summary>
    /// When the breath began
    /// </summary>
    public TimeSpan Start;

    /// <summary>
    /// From the oldest to the newest
    /// </summary>
    public readonly List<ST14Spurt> Spurts = new();

    /// <summary>
    /// What came out of the mouth at a moment, between two known ones something in the middle of them
    /// </summary>
    public ST14Spurt Get(TimeSpan time)
    {
        for (var i = Spurts.Count - 1; i > 0; i--)
        {
            var before = Spurts[i - 1];
            var after = Spurts[i];
            if (time >= after.Time)
                return after;

            if (time < before.Time)
                continue;

            var part = (float) ((time - before.Time) / (after.Time - before.Time));
            var way = Vector2.Lerp(before.Way, after.Way, part);
            return before with
            {
                Time = time,
                From = Vector2.Lerp(before.From, after.From, part),
                Way = way.LengthSquared() > 0.0001f ? way.Normalized() : after.Way,
            };
        }

        return Spurts[0];
    }
}
