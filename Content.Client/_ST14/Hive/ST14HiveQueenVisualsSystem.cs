using Content.Shared._ST14.Hive.Components;
using Robust.Client.GameObjects;

namespace Content.Client._ST14.Hive;

/// <summary>
/// The queen giving birth: while the server says she is laying, <see cref="ST14BugWalkSystem"/> plays the birth of her
/// rig over her breathing
/// </summary>
public sealed partial class ST14HiveQueenVisualsSystem : EntitySystem
{
    [Dependency] private AppearanceSystem _appearance = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14HiveQueenComponent, AppearanceChangeEvent>(OnAppearanceChange);
    }

    private void OnAppearanceChange(Entity<ST14HiveQueenComponent> ent, ref AppearanceChangeEvent args)
    {
        _appearance.TryGetData<bool>(ent, ST14HiveQueenVisuals.Laying, out var laying, args.Component);

        var walk = EnsureComp<ST14BugWalkVisualsComponent>(ent);
        walk.Birth = laying ? walk.Birth ?? 0f : null;
    }
}
