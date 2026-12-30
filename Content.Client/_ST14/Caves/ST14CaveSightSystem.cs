using Content.Shared._ST14.Hive;
using Content.Shared._ST14.ZLevels.Core.Components;
using Robust.Client.Player;

namespace Content.Client._ST14.Caves;

/// <summary>
/// The hive sees in its caves, where everybody else needs a light: for a bug the roofs under the ground are drawn in the
/// light it sees by, not in their black
/// </summary>
public sealed partial class ST14CaveSightSystem : EntitySystem
{
    /// <summary>
    /// What a bug sees where nothing glows: every wall and every way, and still what glows stands out
    /// </summary>
    private static readonly Color Sight = Color.FromHex("#8C8A92");

    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;
    [Dependency] private EntityQuery<ST14ZMapComponent> _levelQuery = default!;

    /// <summary>
    /// The colour the player sees under the roofs of a level, nothing where they are as dark to him as they are
    /// </summary>
    public Color? Under(EntityUid map)
    {
        return _levelQuery.TryComp(map, out var level) && level.Depth < 0 && _player.LocalEntity is { } viewer && _hive.IsHive(viewer)
            ? Sight
            : null;
    }
}
