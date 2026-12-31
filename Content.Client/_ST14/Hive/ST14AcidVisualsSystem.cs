using System.Numerics;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace Content.Client._ST14.Hive;

/// <summary>
/// Pools of acid run out quickly and dry up slowly, each tile shows its own quarter. What lies on top of a wall is drawn as
/// high as the wall is
/// </summary>
public sealed partial class ST14AcidVisualsSystem : EntitySystem
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private const float RunOut = 0.3f;
    private const float DryUp = 3f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14AcidPoolComponent, AfterAutoHandleStateEvent>(OnPoolState);
    }

    private void OnPoolState(Entity<ST14AcidPoolComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            _sprite.LayerSetRsiState((ent, sprite), 0, $"pool_{ent.Comp.Quarter.X}{ent.Comp.Quarter.Y}");
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var up = (-_eye.CurrentEye.Rotation).RotateVec(Vector2.UnitY) * ST14SharedZLevelsSystem.ZLevelOffset;
        var lifted = EntityQueryEnumerator<ST14LiftComponent, SpriteComponent, TransformComponent>();
        while (lifted.MoveNext(out var uid, out var lift, out var sprite, out var xform))
        {
            if (lift.Height != 0f)
                _sprite.SetOffset((uid, sprite), sprite.NoRotation ? new Vector2(0f, up.Length() * lift.Height) : (-_transform.GetWorldRotation(xform)).RotateVec(up * lift.Height));
        }

        var now = _timing.CurTime;
        var pools = EntityQueryEnumerator<ST14AcidPoolComponent, SpriteComponent>();
        while (pools.MoveNext(out var uid, out var pool, out var sprite))
        {
            var age = (float) (now - pool.Start).TotalSeconds / RunOut;
            var left = (float) (pool.End - now).TotalSeconds / DryUp;
            _sprite.SetColor((uid, sprite), Color.White.WithAlpha(Math.Clamp(MathF.Min(age, left), 0f, 1f)));
        }
    }
}
