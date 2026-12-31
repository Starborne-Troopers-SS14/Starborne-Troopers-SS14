/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 */

using System.Numerics;
using JetBrains.Annotations;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._ST14.ZLevels.Core.EntitySystems;

public abstract partial class ST14SharedZLevelsSystem
{
    /// <summary>
    /// ST14: how many levels of open air there are over a point: in a cave none, on the surface all the way to the sky
    /// </summary>
    [PublicAPI]
    public int GetOpenLevelsAbove(EntityUid map, Vector2 point)
    {
        var open = 0;
        while (TryMapUp(map, out var above) && !HasFloor(above, point))
        {
            map = above;
            open++;
        }

        return open;
    }

    /// <summary>
    /// ST14: what something that comes down from above lands on at a point: the walkway of a wall, a step of stairs, or the
    /// floor of a level. A body standing there is on the level <paramref name="landing"/> gives, that high over its floor
    /// </summary>
    /// <param name="map">The level it was thrown from</param>
    /// <param name="open">How many levels over that one it flies, see <see cref="GetOpenLevelsAbove"/></param>
    [PublicAPI]
    public bool TryGetLanding(EntityUid map, int open, Vector2 point, out ST14Landing landing)
    {
        for (var i = 0; i < open && TryMapUp(map, out var above); i++)
        {
            map = above;
        }

        while (true)
        {
            if (TryGetHighGround(map, point, out var holder, out var height))
            {
                // the top of a wall is on the level above the one its foot stands on
                var level = map;
                while (height >= 1f && TryMapUp(level, out var above))
                {
                    level = above;
                    height -= 1f;
                }

                landing = new ST14Landing(level, height, default, holder);
                return true;
            }

            if (HasFloor(map, point, out var tile))
            {
                landing = new ST14Landing(map, 0f, tile, null);
                return true;
            }

            if (!TryMapDown(map, out var below))
            {
                landing = default;
                return false;
            }

            map = below;
        }
    }

    /// <summary>
    /// ST14: whether a level has a floor at the point, whatever grid it belongs to
    /// </summary>
    [PublicAPI]
    public bool HasFloor(EntityUid map, Vector2 point)
    {
        return HasFloor(map, point, out _);
    }

    private bool TryGetHighGround(EntityUid map, Vector2 point, out EntityUid holder, out float height)
    {
        holder = default;
        height = 0f;
        if (!_map.TryFindGridAt(map, point, out var gridUid, out var grid))
            return false;

        var query = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, _map.WorldToTile(gridUid, grid, point));
        while (query.MoveNext(out var uid))
        {
            if (!_zHighGroundQuery.TryComp(uid, out var comp) ||
                GetHighGroundHeight(uid.Value, comp, gridUid, grid, point) is not { } found ||
                found < height)
                continue;

            holder = uid.Value;
            height = found;
        }

        return holder.IsValid();
    }

    private bool HasFloor(EntityUid map, Vector2 point, out TileRef tile)
    {
        tile = default;
        return _map.TryFindGridAt(map, point, out var gridUid, out var grid) &&
               _map.TryGetTileRef(gridUid, grid, point, out tile) &&
               !tile.Tile.IsEmpty;
    }
}

/// <summary>
/// ST14: where something comes down out of the air
/// </summary>
/// <param name="Map">The level somebody standing there is on</param>
/// <param name="Height">How high over the floor of that level, in levels: 0 on the ground, 0.9 on top of a wall</param>
/// <param name="Tile">The floor there, nothing on top of a wall</param>
/// <param name="Holder">The wall or the stairs it came down on</param>
public readonly record struct ST14Landing(EntityUid Map, float Height, TileRef Tile, EntityUid? Holder);
