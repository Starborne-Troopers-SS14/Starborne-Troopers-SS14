using Content.Shared._ST14.Sectors;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// The level as it is drawn on the battle map
/// </summary>
public sealed partial class ST14TunnelGround
{
    /// <summary>
    /// The holes in the floor of a cave, each a small pit of its own
    /// </summary>
    private readonly HashSet<int> _holes = new();

    /// <summary>
    /// The floor right under the arches
    /// </summary>
    private readonly HashSet<int> _exits = new();

    /// <summary>
    /// The way under an arch is two tiles wide and deep, a tile in from the one the arch stands on
    /// </summary>
    private void TakeExit(int x, int y)
    {
        for (var dy = 0; dy < 2; dy++)
        {
            for (var dx = 1; dx < 3; dx++)
            {
                if (IsInside(x + dx, y + dy))
                    _exits.Add(At(x + dx, y + dy));
            }
        }
    }

    /// <summary>
    /// What a tile is on the map. The rocks lying about are left out, whoever digs can push them aside
    /// </summary>
    public ST14UndergroundTile TileAt(int x, int y)
    {
        if (!IsOpen(x, y))
            return ST14UndergroundTile.Rock;

        var at = At(x, y);
        if (_void[at] || _holes.Contains(at))
            return ST14UndergroundTile.Chasm;

        if (!IsFloor(x, y))
            return ST14UndergroundTile.Wall;

        return _exits.Contains(at) ? ST14UndergroundTile.Exit : ST14UndergroundTile.Floor;
    }
}
