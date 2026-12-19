using System.Numerics;
using Content.Shared._ST14.Weapons;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Weapons;

/// <summary>
/// The bullet the eye catches. The shots of the local player are drawn the moment they are fired, without waiting
/// for the server
/// </summary>
public sealed partial class ST14ShotSystem : SharedST14ShotSystem
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;

    /// <summary>
    /// Tiles a second. The hit is long decided, this is only what the eye catches
    /// </summary>
    private const float BulletSpeed = 60f;

    private readonly FlyBySoundComponent _flyBy = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<ST14TracerEvent>(OnTracer);
    }

    /// <summary>
    /// The local player pulled the trigger
    /// </summary>
    public void PredictShot(Entity<GunComponent> gun, EntProtoId ammo, EntityUid? user, EntityCoordinates from, EntityCoordinates to)
    {
        if (!_timing.IsFirstTimePredicted || user is not { } shooter || Transform(shooter).MapUid is not { } map ||
            !_prototypes.TryIndex(ammo, out var proto) ||
            !proto.TryGetComponent<ST14InstantBulletComponent>(out var instant, Factory))
            return;

        var start = Xform.ToMapCoordinates(from).Position;
        var aim = Xform.ToMapCoordinates(to).Position;
        var line = aim - start;
        if (line.LengthSquared() < 0.0001f)
            return;

        proto.TryGetComponent<ProjectileComponent>(out var projectile, Factory);

        if (proto.TryGetComponent<ProjectileSpreadComponent>(out var spread, Factory) && spread.Count > 1)
        {
            for (var i = 0; i < spread.Count; i++)
            {
                Show(line.ToAngle() + spread.Spread * ((float) i / (spread.Count - 1) - 0.5f));
            }

            return;
        }

        Show(line.ToAngle() + NextAngle(gun));
        return;

        void Show(Angle angle)
        {
            var path = GetPath(gun, shooter, map, start, angle.ToVec(), aim, gun.Comp.Target, instant.Range);
            var length = Vector2.Distance(path.Start, path.End);
            var impact = path.Hit != null ? projectile?.ImpactEffect : null;
            if (length > 0.01f)
            {
                var muzzle = (path.End - path.Start) / length * MathF.Min(GetMuzzleDistance(gun), length);
                DrawBullet(instant.Tracer, path with { Start = path.Start + muzzle }, impact);
            }
            else if (impact != null)
                Spawn(impact, new EntityCoordinates(path.EndMap, path.End));
        }
    }

    /// <summary>
    /// Off the line to the cursor, as the server will have it
    /// </summary>
    private Angle NextAngle(Entity<GunComponent> gun)
    {
        var spread = EnsureComp<ST14PredictedSpreadComponent>(gun);
        // several bullets of one shot go one way
        if (spread.LastFire != gun.Comp.NextFire)
        {
            spread.Current = NextSpread(gun.Comp, spread.Current, spread.LastFire, _timing.CurTime);
            spread.LastFire = gun.Comp.NextFire;
        }

        return new Angle(spread.Current.Theta * SpreadRoll(GetNetEntity(gun), gun.Comp.NextFire));
    }

    private void OnTracer(ST14TracerEvent ev)
    {
        if (!TryGetEntity(ev.StartMap, out var startMap) || !TryGetEntity(ev.EndMap, out var endMap))
            return;

        var path = new ST14ShotPath(startMap.Value, endMap.Value, ev.Start, ev.End, ev.StartHeight, ev.EndHeight, null);
        DrawBullet(ev.Tracer, path);
        PlayFlyBy(path);
    }

    /// <summary>
    /// A bullet that passes close by whistles now and then
    /// </summary>
    private void PlayFlyBy(ST14ShotPath path)
    {
        if (_player.LocalEntity is not { } player || Transform(player).MapUid != path.EndMap)
            return;

        var line = path.End - path.Start;
        var position = Xform.GetWorldPosition(player);
        var part = Math.Clamp(Vector2.Dot(position - path.Start, line) / MathF.Max(line.LengthSquared(), 0.01f), 0f, 1f);
        if (Vector2.Distance(position, path.Start + line * part) <= _flyBy.Range && _random.Prob(_flyBy.Prob))
            _audio.PlayEntity(_flyBy.Sound, Filter.Local(), player, false);
    }

    /// <summary>
    /// Between two levels each one shows its own half of the way, so the bullet is seen from both
    /// </summary>
    /// <param name="impact">Shown where the bullet lands, once it gets there</param>
    private void DrawBullet(string bullet, ST14ShotPath path, string? impact = null)
    {
        if (path.StartMap == path.EndMap || !_zLevels.TryGetZLevelOffset(path.StartMap, path.EndMap, out var offset))
        {
            if (Launch(bullet, path.StartMap, path.Start, path.End, path.StartHeight, path.EndHeight, impact: impact) == 0f && impact != null)
                Spawn(impact, new EntityCoordinates(path.EndMap, path.End));
            return;
        }

        var middle = (path.Start + path.End) / 2f;
        var height = (path.StartHeight + path.EndHeight + offset) / 2f;
        var flown = Launch(bullet, path.StartMap, path.Start, middle, path.StartHeight, height);
        if (Launch(bullet, path.EndMap, middle, path.End, height - offset, path.EndHeight, flown, impact) == 0f && impact != null)
            Spawn(impact, new EntityCoordinates(path.EndMap, path.End));
    }

    /// <param name="delay">Tiles the bullet flies before it comes into sight here</param>
    private float Launch(string bullet, EntityUid map, Vector2 start, Vector2 end, float startHeight, float endHeight, float delay = 0f, string? impact = null)
    {
        // who stands higher is drawn higher up the screen
        var up = (-_eye.CurrentEye.Rotation).RotateVec(Vector2.UnitY) * ST14SharedZLevelsSystem.ZLevelOffset;
        start += up * startHeight;
        end += up * endHeight;

        var line = end - start;
        var length = line.Length();
        if (length < 0.05f)
            return 0f;

        var uid = Spawn(bullet, new EntityCoordinates(map, start));
        Xform.SetWorldRotationNoLerp(uid, line.ToWorldAngle());
        if (delay > 0f && TryComp<SpriteComponent>(uid, out var sprite))
            _sprite.SetVisible((uid, sprite), false);

        var tracer = EnsureComp<ST14TracerComponent>(uid);
        tracer.Start = Transform(uid).LocalPosition;
        tracer.Way = line;
        tracer.Flown = -delay;
        tracer.Impact = impact;
        tracer.ImpactAt = new EntityCoordinates(map, end - up * endHeight);
        return length;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var query = EntityQueryEnumerator<ST14TracerComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var tracer, out var sprite, out var xform))
        {
            var length = tracer.Way.Length();
            if (tracer.Flown >= length)
            {
                if (tracer.Impact != null)
                    Spawn(tracer.Impact, tracer.ImpactAt);

                QueueDel(uid);
                continue;
            }

            if (tracer.Flown >= 0f)
            {
                _sprite.SetVisible((uid, sprite), true);
                Xform.SetLocalPositionNoLerp(uid, tracer.Start + tracer.Way * (tracer.Flown / length), xform);
            }

            // the first frame shows the bullet at the barrel, however long the frame was
            tracer.Flown += BulletSpeed * frameTime;
        }
    }
}

[RegisterComponent]
public sealed partial class ST14TracerComponent : Component
{
    public Vector2 Start;
    public Vector2 Way;
    public float Flown;
    public string? Impact;
    public EntityCoordinates ImpactAt;
}

/// <summary>
/// The spread of a gun in the hands of the local player. The server keeps its own and does not send it
/// </summary>
[RegisterComponent]
public sealed partial class ST14PredictedSpreadComponent : Component
{
    public Angle Current;
    public TimeSpan LastFire;
}
