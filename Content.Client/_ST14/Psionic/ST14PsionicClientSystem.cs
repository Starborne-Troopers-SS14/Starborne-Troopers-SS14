using System.Numerics;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Psionic;
using Robust.Client.Player;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Psionic;

/// <summary>
/// The phantom trooper takes the look of its psionic. The troopers see it shimmer and know it for a phantom, a bug
/// sees a trooper like any other. The psionic sees the dangers it feels glow at the edge of the screen
/// </summary>
public sealed partial class ST14PsionicClientSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;

    private static readonly Color PhantomTint = Color.FromHex("#C8B8FF");

    /// <summary>
    /// Dangers felt lately: the world direction to them and when they were felt
    /// </summary>
    public readonly List<(Vector2 Direction, TimeSpan Start)> Warnings = new();

    public static readonly TimeSpan WarningTime = TimeSpan.FromSeconds(1.6);

    private readonly HashSet<EntityUid> _copied = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<ST14PremonitionEvent>(OnPremonition);
        SubscribeLocalEvent<ST14PsiPhantomComponent, ComponentShutdown>(OnPhantomShutdown);

        _overlays.AddOverlay(new ST14PremonitionOverlay());
        _overlays.AddOverlay(new ST14PsiOverloadOverlay());
        InitializeVisions();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<ST14PremonitionOverlay>();
        _overlays.RemoveOverlay<ST14PsiOverloadOverlay>();
        ShutdownVisions();
    }

    private void OnPremonition(ST14PremonitionEvent ev)
    {
        if (ev.Direction.LengthSquared() < 0.0001f)
            return;

        Warnings.Add((ev.Direction, _timing.RealTime));
    }

    private void OnPhantomShutdown(Entity<ST14PsiPhantomComponent> ent, ref ComponentShutdown args)
    {
        _copied.Remove(ent.Owner);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.RealTime;
        Warnings.RemoveAll(w => now - w.Start > WarningTime);
        UpdateVisions(frameTime);

        var time = (float) now.TotalSeconds;
        var bug = _player.LocalEntity is { } local && _hive.IsHive(local);
        var query = EntityQueryEnumerator<ST14PsiPhantomComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var phantom, out var sprite))
        {
            // the psionic may come into view after its phantom: until then the phantom wears the plain look
            if (!_copied.Contains(uid) && phantom.Source is { } source && TryComp<SpriteComponent>(source, out var original))
            {
                _sprite.CopySprite((source, original), (uid, sprite));
                _sprite.SetRotation((uid, sprite), Angle.Zero);
                _copied.Add(uid);
            }

            if (bug)
            {
                _sprite.SetColor((uid, sprite), Color.White);
                continue;
            }

            var flicker = 0.5f + 0.12f * MathF.Sin(time * 5.3f + uid.Id) + 0.06f * MathF.Sin(time * 17f + uid.Id * 3);
            _sprite.SetColor((uid, sprite), PhantomTint.WithAlpha(flicker));
        }
    }
}
