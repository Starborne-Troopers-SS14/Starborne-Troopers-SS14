using System.Numerics;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Hive;

/// <summary>
/// The breath of the spitters as this client sees it: the acid flies out of the bugs on its screen by the same rules the server
/// goes by, see <see cref="ST14BreathSystem"/>
/// </summary>
public sealed partial class ST14BreathVisualsSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private ST14BreathSystem _breath = default!;
    [Dependency] private ST14GroundReachSystem _reach = default!;

    /// <summary>
    /// How often it is looked where the walls are
    /// </summary>
    private static readonly TimeSpan WallsInterval = TimeSpan.FromSeconds(0.03);

    private readonly Dictionary<EntityUid, ST14StreamView> _streams = new();
    private ST14BreathOverlay _overlay = default!;

    public IReadOnlyDictionary<EntityUid, ST14StreamView> Streams => _streams;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new ST14BreathOverlay(this);
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay(_overlay);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ST14BreathingComponent, ST14AcidBreathComponent>();
        while (query.MoveNext(out var uid, out var breathing, out var breath))
        {
            if (now < breathing.Start || now >= breathing.End || _breath.GetSpurt(uid, now) is not { } spurt)
                continue;

            if (!_streams.TryGetValue(uid, out var view) || view.Began != breathing.Start)
                _streams[uid] = view = new ST14StreamView { Began = breathing.Start, Breath = breath, Stream = { Start = breathing.Start } };

            _breath.Breathe(view.Stream, breath, spurt);
            if (view.Walls.Count == 0 || now - view.Walls[^1].Time >= WallsInterval)
                view.Walls.Add(FindWalls(spurt, breath));

            view.Walls.RemoveAll(walls => walls.Time < now - ST14BreathSystem.GetFlight(breath) - WallsInterval * 2);
        }

        foreach (var (uid, view) in _streams)
        {
            var last = view.Stream.Spurts[^1];
            if (now - last.Time > ST14BreathSystem.GetFlight(view.Breath) * 1.3f || TerminatingOrDeleted(last.Map))
                _streams.Remove(uid);
        }
    }

    /// <summary>
    /// How far the acid that leaves the mouth now will get, from the right edge of the stream to the left one
    /// </summary>
    private ST14StreamWalls FindWalls(ST14Spurt spurt, ST14AcidBreathComponent breath)
    {
        var length = ST14BreathSystem.GetLength(breath);
        var width = ST14BreathSystem.Narrowest + ST14BreathSystem.GetSlope(breath) * length;
        return new ST14StreamWalls(spurt.Time, new Vector2(Find(-1f), Find(-1f / 3f)), new Vector2(Find(1f / 3f), Find(1f)));

        float Find(float side)
        {
            // from the middle of the bug, its mouth may be in the wall already
            var end = spurt.Way * (ST14BreathSystem.Mouth + length) + new Vector2(-spurt.Way.Y, spurt.Way.X) * (width * side);
            var far = end.Length();
            var reach = _reach.GetReach(spurt.Map, spurt.From, end / far, far);
            return reach >= far - 0.01f ? ST14StreamWalls.Open : reach / far * (ST14BreathSystem.Mouth + length) - ST14BreathSystem.Mouth;
        }
    }
}

/// <summary>
/// The stream of one spitter on the screen
/// </summary>
public sealed class ST14StreamView
{
    public TimeSpan Began;
    public required ST14AcidBreathComponent Breath;
    public ST14AcidStream Stream { get; init; } = new();

    /// <summary>
    /// From the oldest to the newest
    /// </summary>
    public readonly List<ST14StreamWalls> Walls = new();

    /// <summary>
    /// Each stream has a shader of its own: they are drawn later than their numbers are set
    /// </summary>
    public ShaderInstance? Shader;
}

/// <summary>
/// How far along the stream the walls were for what left the mouth at one moment, in tiles: at its right edge and on the way to
/// the left one, in even steps
/// </summary>
public readonly record struct ST14StreamWalls(TimeSpan Time, Vector2 Right, Vector2 Left)
{
    /// <summary>
    /// There is no wall. The shader takes everything over 90 for that
    /// </summary>
    public const float Open = 99f;
}

/// <summary>
/// Draws the breath, and the acid that runs down whoever was in it
/// </summary>
public sealed partial class ST14BreathOverlay : Overlay
{
    /// <summary>
    /// Where the mouth is in the pictures of the spitter, from their middle, in tiles: down, right, up, left
    /// </summary>
    private static readonly Vector2[] Mouths = [new(0f, -0.33f), new(0.55f, 0.02f), new(0f, 0.45f), new(-0.55f, 0.02f)];

    /// <summary>
    /// So far from the mouth the stream has come over from there to its own line, in tiles
    /// </summary>
    private const float MouthPart = 1.5f;

    /// <summary>
    /// The numbers the shader gets do not grow with the map
    /// </summary>
    private const float Repeat = 64f;

    /// <summary>
    /// What runs down a body: how many at once, how long each takes, and how long it is, in pixels
    /// </summary>
    private const int Runs = 3;
    private const float RunTime = 1.1f;
    private const int RunLength = 4;

    private static readonly Color RunColor = Color.FromHex("#8CA129");
    private static readonly Color RunEnd = Color.FromHex("#DCE67A");
    private static readonly ProtoId<ShaderPrototype> StreamShader = "ST14AcidStream";

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private readonly ST14BreathVisualsSystem _visuals;
    private readonly ST14BreathSystem _breath;
    private readonly SharedTransformSystem _transform;
    private readonly Vector2[] _middle = new Vector2[ST14BreathSystem.Pieces + 1];
    private readonly Vector2[] _walls = new Vector2[(ST14BreathSystem.Pieces + 1) * 2];

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public ST14BreathOverlay(ST14BreathVisualsSystem visuals)
    {
        IoCManager.InjectDependencies(this);
        _visuals = visuals;
        _breath = _entities.System<ST14BreathSystem>();
        _transform = _entities.System<SharedTransformSystem>();
        ZIndex = 5;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var eye = args.Viewport.Eye?.Rotation ?? Angle.Zero;
        DrawToxins(handle, args.MapUid, eye);

        var now = _timing.CurTime;
        foreach (var (_, view) in _visuals.Streams)
        {
            if (view.Stream.Spurts[^1].Map == args.MapUid)
                DrawStream(handle, view, eye, now);
        }

        handle.UseShader(null);
    }

    private void DrawStream(DrawingHandleWorld handle, ST14StreamView view, Angle eye, TimeSpan now)
    {
        var last = view.Stream.Spurts[^1];
        var length = ST14BreathSystem.GetLength(view.Breath);
        var slope = ST14BreathSystem.GetSlope(view.Breath);
        _breath.GetMiddle(view.Stream, view.Breath, now, _middle);

        // out of the mouth as it is drawn, whichever of the four sides the bug is seen from
        var picture = (last.Way.ToWorldAngle() + eye).GetCardinalDir() switch
        {
            Direction.East => Mouths[1],
            Direction.North => Mouths[2],
            Direction.West => Mouths[3],
            _ => Mouths[0],
        };
        var up = (-eye).RotateVec(Vector2.UnitY) * (last.Height * ST14SharedZLevelsSystem.ZLevelOffset);
        var shift = (-eye).RotateVec(picture) - last.Way * ST14BreathSystem.Mouth;
        var low = new Vector2(float.MaxValue);
        var high = new Vector2(float.MinValue);
        for (var i = 0; i < _middle.Length; i++)
        {
            var along = length * i / ST14BreathSystem.Pieces;
            var near = Math.Clamp(1f - along / MouthPart, 0f, 1f);
            _middle[i] += up + shift * (near * near * (3f - 2f * near));

            var walls = GetWalls(view, now - TimeSpan.FromSeconds(along / ST14BreathSystem.Speed));
            _walls[i * 2] = walls.Right;
            _walls[i * 2 + 1] = walls.Left;
            Reach(_middle[i], along);
        }

        // the tongues at its end
        var end = _middle[^1] - _middle[^2];
        Reach(_middle[^1] + end * (0.25f * ST14BreathSystem.Pieces), length);

        for (var i = 0; i < _middle.Length; i++)
        {
            _middle[i] -= low;
        }

        var size = high - low;
        view.Shader ??= _prototypes.Index(StreamShader).InstanceUnique();
        view.Shader.SetParameter("area", new Vector4(Wrap(low.X), Wrap(low.Y), size.X, size.Y));
        view.Shader.SetParameter("middle", _middle);
        view.Shader.SetParameter("walls", _walls);
        view.Shader.SetParameter("shape", new Vector3(length, ST14BreathSystem.Narrowest, slope));
        view.Shader.SetParameter("moment", new Vector3(
            (float) (now - view.Began).TotalSeconds,
            (float) (now - view.Stream.Start).TotalSeconds * ST14BreathSystem.Speed,
            // as long as more comes out of the mouth this is nothing, and before it
            (float) (now - last.Time).TotalSeconds * ST14BreathSystem.Speed - 0.8f));
        handle.UseShader(view.Shader);
        handle.DrawRect(new Box2(low, high), Color.White);
        return;

        void Reach(Vector2 point, float along)
        {
            var margin = new Vector2((ST14BreathSystem.Narrowest + slope * along) * 1.4f + 0.15f);
            low = Vector2.Min(low, point - margin);
            high = Vector2.Max(high, point + margin);
        }

        static float Wrap(float place)
        {
            return place - MathF.Floor(place / Repeat) * Repeat;
        }
    }

    private static ST14StreamWalls GetWalls(ST14StreamView view, TimeSpan time)
    {
        foreach (var walls in view.Walls)
        {
            if (walls.Time >= time)
                return walls;
        }

        return view.Walls[^1];
    }

    /// <summary>
    /// The toxins on the skin: thin runs of acid
    /// </summary>
    private void DrawToxins(DrawingHandleWorld handle, EntityUid map, Angle eye)
    {
        const float pixel = 1f / EyeManager.PixelsPerMeter;
        var toxic = _entities.EntityQueryEnumerator<ST14ToxicSkinComponent, TransformComponent>();
        while (toxic.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid != map)
                continue;

            var height = _entities.TryGetComponent(uid, out ST14ZPhysicsComponent? zPhys) ? zPhys.LocalPosition : 0f;
            handle.SetTransform(Matrix3Helpers.CreateTransform(_transform.GetWorldPosition(xform), -eye));
            for (var i = 0; i < Runs; i++)
            {
                // each runs down somewhere else and at another moment
                var round = _timing.RealTime.TotalSeconds / RunTime + i / (double) Runs + uid.Id * 0.37;
                var part = (float) (round % 1);
                var across = MathF.Round(MathF.Sin((float) (Math.Floor(round) % 97) * 12.9898f + i * 78.233f) * 6f) * pixel;
                var bottom = MathF.Round(MathHelper.Lerp(8f, -12f, part * part)) * pixel + height * ST14SharedZLevelsSystem.ZLevelOffset;
                var alpha = MathF.Min(1f, (1f - part) * 3f);
                handle.DrawRect(new Box2(across, bottom + pixel, across + pixel, bottom + pixel * RunLength), RunColor.WithAlpha(alpha * 0.85f));
                handle.DrawRect(new Box2(across, bottom, across + pixel, bottom + pixel), RunEnd.WithAlpha(alpha));
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }
}
