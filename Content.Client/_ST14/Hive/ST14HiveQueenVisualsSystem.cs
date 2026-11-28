using Content.Client.DamageState;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Mobs;
using Robust.Client.GameObjects;

namespace Content.Client._ST14.Hive;

/// <summary>
/// The queen giving birth: while the server says she is laying, her idle sprite is swapped for the birth, played from
/// its first frame. Runs after the damage state visuals, which would otherwise show the idle layer again.
/// </summary>
public sealed partial class ST14HiveQueenVisualsSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private AppearanceSystem _appearance = default!;

    private const string LayingLayer = "ST14QueenLaying";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14HiveQueenComponent, AppearanceChangeEvent>(OnAppearanceChange,
            after: [typeof(DamageStateVisualizerSystem)]);
    }

    private void OnAppearanceChange(Entity<ST14HiveQueenComponent> ent, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is not { } sprite ||
            !_sprite.LayerMapTryGet((ent.Owner, sprite), LayingLayer, out var laying, false))
            return;

        _appearance.TryGetData<bool>(ent, ST14HiveQueenVisuals.Laying, out var isLaying, args.Component);
        if (_appearance.TryGetData<MobState>(ent, MobStateVisuals.State, out var state, args.Component) &&
            state == MobState.Dead)
            isLaying = false;

        var wasLaying = sprite[laying].Visible;
        _sprite.LayerSetVisible((ent.Owner, sprite), laying, isLaying);
        if (isLaying && !wasLaying)
            _sprite.LayerSetAnimationTime((ent.Owner, sprite), laying, 0f);

        if (_sprite.LayerMapTryGet((ent.Owner, sprite), DamageStateVisualLayers.Base, out var baseLayer, false))
        {
            _sprite.LayerSetVisible((ent.Owner, sprite), baseLayer, !isLaying);
            // back to idle from its first frame, where the birth ends
            if (!isLaying && wasLaying)
                _sprite.LayerSetAnimationTime((ent.Owner, sprite), baseLayer, 0f);
        }
    }
}
