using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Psionic;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Robust.Client.Audio;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Client._ST14.Psionic;

/// <summary>
/// What only an overloaded psionic sees, made on its own client: bugs that are not there rushing at it, a trooper of its
/// own who looks like a bug for a moment, and on the third stage the shadow, its own double gone dark. The bars of the
/// points and of the overload sit over the hands
/// </summary>
public sealed partial class ST14PsionicClientSystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;

    private const string VisionBug = "ST14PsiVisionBug";
    private const string Shadow = "ST14PsiShadow";
    private const float VisionSpeed = 5.5f;
    private static readonly TimeSpan VisionLife = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan DisguiseTime = TimeSpan.FromSeconds(1.5);
    private static readonly Color ShadowColor = new(0.06f, 0.05f, 0.09f, 0.93f);

    private static readonly SoundSpecifier VisionSound = new SoundCollectionSpecifier("ST14BugWarriorAlarm", AudioParams.Default.WithVolume(-4f));

    private readonly List<(EntityUid Bug, TimeSpan End)> _visions = new();
    private readonly List<(EntityUid Ally, EntityUid Bug, TimeSpan End)> _disguises = new();
    private readonly HashSet<Entity<HumanoidProfileComponent>> _humans = new();

    private TimeSpan _nextVision;
    private TimeSpan _nextDisguise;
    private EntityUid? _shadow;
    private bool _shadowCopied;

    private ST14PsiBar? _bar;

    private void InitializeVisions()
    {
    }

    private void ShutdownVisions()
    {
        ClearVisions();
        RemoveShadow();
        _bar?.Orphan();
        _bar = null;
    }

    private void UpdateVisions(float frameTime)
    {
        var now = _timing.RealTime;
        var local = _player.LocalEntity;
        ST14PsionicComponent? comp = null;
        if (local == null || !TryComp(local, out comp))
        {
            ClearVisions();
            RemoveShadow();
            UpdateBar(null);
            return;
        }

        UpdateBar(comp);

        var stage = (int) MathF.Floor(comp.Overload + 0.0001f);
        var visions = stage >= 2 && !comp.ShadowActive && !_mobState.IsIncapacitated(local.Value);

        if (visions && now >= _nextVision)
        {
            _nextVision = now + TimeSpan.FromSeconds(_random.NextFloat(5f, 10f));
            SpawnVision(local.Value, now);
        }

        if (visions && now >= _nextDisguise)
        {
            _nextDisguise = now + TimeSpan.FromSeconds(_random.NextFloat(12f, 20f));
            Disguise(local.Value, now);
        }

        if (!visions)
        {
            _nextVision = TimeSpan.Zero;
            _nextDisguise = now + TimeSpan.FromSeconds(_random.NextFloat(4f, 8f));
        }

        MoveVisions(local.Value, frameTime, now, !visions);
        UpdateDisguises(now, !visions);
        UpdateShadow(local.Value, comp, frameTime);
    }

    #region Visions

    private void SpawnVision(EntityUid local, TimeSpan now)
    {
        var xform = Transform(local);
        if (xform.MapUid == null)
            return;

        var here = _transform.GetWorldPosition(xform);
        var from = here + _random.NextAngle().ToVec() * _random.NextFloat(8f, 11f);
        var bug = Spawn(VisionBug, new MapCoordinates(from, xform.MapID));
        _visions.Add((bug, now + VisionLife));
        _audio.PlayEntity(VisionSound, Filter.Local(), bug, false);
    }

    private void MoveVisions(EntityUid local, float frameTime, TimeSpan now, bool clear)
    {
        var here = _transform.GetWorldPosition(local);
        for (var i = _visions.Count - 1; i >= 0; i--)
        {
            var (bug, end) = _visions[i];
            if (Deleted(bug))
            {
                _visions.RemoveAt(i);
                continue;
            }

            var at = _transform.GetWorldPosition(bug);
            var way = here - at;
            // it reaches the psionic and is not there
            if (clear || now >= end || way.Length() < 0.9f || Transform(bug).MapID != Transform(local).MapID)
            {
                QueueDel(bug);
                _visions.RemoveAt(i);
                continue;
            }

            var step = Vector2.Normalize(way) * MathF.Min(way.Length(), VisionSpeed * frameTime);
            _transform.SetWorldPosition(bug, at + step);
            _transform.SetWorldRotation(bug, Angle.FromWorldVec(way));
        }
    }

    /// <summary>
    /// A trooper near looks like a bug for a moment
    /// </summary>
    private void Disguise(EntityUid local, TimeSpan now)
    {
        _humans.Clear();
        _lookup.GetEntitiesInRange(Transform(local).Coordinates, 9f, _humans);
        var choices = _humans.Where(h => h.Owner != local && !_mobState.IsIncapacitated(h) &&
                                         TryComp<SpriteComponent>(h, out var s) && s.Visible &&
                                         _disguises.All(d => d.Ally != h.Owner)).ToList();
        if (choices.Count == 0)
            return;

        var ally = _random.Pick(choices).Owner;
        var bug = Spawn(VisionBug, Transform(ally).Coordinates);
        _transform.SetWorldRotation(bug, _transform.GetWorldRotation(ally));
        _sprite.SetVisible(ally, false);
        _disguises.Add((ally, bug, now + DisguiseTime));
    }

    private void UpdateDisguises(TimeSpan now, bool clear)
    {
        for (var i = _disguises.Count - 1; i >= 0; i--)
        {
            var (ally, bug, end) = _disguises[i];
            if (!clear && now < end && !Deleted(ally) && !Deleted(bug))
            {
                _transform.SetCoordinates(bug, Transform(ally).Coordinates);
                _transform.SetWorldRotation(bug, _transform.GetWorldRotation(ally));
                continue;
            }

            if (!Deleted(ally))
                _sprite.SetVisible(ally, true);
            if (!Deleted(bug))
                QueueDel(bug);
            _disguises.RemoveAt(i);
        }
    }

    private void ClearVisions()
    {
        foreach (var (bug, _) in _visions)
        {
            if (!Deleted(bug))
                QueueDel(bug);
        }

        _visions.Clear();
        UpdateDisguises(TimeSpan.MaxValue, true);
    }

    #endregion

    #region Shadow

    private void UpdateShadow(EntityUid local, ST14PsionicComponent comp, float frameTime)
    {
        if (!comp.ShadowActive)
        {
            RemoveShadow();
            return;
        }

        var xform = Transform(local);
        if (_shadow == null || Deleted(_shadow.Value) || Transform(_shadow.Value).MapID != xform.MapID)
        {
            RemoveShadow();
            _shadow = Spawn(Shadow, new MapCoordinates(comp.ShadowPosition, xform.MapID));
            _shadowCopied = false;
        }

        var shadow = _shadow.Value;

        // the dark double wears the psionic's own look
        if (!_shadowCopied && TryComp<SpriteComponent>(local, out var original) && TryComp<SpriteComponent>(shadow, out var sprite))
        {
            _sprite.CopySprite((local, original), (shadow, sprite));
            _sprite.SetRotation((shadow, sprite), Angle.Zero);
            _shadowCopied = true;
        }

        if (TryComp<SpriteComponent>(shadow, out var dark))
        {
            var time = (float) _timing.RealTime.TotalSeconds;
            _sprite.SetColor((shadow, dark), ShadowColor.WithAlpha(0.85f + 0.08f * MathF.Sin(time * 9f)));
        }

        // the server says where it is ten times a second, the client glides it there
        var at = _transform.GetWorldPosition(shadow);
        var to = comp.ShadowPosition;
        var lerp = Math.Clamp(frameTime * 10f, 0f, 1f);
        var next = Vector2.Lerp(at, to, lerp);
        _transform.SetWorldPosition(shadow, next);

        var look = _transform.GetWorldPosition(xform) - next;
        if (look.LengthSquared() > 0.01f)
            _transform.SetWorldRotation(shadow, Angle.FromWorldVec(look));
    }

    private void RemoveShadow()
    {
        if (_shadow is { } shadow && !Deleted(shadow))
            QueueDel(shadow);

        _shadow = null;
        _shadowCopied = false;
    }

    #endregion

    #region Bar

    private void UpdateBar(ST14PsionicComponent? comp)
    {
        var screen = _ui.ActiveScreen;
        if (comp == null || screen == null)
        {
            _bar?.Orphan();
            return;
        }

        _bar ??= new ST14PsiBar();
        if (_bar.Parent != screen)
        {
            _bar.Orphan();
            screen.AddChild(_bar);
            _bar.Place();
        }

        _bar.Points = comp.Points / MathF.Max(1f, comp.MaxPoints);
        _bar.Overload = comp.Overload;
        _bar.Shadow = comp.ShadowActive;
    }

    #endregion
}
