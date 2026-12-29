using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Sectors;

/// <summary>
/// What a tile of the level under a sector is on the battle map
/// </summary>
[Serializable, NetSerializable]
public enum ST14UndergroundTile : byte
{
    /// <summary>
    /// Nobody of the side has seen it yet
    /// </summary>
    Unknown,

    /// <summary>
    /// Solid rock
    /// </summary>
    Rock,

    /// <summary>
    /// The face of a wall, or a ledge: no rock, but nobody walks there either
    /// </summary>
    Wall,

    Floor,

    /// <summary>
    /// The floor has broken away, whoever steps there is gone
    /// </summary>
    Chasm,

    /// <summary>
    /// The floor of a way up to the surface
    /// </summary>
    Exit,
}

/// <summary>
/// Tiles of one kind that follow each other, counted row by row from the bottom left of the level
/// </summary>
/// <param name="Skip">Tiles left out since the end of the run before, nothing is said about those</param>
[Serializable, NetSerializable]
public readonly record struct ST14UndergroundRun(int Skip, int Length, ST14UndergroundTile Tile);

/// <summary>
/// The map of the level under one sector, as somebody knows it. The server keeps one for what is there and one for what
/// the troopers have seen of it, every client the one it was sent
/// </summary>
public sealed class ST14UndergroundSheet
{
    public const int Size = ST14SectorGeometry.Size;

    /// <summary>
    /// The level the caves and tunnels lie on, under the ground of a sector
    /// </summary>
    public const int Depth = -1;

    private readonly ST14UndergroundTile[] _tiles = new ST14UndergroundTile[Size * Size];

    public static bool IsInside(int x, int y)
    {
        return (uint) x < Size && (uint) y < Size;
    }

    public static int At(int x, int y)
    {
        return y * Size + x;
    }

    public ST14UndergroundTile this[int at] => _tiles[at];

    /// <summary>
    /// What is known of a tile, nothing about those outside of the level
    /// </summary>
    public ST14UndergroundTile Get(int x, int y)
    {
        return IsInside(x, y) ? _tiles[At(x, y)] : ST14UndergroundTile.Unknown;
    }

    /// <summary>
    /// Writes a tile down. False when it was known like that already
    /// </summary>
    public bool Set(int at, ST14UndergroundTile tile)
    {
        if (_tiles[at] == tile)
            return false;

        _tiles[at] = tile;
        return true;
    }

    public void Clear()
    {
        Array.Clear(_tiles);
    }

    /// <summary>
    /// Everything on the sheet, without what is not known
    /// </summary>
    public ST14UndergroundRun[] Pack()
    {
        var runs = new List<ST14UndergroundRun>();
        var end = 0;
        for (var at = 0; at < _tiles.Length;)
        {
            var from = at;
            var tile = _tiles[at];
            while (at < _tiles.Length && _tiles[at] == tile)
            {
                at++;
            }

            if (tile == ST14UndergroundTile.Unknown)
                continue;

            runs.Add(new ST14UndergroundRun(from - end, at - from, tile));
            end = at;
        }

        return runs.ToArray();
    }

    /// <summary>
    /// Only these tiles as they are now. They may come in any order and more than once, the list is sorted
    /// </summary>
    public ST14UndergroundRun[] Pack(List<int> tiles)
    {
        tiles.Sort();
        var runs = new List<ST14UndergroundRun>();
        var end = 0;
        for (var i = 0; i < tiles.Count;)
        {
            var from = tiles[i];
            var at = from;
            while (i < tiles.Count && (tiles[i] < at || tiles[i] == at && _tiles[at] == _tiles[from]))
            {
                if (tiles[i] == at)
                    at++;

                i++;
            }

            runs.Add(new ST14UndergroundRun(from - end, at - from, _tiles[from]));
            end = at;
        }

        return runs.ToArray();
    }

    /// <summary>
    /// Writes down what another sheet has packed, and adds the tiles that changed by it to the list
    /// </summary>
    public void Unpack(ST14UndergroundRun[] runs, List<int> changed)
    {
        var at = 0;
        foreach (var run in runs)
        {
            // nobody packs this, but it came over the network
            if (run.Skip < 0 || run.Length < 0 || run.Skip > _tiles.Length - at || run.Length > _tiles.Length - at - run.Skip)
                return;

            at += run.Skip;
            for (var end = at + run.Length; at < end; at++)
            {
                if (Set(at, run.Tile))
                    changed.Add(at);
            }
        }
    }
}

/// <summary>
/// A cave of the hive on the map
/// </summary>
/// <param name="Side">Which one it is, the number of its name: the direction from the middle of the sector from 0 for the
/// east on, counter-clockwise. The hive hears of its tunnels by the same names</param>
[Serializable, NetSerializable]
public readonly record struct ST14UndergroundCave(Vector2 Position, int Side);

/// <summary>
/// What is new on the map of the level under a sector. The hive gets all of it, a trooper only what the Federation has
/// scouted: a client is never told more than its player may see
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14UndergroundMapEvent(int round, int cell, bool anew, ST14UndergroundRun[] runs, ST14UndergroundCave[] caves) : EntityEventArgs
{
    public readonly int Round = round;
    public readonly int Cell = cell;

    /// <summary>
    /// The sheet begins empty, whatever the client had before is not for this side
    /// </summary>
    public readonly bool Anew = anew;

    public readonly ST14UndergroundRun[] Runs = runs;

    /// <summary>
    /// The caves of the sector for the hive, sent with a sheet that begins anew
    /// </summary>
    public readonly ST14UndergroundCave[] Caves = caves;
}

/// <summary>
/// The way a tunnel is still going to take that the hive is digging right now
/// </summary>
[Serializable, NetSerializable]
public readonly record struct ST14UndergroundDig(int Cell, Vector2[] Way);

/// <summary>
/// A living queen of the hive in her cave
/// </summary>
[Serializable, NetSerializable]
public readonly record struct ST14UndergroundQueen(int Cell, Vector2 Position);
