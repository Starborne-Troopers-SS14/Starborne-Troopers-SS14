/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 */

using System.Numerics;
using Robust.Shared.Analyzers;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.Maps;
using Content.Shared.Toggleable;
using JetBrains.Annotations;
using Robust.Shared.Map;

namespace Content.Shared._ST14.ZLevels.Core.EntitySystems;

public abstract partial class ST14SharedZLevelsSystem
{
    [Dependency] protected ITileDefinitionManager TilDefMan = null!;

    [SubscribeLocalEvent]
    private void OnToggleLookUp(Entity<ST14ZLevelViewerComponent> entity, ref ToggleActionEvent args)
    {
        if (args.Handled)
            return;

        if (args.Action.Owner != entity.Comp.ActionEntity)
            return;

        args.Handled = true;

        entity.Comp.LookUp = !entity.Comp.LookUp;
        DirtyField(entity, entity.Comp, nameof(ST14ZLevelViewerComponent.LookUp));

        _actions.SetToggled(entity.Comp.ActionEntity, entity.Comp.LookUp);
    }

    /// <summary>
    /// Calculates how many z-levels above the entity's current position are visible (i.e. not blocked by an opaque tile),
    /// up to <see cref="MaxZLevelsAboveRendering"/>.
    /// </summary>
    public int GetVisibleZLevelsAbove(EntityUid ent, Entity<ST14ZMapComponent?>? currentMapUid = null)
    {
        currentMapUid ??= Transform(ent).MapUid;

        if (currentMapUid is null)
            return 0;

        if (!TryMapUp(currentMapUid.Value, out var checkingMap))
            return 0;

        var worldPos = _transform.GetWorldPosition(ent);
        var visibleLevels = 0;

        for (var i = 1; i <= MaxZLevelsAboveRendering; i++)
        {
            // No grid or no chunk at this position means there's simply nothing there (open space),
            // not an opaque roof, so it shouldn't block sight upward. Mirrors HasOpaqueAbove below.
            if (_map.TryFindGridAt(checkingMap, worldPos, out var gridUid, out var grid) &&
                _map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef))
            {
                var tileDef = (ContentTileDefinition)TilDefMan[tileRef.Tile.TypeId];
                if (!tileDef.Transparent)
                    break;
            }

            visibleLevels++;

            if (i == MaxZLevelsAboveRendering || !TryMapUp(checkingMap.AsNullable(), out checkingMap))
                break;
        }

        return visibleLevels;
    }

    /// <summary>
    /// Checks whether any grid on the map above has an opaque (non-transparent) tile at the given world position.
    /// </summary>
    [PublicAPI]
    public bool HasOpaqueAbove(Vector2 worldPos, Entity<ST14ZMapComponent?> currentMap)
    {
        if (!TryMapUp(currentMap, out var mapAboveUid))
            return false;

        if (!_map.TryFindGridAt(mapAboveUid, worldPos, out var gridUid, out var grid))
            return false;

        if (!_map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef))
            return false;

        return !((ContentTileDefinition)TilDefMan[tileRef.Tile.TypeId]).Transparent;
    }
}
