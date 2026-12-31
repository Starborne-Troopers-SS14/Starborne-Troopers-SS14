using System.Numerics;
using Content.Client.Viewport;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._ST14.Hive;

/// <summary>
/// Globs of acid and shards in the air. Each flies in an arc over its own shadow on the ground, so those below see where it
/// goes and can get out of the way. Between two levels each of them shows its own half of the way. A spitter gathering a
/// glob has it grow at its mouth
/// </summary>
public sealed partial class ST14ArcFlightOverlay : Overlay
{
    private static readonly ResPath Shots = new("/Textures/_ST14/Objects/Weapons/Bugs/shots.rsi");

    /// <summary>
    /// The glob from the first drop to a full mouth
    /// </summary>
    private static readonly SpriteSpecifier[] Globs =
    {
        new SpriteSpecifier.Rsi(Shots, "glob_1"),
        new SpriteSpecifier.Rsi(Shots, "glob_2"),
        new SpriteSpecifier.Rsi(Shots, "glob_3"),
    };

    private static readonly Color Shadow = Color.Black.WithAlpha(0.35f);

    /// <summary>
    /// How high over the ground they leave the bug, and how far before its middle the mouth is, in tiles
    /// </summary>
    public const float Mouth = 0.45f;
    private const float Front = 0.45f;

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;

    private readonly SharedTransformSystem _transform;
    private readonly SpriteSystem _sprite;
    private readonly ST14SharedZLevelsSystem _zLevels;

    public readonly List<ST14ArcFlying> Flying = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public ST14ArcFlightOverlay()
    {
        IoCManager.InjectDependencies(this);
        _transform = _entities.System<SharedTransformSystem>();
        _sprite = _entities.System<SpriteSystem>();
        _zLevels = _entities.System<ST14SharedZLevelsSystem>();
        ZIndex = 7;
    }

    /// <summary>
    /// Where a throw leaves the bug: acid comes out of its mouth, shards off its back
    /// </summary>
    public static Vector2 GetStart(ST14ArcLook look, Vector2 bug, Vector2 end)
    {
        var way = end - bug;
        return look == ST14ArcLook.Acid && way.Length() > Front ? bug + way.Normalized() * Front : bug;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var now = _timing.RealTime;
        var up = (-(args.Viewport.Eye?.Rotation ?? Angle.Zero)).RotateVec(Vector2.UnitY);
        var own = _entities.GetComponentOrNull<TransformComponent>(_player.LocalEntity)?.MapUid;

        foreach (var flying in Flying)
        {
            var part = (float) ((now - flying.Start) / flying.Time);
            if (part is < 0f or > 1f)
                continue;

            // on the half of its way that is over all the player sees it stays on the level of the other half
            var ending = part >= 0.5f;
            if (IsOverSight(own, ending ? flying.EndMap : flying.StartMap))
                ending = !ending;

            if (args.MapUid != (ending ? flying.EndMap : flying.StartMap))
                continue;

            var ground = flying.Ground(part, up, ending);
            var place = flying.Place(part, up, ending);
            // higher up the shadow is smaller and fainter
            var near = 1f - 0.5f * Math.Clamp((place - ground).Length() / 4f, 0f, 1f);
            var size = flying.Look == ST14ArcLook.Acid ? 0.18f : 0.1f;
            handle.SetTransform(ground, up.ToAngle() - Angle.FromDegrees(90), new Vector2(1f, 0.5f));
            handle.DrawCircle(Vector2.Zero, size * near, Shadow.WithAlpha(Shadow.A * near));
            handle.SetTransform(Matrix3x2.Identity);

            // the drop is round and lit from above, a shard flies with its point ahead: to the right in its picture
            var upright = up.ToAngle() - Angle.FromDegrees(90);
            if (flying.Look == ST14ArcLook.Acid)
            {
                DrawUpright(handle, _sprite.Frame0(Globs[^1]), place, upright);
                continue;
            }

            var ahead = flying.Place(MathF.Min(1f, part + 0.02f), up, ending) - flying.Place(MathF.Max(0f, part - 0.02f), up, ending);
            var shard = _sprite.Frame0(new SpriteSpecifier.Rsi(Shots, ST14SpikesVisualsSystem.GetShard(flying.Number)));
            DrawUpright(handle, shard, place, ahead.LengthSquared() > 0.0001f ? ahead.ToAngle() : upright);
        }

        var gathering = _entities.EntityQueryEnumerator<ST14LobbingComponent, TransformComponent>();
        while (gathering.MoveNext(out var uid, out var lobbing, out var xform))
        {
            if (xform.MapUid != args.MapUid || lobbing.End <= lobbing.Start)
                continue;

            var part = Math.Clamp((float) ((_timing.CurTime - lobbing.Start) / (lobbing.End - lobbing.Start)), 0f, 1f);
            var (position, rotation) = _transform.GetWorldPositionRotation(xform);
            var height = _entities.TryGetComponent(uid, out ST14ZPhysicsComponent? zPhys) ? zPhys.LocalPosition : 0f;
            var place = position + up * (Mouth + height * ST14SharedZLevelsSystem.ZLevelOffset) + rotation.ToWorldVec() * Front;
            // it trembles by a pixel, the more of it there is
            place += up * (MathF.Round(MathF.Sin((float) now.TotalSeconds * 18f) * part) / EyeManager.PixelsPerMeter);
            var glob = Globs[Math.Min(Globs.Length - 1, (int) (part * Globs.Length))];
            DrawUpright(handle, _sprite.Frame0(glob), place, up.ToAngle() - Angle.FromDegrees(90));
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private static void DrawUpright(DrawingHandleWorld handle, Texture texture, Vector2 place, Angle angle)
    {
        var box = Box2.CenteredAround(place, texture.Size / (float) EyeManager.PixelsPerMeter);
        handle.DrawTextureRect(texture, new Box2Rotated(box, angle, place));
    }

    private bool IsOverSight(EntityUid? own, EntityUid level)
    {
        return own is { } map && _zLevels.TryGetZLevelOffset(map, level, out var offset) && offset > ScalingViewport.ST14TopDepth;
    }
}

/// <summary>
/// One thing in the air on this client
/// </summary>
public sealed class ST14ArcFlying
{
    public ST14ArcLook Look;

    /// <summary>
    /// Which of the drawn shards it is
    /// </summary>
    public int Number;

    public EntityUid StartMap;
    public EntityUid EndMap;

    /// <summary>
    /// How many levels the end is over the start
    /// </summary>
    public int Offset;

    public Vector2 From;
    public Vector2 To;
    public float StartHeight;
    public float EndHeight;
    public float Rise;
    public TimeSpan Start;
    public TimeSpan Time;

    /// <summary>
    /// The place on the ground under it, as it is drawn on the level it starts from or the one it ends on
    /// </summary>
    public Vector2 Ground(float part, Vector2 up, bool onEnd = false)
    {
        var height = MathHelper.Lerp(StartHeight, Offset + EndHeight, part) - (onEnd ? Offset : 0);
        return Vector2.Lerp(From, To, part) + up * (height * ST14SharedZLevelsSystem.ZLevelOffset);
    }

    public Vector2 Place(float part, Vector2 up, bool onEnd = false)
    {
        return Ground(part, up, onEnd) + up * (ST14ArcFlightOverlay.Mouth * (1f - part) + 4f * Rise * part * (1f - part));
    }
}

/// <summary>
/// Where a throw will go, for the player who is aiming it: the arc in the air and the place it comes down on. Red when there
/// is rock in the way. Drawn over everything, those on top of a wall included
/// </summary>
public sealed partial class ST14ArcAimOverlay : Overlay
{
    private const int Pieces = 28;
    private const float DashSpeed = 0.35f;

    private static readonly ResPath Pool = new("/Textures/_ST14/Effects/Acid/pool.rsi");

    private static readonly Color Acid = Color.FromHex("#C6D93A");
    private static readonly Color Shards = Color.FromHex("#9A98F5");
    private static readonly Color Blocked = Color.FromHex("#E63228");

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly ST14BugAimSystem _aiming;
    private readonly SpriteSystem _sprite;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public ST14ArcAimOverlay(ST14BugAimSystem aiming)
    {
        IoCManager.InjectDependencies(this);
        _aiming = aiming;
        _sprite = _entities.System<SpriteSystem>();
        ZIndex = 8;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _aiming.Current is { } aim &&
               ScalingViewport.IsTopLevel(args.Viewport.Eye) &&
               (args.Viewport.Eye is ScalingViewport.ZEye || args.MapUid == aim.Throw.Map);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_aiming.Current is not { } aim)
            return;

        var handle = args.WorldHandle;
        var up = (-(args.Viewport.Eye?.Rotation ?? Angle.Zero)).RotateVec(Vector2.UnitY);
        var color = !aim.Throw.Lands ? Blocked : aim.Look == ST14ArcLook.Acid ? Acid : Shards;

        // everything is worked out as it is seen from the level of the bug, and the levels over it are seen higher up
        handle.SetTransform(Matrix3x2.CreateTranslation((args.Viewport.Eye?.Offset ?? Vector2.Zero) - _eye.CurrentEye.Offset));
        DrawPlace(handle, aim, up, color);
        DrawArc(handle, aim, up, color);
        handle.SetTransform(Matrix3x2.Identity);
    }

    private void DrawArc(DrawingHandleWorld handle, ST14BugAiming aim, Vector2 up, Color color)
    {
        var flying = new ST14ArcFlying
        {
            From = ST14ArcFlightOverlay.GetStart(aim.Look, aim.Throw.Start, aim.Throw.End),
            To = aim.Throw.End,
            StartHeight = aim.Throw.Height,
            // drawn on the level of the bug from end to end
            EndHeight = aim.EndHeight,
            Rise = aim.Rise,
        };

        // dashes that run along the arc, thinner towards its end
        var run = (float) (_timing.RealTime.TotalSeconds * DashSpeed % (2f / Pieces));
        for (var i = -1; i < Pieces; i += 2)
        {
            var from = MathF.Max(0f, i / (float) Pieces + run);
            var to = MathF.Min(aim.Look == ST14ArcLook.Shard ? 0.96f : 1f, (i + 1) / (float) Pieces + run);
            if (to - from > 0.002f)
                DrawPiece(handle, flying.Place(from, up), flying.Place(to, up), MathHelper.Lerp(0.13f, 0.07f, from), color.WithAlpha(0.5f));
        }

        // the shards have a head of an arrow
        if (aim.Look != ST14ArcLook.Shard)
            return;

        var tip = flying.Place(1f, up);
        var back = flying.Place(0.94f, up) - tip;
        if (back.LengthSquared() < 0.0001f)
            return;

        back = back.Normalized() * 0.45f;
        var side = new Vector2(-back.Y, back.X) * 0.55f;
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, new[] { tip, tip + back + side, tip + back - side }, Color.ToSrgb(color.WithAlpha(0.6f)));
    }

    private void DrawPlace(DrawingHandleWorld handle, ST14BugAiming aim, Vector2 up, Color color)
    {
        if (!aim.Throw.Lands)
            return;

        if (aim.Look == ST14ArcLook.Shard)
        {
            var center = aim.Throw.End + up * (aim.EndHeight * ST14SharedZLevelsSystem.ZLevelOffset);
            handle.DrawCircle(center, aim.Radius, color.WithAlpha(0.12f));
            handle.DrawCircle(center, aim.Radius, color.WithAlpha(0.6f), false);
            handle.DrawCircle(center, aim.Radius - 0.03f, color.WithAlpha(0.4f), false);
            return;
        }

        // the pool itself as it is going to lie there, half transparent
        foreach (var (center, height, quarter) in aim.Tiles)
        {
            var middle = center + up * (height * ST14SharedZLevelsSystem.ZLevelOffset);
            var texture = _sprite.GetFrame(new SpriteSpecifier.Rsi(Pool, $"pool_{quarter.X}{quarter.Y}"), _timing.RealTime);
            handle.DrawTextureRect(texture, Box2.CenteredAround(middle, texture.Size / (float) EyeManager.PixelsPerMeter), Color.White.WithAlpha(0.6f));
        }
    }

    private static void DrawPiece(DrawingHandleWorld handle, Vector2 from, Vector2 to, float width, Color color)
    {
        var way = to - from;
        var middle = (from + to) / 2f;
        handle.DrawRect(new Box2Rotated(Box2.CenteredAround(middle, new Vector2(way.Length(), width)), way.ToAngle(), middle), color);
    }
}
