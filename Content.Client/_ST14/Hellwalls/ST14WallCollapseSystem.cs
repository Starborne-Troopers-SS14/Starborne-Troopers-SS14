using System.Numerics;
using Content.Shared._ST14.Hellwalls;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Shared.Animations;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Client._ST14.Hellwalls;

/// <summary>
/// A tile of a wall comes down: bits of it fall from its height and scatter, and a cloud of dust goes up
/// </summary>
public sealed partial class ST14WallCollapseSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private AnimationPlayerSystem _animations = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private static readonly EntProtoId Chip = "ST14WallChip";
    private static readonly EntProtoId Dust = "ST14WallDust";
    private static readonly string[] Chips = { "chip1", "chip2", "chip3", "chip4", "chip5", "chip6" };
    private static readonly string[] Clouds = { "dust1", "dust2", "dust3" };
    private const string Flight = "st14-wall-chip";

    /// <summary>
    /// The walkway of a wall is drawn this high over its tile
    /// </summary>
    private const float Height = 1.3f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14WallCollapseComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<ST14WallCollapseComponent> ent, ref ComponentStartup args)
    {
        var at = Transform(ent).Coordinates;
        if (!at.IsValid(EntityManager))
            return;

        for (var i = _random.Next(12, 17); i > 0; i--)
        {
            Throw(at.Offset(new Vector2(_random.NextFloat(-0.45f, 0.45f), _random.NextFloat(-0.4f, 0.3f))));
        }

        // thin where the walkway was, thick at the foot
        Puff(at.Offset(new Vector2(_random.NextFloat(-0.25f, 0.25f), Height)), 0.6f);
        Puff(at.Offset(new Vector2(_random.NextFloat(-0.3f, 0.3f), Height * 0.55f)), 0.8f);
        Puff(at.Offset(new Vector2(_random.NextFloat(-0.15f, 0.15f), 0.1f)), 1f);
    }

    /// <summary>
    /// A bit falls from somewhere on the wall, hops once and lies there for a moment
    /// </summary>
    private void Throw(EntityCoordinates at)
    {
        var chip = SpawnAttachedTo(Chip, at);
        var sprite = Comp<SpriteComponent>(chip);
        _sprite.LayerSetRsiState((chip, sprite), 0, _random.Pick(Chips));

        var way = _random.NextAngle().ToVec() * _random.NextFloat(0.15f, 1.1f);
        way.Y *= 0.7f;
        var height = _random.NextFloat(0.2f, Height);
        var rise = _random.NextFloat(0.05f, 0.35f);
        // it goes up a little first and then falls the whole height
        var time = 0.18f + 0.26f * MathF.Sqrt(height + rise) + 0.1f * rise;

        var fall = new AnimationTrackComponentProperty
        {
            ComponentType = typeof(SpriteComponent),
            Property = nameof(SpriteComponent.Offset),
            InterpolationMode = AnimationInterpolationMode.Linear,
        };

        const int steps = 8;
        for (var i = 0; i <= steps; i++)
        {
            var share = i / (float) steps;
            var up = height * (1f - share * share) + 4f * rise * share * (1f - share);
            fall.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(way * share * 0.8f + new Vector2(0f, up), i == 0 ? 0f : time / steps));
        }

        fall.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(way * 0.91f + new Vector2(0f, 0.09f), 0.07f));
        fall.KeyFrames.Add(new AnimationTrackProperty.KeyFrame(way, 0.07f));

        var lies = time + 0.14f + 0.3f;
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

        _animations.Play(chip, new Animation { Length = TimeSpan.FromSeconds(lies + 0.35f), AnimationTracks = { fall, fade } }, Flight);
    }

    private void Puff(EntityCoordinates at, float strength)
    {
        var dust = SpawnAttachedTo(Dust, at);
        var sprite = Comp<SpriteComponent>(dust);
        _sprite.LayerSetRsiState((dust, sprite), 0, _random.Pick(Clouds));
        _sprite.SetColor((dust, sprite), Color.White.WithAlpha(strength));
    }
}
