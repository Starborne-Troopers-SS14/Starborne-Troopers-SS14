using System.Numerics;
using Content.Shared._ST14.Caves;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Animations;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Client._ST14.Caves;

/// <summary>
/// Stones and dust where a bug digs: a blow at the rock knocks off a chip or two, and when a stretch gives way a whole
/// load of them comes down
/// </summary>
public sealed partial class ST14DigEffectsSystem : EntitySystem
{
    private static readonly EntProtoId Stone = "ST14DigStone";
    private static readonly EntProtoId Dust = "ST14DigDust";
    private const string Flight = "st14-dig-stone";

    /// <summary>
    /// The heaps of stones that are small enough to fly
    /// </summary>
    private static readonly string[] Chips = ["rubble_3", "rubble_5", "rubble_6", "rubble_7", "rubble_15", "rubble_16", "rubble_17"];

    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private AnimationPlayerSystem _animations = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<ST14DigEffectEvent>(OnDig);
    }

    private void OnDig(ST14DigEffectEvent ev)
    {
        var at = GetCoordinates(ev.At);
        if (!at.IsValid(EntityManager))
            return;

        var back = ev.Way.LengthSquared() > 0.01f ? -Vector2.Normalize(ev.Way) : Vector2.UnitY;
        for (var i = ev.Falls ? _random.Next(7, 11) : _random.Next(1, 4); i > 0; i--)
        {
            Throw(at.Offset(_random.NextVector2(ev.Falls ? 1.3f : 0.35f)), back, ev.Falls);
        }

        for (var i = ev.Falls ? 4 : 1; i > 0; i--)
        {
            Puff(at.Offset(_random.NextVector2(ev.Falls ? 1.2f : 0.2f)), ev.Falls ? _random.NextFloat(1.3f, 2f) : 0.55f, ev.Falls ? 0.75f : 0.45f);
        }
    }

    /// <summary>
    /// A stone flies back past the digger in a bow, falls, and is gone a moment later
    /// </summary>
    private void Throw(EntityCoordinates at, Vector2 back, bool falls)
    {
        var stone = SpawnAttachedTo(Stone, at);
        var sprite = Comp<SpriteComponent>(stone);
        _sprite.LayerSetRsiState((stone, sprite), 0, _random.Pick(Chips));
        _sprite.SetScale((stone, sprite), new Vector2(_random.NextFloat(0.28f, falls ? 0.75f : 0.45f)));

        var way = Angle.FromDegrees(_random.NextFloat(-65f, 65f)).RotateVec(back) * _random.NextFloat(0.3f, falls ? 1.5f : 1f);
        var height = _random.NextFloat(0.25f, falls ? 0.9f : 0.55f);
        var time = 0.22f + height * 0.38f;
        var bow = new AnimationTrackComponentProperty
        {
            ComponentType = typeof(SpriteComponent),
            Property = nameof(SpriteComponent.Offset),
            InterpolationMode = AnimationInterpolationMode.Linear,
        };

        // the bow, then one small hop
        const int steps = 7;
        for (var i = 0; i <= steps; i++)
        {
            var share = i / (float) steps;
            bow.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(way * share * 0.85f + new Vector2(0f, 4f * height * share * (1f - share)), i == 0 ? 0f : time / steps));
        }

        var hop = time * 0.18f;
        bow.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(way * 0.93f + new Vector2(0f, height * 0.16f), hop));
        bow.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(way, hop));
        var lies = time + 2f * hop + 0.25f;
        var fade = new AnimationTrackComponentProperty
        {
            ComponentType = typeof(SpriteComponent),
            Property = nameof(SpriteComponent.Color),
            InterpolationMode = AnimationInterpolationMode.Linear,
            KeyFrames =
            {
                new AnimationTrackProperty.KeyFrame(Color.White, 0f),
                new AnimationTrackProperty.KeyFrame(Color.White, lies),
                new AnimationTrackProperty.KeyFrame(Color.White.WithAlpha(0f), 0.35f),
            },
        };

        _animations.Play(stone, new Animation { Length = TimeSpan.FromSeconds(lies + 0.35f), AnimationTracks = { bow, fade } }, Flight);
    }

    private void Puff(EntityCoordinates at, float size, float strength)
    {
        var dust = SpawnAttachedTo(Dust, at);
        var sprite = Comp<SpriteComponent>(dust);
        _sprite.SetScale((dust, sprite), new Vector2(size));
        _sprite.SetColor((dust, sprite), Color.FromHex("#8A7258").WithAlpha(strength));
    }
}
