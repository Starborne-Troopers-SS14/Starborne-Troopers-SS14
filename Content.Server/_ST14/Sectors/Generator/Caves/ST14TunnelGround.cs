using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Maths;
using Robust.Shared.Noise;
using Block = Content.Server._ST14.Sectors.Generator.Caves.ST14CaveGenerator.Block;
using Ground = Content.Server._ST14.Sectors.Generator.Caves.ST14CaveGenerator.Ground;
using Hollow = Content.Server._ST14.Sectors.Generator.Caves.ST14CaveGenerator.Hollow;
using Rock = Content.Server._ST14.Sectors.Generator.Caves.ST14CaveGenerator.Rock;
using Side = Content.Server._ST14.Sectors.Generator.Caves.ST14CaveGenerator.Side;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Why nothing was dug
/// </summary>
public enum ST14DigRefusal : byte
{
    None,

    /// <summary>
    /// All of it is open already
    /// </summary>
    Open,

    /// <summary>
    /// Rock that holds something up: a ledge, the arch over a way out
    /// </summary>
    Hard,

    /// <summary>
    /// The sector ends there
    /// </summary>
    Edge,
}

/// <summary>
/// What of the level changes when a stretch of a tunnel is dug
/// </summary>
public sealed class ST14DugOut
{
    /// <summary>
    /// Tiles somebody can walk on from now on
    /// </summary>
    public readonly HashSet<Vector2i> Opened = new();

    public readonly List<(Vector2i Tile, ST14PlannedFloor Floor)> Floor = new();

    /// <summary>
    /// The tiles whose piece of wall goes, and the pieces that come. A tile may be in both
    /// </summary>
    public readonly HashSet<Vector2i> WallsGone = new();
    public readonly List<ST14PlannedEntity> Walls = new();

    /// <summary>
    /// Stones left lying about
    /// </summary>
    public readonly List<ST14PlannedEntity> Things = new();

    public readonly List<ST14PlannedDecal> DecalsGone = new();
    public readonly List<ST14PlannedDecal> Decals = new();

    /// <summary>
    /// What stood in the way or hung on a wall that is not there any more
    /// </summary>
    public readonly List<ST14PlannedEntity> ThingsGone = new();

    /// <summary>
    /// The caves that were not joined before and are now, by their numbers
    /// </summary>
    public readonly List<int> Joined = new();

    /// <summary>
    /// The part of the level all of this lies in. Null when no rock gave way
    /// </summary>
    public Box2i? Part;
}

/// <summary>
/// The level under a sector as those who dig in it know it: what is rock, what is open, what nobody gets through and what
/// the floor is covered with. Like the generator of the caves it knows nothing of the engine. <see cref="Dig"/> opens a
/// stretch of a tunnel and says what of the level changes with it. The walls follow from the rock that is left, by the
/// same rules as those of the caves, so a tunnel can go anywhere, run into a cave or into another tunnel
/// </summary>
public sealed partial class ST14TunnelGround
{
    private const int Size = ST14SectorGeometry.Size;

    /// <summary>
    /// Half the width of a tunnel that is open however the noise falls, in tiles. With this much there is free floor on all
    /// four sides of every tile the middle of it goes over
    /// </summary>
    public const float Core = 1.6f;

    /// <summary>
    /// The noise makes a tunnel wider or narrower by less than this on either side
    /// </summary>
    private const float Ragged = 1.6f;

    /// <summary>
    /// How far around a stretch rock may crumble, in tiles
    /// </summary>
    private const int Spread = 9;

    /// <summary>
    /// The bare earth a tunnel is left with. It lies over the moss of the cave it was dug from
    /// </summary>
    private const string Earth = "Brown";

    /// <summary>
    /// The way out of a cave: the rock around it holds up the arch
    /// </summary>
    public const string Exit = "ST14CaveExit";

    /// <summary>
    /// How high the walls of the level are drawn, in tiles
    /// </summary>
    public readonly int Wall;

    private readonly int _seed;
    private readonly FastNoiseLite _noise;
    private readonly System.Random _random;

    /// <summary>
    /// Not rock: floor, the face of the wall over it, a chasm
    /// </summary>
    private readonly bool[] _open = new bool[Size * Size];
    private readonly bool[] _void = new bool[Size * Size];

    /// <summary>
    /// Rock nobody digs, and where a ledge stands or a hole is in the floor
    /// </summary>
    private readonly ST14DigRefusal[] _hard = new ST14DigRefusal[Size * Size];
    private readonly bool[] _firm = new bool[Size * Size];

    /// <summary>
    /// The rocks, webs and heaps of stones, and how many of them stop a walker on a tile. Whoever digs there clears them away
    /// </summary>
    private readonly List<ST14PlannedEntity> _things = new();
    private readonly byte[] _loose = new byte[Size * Size];

    /// <summary>
    /// The floor under a ledge and right around it: it is what grows on the ledge, not the ground of the cave
    /// </summary>
    private readonly bool[] _overgrown = new bool[Size * Size];

    /// <summary>
    /// What the open tiles are covered with, a number in <see cref="Grounds"/>
    /// </summary>
    private readonly byte[] _ground = new byte[Size * Size];

    /// <summary>
    /// Which cave a tile of floor belongs to, 0 for none, and which other one that cave was joined to
    /// </summary>
    private readonly int[] _cave = new int[Size * Size];
    private readonly List<int> _joined = [0];

    // the part of the level around a stretch, before it is dug and after
    private readonly Hollow _was;
    private readonly Hollow _now;
    private readonly Ground?[] _groundWas = new Ground?[Hollow.Width * Hollow.Height];
    private readonly Ground?[] _groundNow = new Ground?[Hollow.Width * Hollow.Height];

    private ST14TunnelGround(int seed, int wall)
    {
        _seed = seed;
        Wall = wall;
        _random = new System.Random(seed);
        _noise = new FastNoiseLite(seed);
        _noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        _noise.SetFrequency(1f);
        _was = new Hollow(wall);
        _now = new Hollow(wall);
    }

    /// <summary>
    /// Why the last <see cref="Dig"/> came to nothing
    /// </summary>
    public ST14DigRefusal Refusal { get; private set; }

    #region Reading a level

    /// <summary>
    /// Takes in a level as it stands
    /// </summary>
    /// <param name="wall">How high its walls are drawn</param>
    /// <param name="floor">Every tile that is not solid rock, with its floor</param>
    /// <param name="things">What the caves are made of</param>
    public static ST14TunnelGround Read(int seed, int wall, IEnumerable<(Vector2i Tile, string Floor)> floor, IEnumerable<ST14PlannedEntity> things)
    {
        var ground = new ST14TunnelGround(seed, wall);
        Border.Value.CopyTo(ground._hard, 0);
        foreach (var (tile, name) in floor)
        {
            if (!IsInside(tile.X, tile.Y))
                continue;

            ground._open[At(tile.X, tile.Y)] = true;
            ground._ground[At(tile.X, tile.Y)] = GroundOf(name);
        }

        foreach (var thing in things)
        {
            ground.Take(thing);
        }

        ground.Number();
        return ground;
    }

    /// <summary>
    /// The rock along the edges of every sector, that much of it stays
    /// </summary>
    private static readonly Lazy<ST14DigRefusal[]> Border = new(() =>
    {
        var border = new ST14DigRefusal[Size * Size];
        for (var i = 0; i < border.Length; i++)
        {
            if (ST14SectorLayout.EdgeDepth(i % Size, i / Size) < ST14SectorLayout.StormDepth + ST14CaveGenerator.Margin)
                border[i] = ST14DigRefusal.Edge;
        }

        return border;
    });

    /// <summary>
    /// A copy to try something out on
    /// </summary>
    public ST14TunnelGround Clone()
    {
        var copy = new ST14TunnelGround(_seed, Wall);
        _open.CopyTo(copy._open, 0);
        _void.CopyTo(copy._void, 0);
        _hard.CopyTo(copy._hard, 0);
        _firm.CopyTo(copy._firm, 0);
        _loose.CopyTo(copy._loose, 0);
        copy._things.AddRange(_things);
        _overgrown.CopyTo(copy._overgrown, 0);
        _ground.CopyTo(copy._ground, 0);
        _cave.CopyTo(copy._cave, 0);
        copy._joined.Clear();
        copy._joined.AddRange(_joined);
        copy._holes.UnionWith(_holes);
        copy._exits.UnionWith(_exits);
        return copy;
    }

    private void Take(ST14PlannedEntity thing)
    {
        var (x, y) = thing.Tile;
        if (thing.Id.StartsWith(ST14CaveGenerator.WallPiece, StringComparison.Ordinal))
        {
            // along the upper edge of a block of rock some floor shows, but it is rock all the same
            if (IsInside(x, y) && thing.Id.StartsWith(ST14CaveGenerator.WallPiece + nameof(Side.North), StringComparison.Ordinal))
            {
                _open[At(x, y)] = false;
                _ground[At(x, y)] = 0;
            }
        }
        else if (thing.Id == ST14CaveGenerator.ChasmPiece + "Dark")
        {
            if (IsInside(x, y))
                _void[At(x, y)] = true;
        }
        else if (thing.Id == Exit)
        {
            Keep(x - 4, y - 5, x + 7, y + 6);
            TakeExit(x, y);
        }
        else if (thing.Id.StartsWith(ST14CaveGenerator.LedgePiece, StringComparison.Ordinal))
        {
            // a ledge leans against the wall behind it, as high as that is
            Keep(x - 2, y - 2, x + 2, y + Wall + 2);
            Stand(thing);
            foreach (var (dx, dy) in ST14CaveGenerator.Around)
            {
                if (IsInside(x + dx, y + dy))
                    _overgrown[At(x + dx, y + dy)] = true;
            }
        }
        else if (thing.Id.StartsWith("ST14CavePit", StringComparison.Ordinal))
        {
            Stand(thing);
            _holes.UnionWith(Under(thing));
        }
        else if (IsLoose(thing.Id))
        {
            _things.Add(thing);
            Count(thing, 1);
        }
    }

    private void Keep(int left, int bottom, int right, int top)
    {
        for (var y = Math.Max(0, bottom); y <= Math.Min(Size - 1, top); y++)
        {
            for (var x = Math.Max(0, left); x <= Math.Min(Size - 1, right); x++)
            {
                if (_hard[At(x, y)] == ST14DigRefusal.None)
                    _hard[At(x, y)] = ST14DigRefusal.Hard;
            }
        }
    }

    private void Stand(ST14PlannedEntity thing)
    {
        foreach (var tile in Under(thing))
        {
            _firm[tile] = true;
        }
    }

    private void Count(ST14PlannedEntity thing, int more)
    {
        foreach (var tile in Under(thing))
        {
            _loose[tile] = (byte) Math.Max(0, _loose[tile] + more);
        }
    }

    /// <summary>
    /// The tiles something solid stands on
    /// </summary>
    private static HashSet<int> Under(ST14PlannedEntity thing)
    {
        var tiles = new HashSet<int>();
        foreach (var at in Cells(thing, ST14SectorShapes.Get(thing.Id).Solid))
        {
            var (x, y) = ST14SectorLayout.Tile(at);
            if (IsInside(x, y))
                tiles.Add(At(x, y));
        }

        return tiles;
    }

    private static IEnumerable<Vector2> Cells(ST14PlannedEntity thing, ST14ShapeMask mask)
    {
        const float perTile = ST14SectorShapes.CellsPerTile;
        var corner = (Vector2) thing.Tile + thing.Shift;
        foreach (var (x, y) in mask.Cells)
        {
            yield return corner + new Vector2(x + 0.5f, y + 0.5f) / perTile;
        }
    }

    /// <summary>
    /// Something a cave is furnished with. Its walls, ledges and chasms are not
    /// </summary>
    internal static bool IsLoose(string id)
    {
        return id.StartsWith("ST14CaveBoulder", StringComparison.Ordinal) || id.StartsWith("ST14CaveRubble", StringComparison.Ordinal) ||
               id.StartsWith("ST14CaveStalagmite", StringComparison.Ordinal) || Hangs(id);
    }

    /// <summary>
    /// Hangs on a wall or stands right under it
    /// </summary>
    internal static bool Hangs(string id)
    {
        return id.StartsWith("ST14CaveWeb", StringComparison.Ordinal) || id.StartsWith("ST14CaveShelf", StringComparison.Ordinal);
    }

    #endregion

    #region Looking

    private static int At(int x, int y)
    {
        return y * Size + x;
    }

    private static bool IsInside(int x, int y)
    {
        return (uint) x < Size && (uint) y < Size;
    }

    private bool IsOpen(int x, int y)
    {
        return IsInside(x, y) && _open[At(x, y)];
    }

    /// <summary>
    /// Whether a tile is floor somebody can walk on, as far as the rock goes
    /// </summary>
    public bool IsFloor(Vector2i tile)
    {
        return IsFloor(tile.X, tile.Y);
    }

    private bool IsFloor(int x, int y)
    {
        // the face of the wall over it takes up some rows
        for (var up = 0; up <= Wall; up++)
        {
            if (!IsOpen(x, y + up))
                return false;
        }

        return !_void[At(x, y)] && !_firm[At(x, y)];
    }

    public bool IsRock(Vector2i tile)
    {
        return !IsOpen(tile.X, tile.Y);
    }

    /// <summary>
    /// The number of the cave a tile of floor belongs to, the same for all that are joined. 0 off the floor
    /// </summary>
    public int CaveAt(Vector2i tile)
    {
        return IsInside(tile.X, tile.Y) ? First(_cave[At(tile.X, tile.Y)]) : 0;
    }

    /// <summary>
    /// The same for somebody who stands at the foot of a wall, on a tile that is not all floor
    /// </summary>
    public int CaveNear(Vector2 at)
    {
        const int reach = 2;
        var tile = ST14SectorLayout.Tile(at);
        if (CaveAt(tile) is > 0 and var here)
            return here;

        for (var y = -reach; y <= reach; y++)
        {
            for (var x = -reach; x <= reach; x++)
            {
                if (CaveAt(tile + new Vector2i(x, y)) is > 0 and var cave)
                    return cave;
            }
        }

        return 0;
    }

    private int First(int cave)
    {
        while (_joined[cave] != cave)
        {
            cave = _joined[cave];
        }

        return cave;
    }

    /// <summary>
    /// Gives every cave a number: every stretch of floor that hangs together
    /// </summary>
    private void Number()
    {
        // less than this is the top of a ledge, nobody gets up there
        const int least = 40;
        var floor = new List<(int X, int Y)>();
        for (var i = 0; i < _open.Length; i++)
        {
            if (!_open[i] || _cave[i] != 0 || !IsFloor(i % Size, i / Size))
                continue;

            var number = _joined.Count;
            _cave[i] = number;
            floor.Clear();
            floor.Add((i % Size, i / Size));
            for (var next = 0; next < floor.Count; next++)
            {
                foreach (var (dx, dy) in Steps)
                {
                    var (x, y) = (floor[next].X + dx, floor[next].Y + dy);
                    if (!IsInside(x, y) || _cave[At(x, y)] != 0 || !IsFloor(x, y))
                        continue;

                    _cave[At(x, y)] = number;
                    floor.Add((x, y));
                }
            }

            if (floor.Count >= least)
            {
                _joined.Add(number);
                continue;
            }

            foreach (var (x, y) in floor)
            {
                _cave[At(x, y)] = 0;
                _firm[At(x, y)] = true;
            }
        }
    }

    private static readonly (int X, int Y)[] Steps = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    #endregion

    #region Digging

    /// <summary>
    /// Whether there is anything to dig or to clear away along a stretch. One that is open already can be walked
    /// </summary>
    public bool IsShut(Vector2 from, Vector2 to)
    {
        var low = ST14SectorLayout.Tile(Vector2.Min(from, to) - new Vector2(Core));
        var high = ST14SectorLayout.Tile(Vector2.Max(from, to) + new Vector2(Core));
        for (var y = low.Y; y <= high.Y; y++)
        {
            for (var x = low.X; x <= high.X; x++)
            {
                if (Distance(from, to, new Vector2(x + 0.5f, y + 0.5f)) <= Core && (!IsFloor(x, y) || _loose[At(x, y)] > 0))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What is before somebody who presses against it: the point where it begins, and whether it is rock or only something
    /// that lies there. Null when there is nothing within reach
    /// </summary>
    /// <param name="stuck">They do not get on: then it may also be something to the side of their way, in front of a shoulder</param>
    public (Vector2 At, bool IsRock)? Aim(Vector2 at, Vector2 way, bool stuck)
    {
        const float reach = 1.7f;
        const float shoulder = 0.6f;
        const float shoulderReach = 1.4f;
        var side = new Vector2(-way.Y, way.X) * shoulder;
        var hit = Ahead(at, way, reach);
        if (hit == null && stuck)
            hit = Ahead(at + side, way, shoulderReach) ?? Ahead(at - side, way, shoulderReach);

        return hit is { } found ? (at + way * found.Distance, found.IsRock) : null;
    }

    /// <summary>
    /// How far one gets from a place before something is in the way, and whether that is rock
    /// </summary>
    private (float Distance, bool IsRock)? Ahead(Vector2 at, Vector2 way, float reach)
    {
        const float step = 0.15f;

        // the foot of a wall is ragged, one can stand on the edge of a tile that is not all floor
        const float foot = 0.75f;
        var free = IsFloor(ST14SectorLayout.Tile(at));
        for (var ahead = step; ahead <= reach; ahead += step)
        {
            var tile = ST14SectorLayout.Tile(at + way * ahead);
            if (!IsFloor(tile))
            {
                if (free || ahead > foot)
                    return (ahead, true);

                continue;
            }

            if (_loose[At(tile.X, tile.Y)] > 0)
                return (ahead, false);

            free = true;
        }

        return null;
    }

    /// <summary>
    /// Half the width of a tunnel at a place, without the ragged edges: here and there the rock is softer
    /// </summary>
    private float HalfAt(Vector2 at)
    {
        return 1.7f + 1.1f * MathF.Max(0f, Noise(at, 12f, 5) + 0.2f);
    }

    /// <summary>
    /// Digs a stretch of a tunnel from one point to another. Rock that would be left too thin to stand comes down with
    /// it. Null when nothing gives way, see <see cref="Refusal"/>
    /// </summary>
    /// <param name="wider">How much wider than others it is on either side, in tiles</param>
    /// <param name="clears">How far to either side what lies on the floor is cleared away, in tiles</param>
    public ST14DugOut? Dig(Vector2 from, Vector2 to, float wider = 0f, float clears = Core)
    {
        Refusal = ST14DigRefusal.Open;
        var half = HalfAt(to) + wider;
        var middle = (from + to) / 2f;
        var origin = new Vector2i((int) middle.X - Hollow.Width / 2, (int) middle.Y - Hollow.Height / 2);
        LookAt(_was, origin);
        LookAt(_now, origin);

        var reach = half + Ragged;
        var low = Vector2.Min(from, to) - new Vector2(reach) - (Vector2) origin;
        var high = Vector2.Max(from, to) + new Vector2(reach) - (Vector2) origin;
        var part = new Box2i((int) low.X - Spread, (int) low.Y - Spread, (int) high.X + Spread, (int) high.Y + Wall + Spread);
        Frame(_was, part);
        Frame(_now, part);
        ST14CaveGenerator.FindFaces(_was);

        if (!Carve(from, to, half) || !Settle(ref part))
            return null;

        Frame(_was, part);
        Frame(_now, part);
        ST14CaveGenerator.FindFaces(_was);
        ST14CaveGenerator.FindFaces(_now);
        var dug = new ST14DugOut();
        for (var y = part.Bottom; y <= part.Top; y++)
        {
            for (var x = part.Left; x <= part.Right; x++)
            {
                if (_now.IsFloor(x, y) && !_was.IsFloor(x, y))
                    dug.Opened.Add(_now.Tile(x, y));
            }
        }

        if (dug.Opened.Count > 0)
        {
            Cover(part);
            LayFloor(dug);
            LayWalls(dug, part);
            Keep(dug, part);
        }

        Clear(dug, from, to, clears);
        if (dug.Opened.Count == 0 && dug.ThingsGone.Count == 0)
        {
            Refusal = ST14DigRefusal.Open;
            return null;
        }

        Refusal = ST14DigRefusal.None;
        return dug;
    }

    /// <summary>
    /// Clears away what lies on the floor along a stretch and leaves the rock alone. Null when there is nothing
    /// </summary>
    public ST14DugOut? ClearAway(Vector2 from, Vector2 to, float clears)
    {
        var dug = new ST14DugOut();
        Clear(dug, from, to, clears);
        Refusal = dug.ThingsGone.Count > 0 ? ST14DigRefusal.None : ST14DigRefusal.Open;
        return dug.ThingsGone.Count > 0 ? dug : null;
    }

    private static readonly int[] Crumbs = [1, 2, 5, 7, 8, 9, 12, 13, 14, 16, 19, 20];
    private static readonly int[] Stones = [3, 4, 5, 6, 7, 13, 14, 15, 16, 17];

    /// <summary>
    /// Leaves on the floor of a stretch what digging leaves there: scratches of claws and some stones, nothing to stumble
    /// over
    /// </summary>
    public void Litter(ST14DugOut dug)
    {
        // not half under a wall
        var free = dug.Opened.Where(t => ST14CaveGenerator.Around.All(a => IsFloor(t.X + a.X, t.Y + a.Y))).ToList();
        if (free.Count == 0)
            return;

        for (var i = _random.Next(3); i > 0; i--)
        {
            var id = _random.Next(5) < 3 ? $"_ST14CaveMarkBrown{_random.Next(1, 25)}" : $"_ST14CaveStone{Crumbs[_random.Next(Crumbs.Length)]}";
            dug.Decals.Add(new ST14PlannedDecal(id, (Vector2) free[_random.Next(free.Count)] + Shift(), 1));
        }

        if (_random.Next(6) == 0)
            dug.Things.Add(new ST14PlannedEntity($"ST14CaveRubble{Stones[_random.Next(Stones.Length)]}", free[_random.Next(free.Count)]) { Shift = Shift() });

        return;

        // on the pixels of the floor
        Vector2 Shift()
        {
            return new Vector2(_random.Next(-9, 10), _random.Next(-9, 10)) / 32f;
        }
    }

    /// <summary>
    /// Clears away what stands in the way of the stretch, and what hung on a wall that is not there any more
    /// </summary>
    private void Clear(ST14DugOut dug, Vector2 from, Vector2 to, float clears)
    {
        // nothing is larger than that
        const float largest = 6f;
        var middle = (from + to) / 2f;
        var reach = (to - from).Length() / 2f + Spread + largest;
        for (var i = _things.Count - 1; i >= 0; i--)
        {
            var thing = _things[i];
            if (((Vector2) thing.Tile - middle).LengthSquared() > reach * reach || !IsGone(thing))
                continue;

            _things.RemoveAt(i);
            Count(thing, -1);
            dug.ThingsGone.Add(thing);
        }

        return;

        bool IsGone(ST14PlannedEntity thing)
        {
            var shape = ST14SectorShapes.Get(thing.Id);
            if (Hangs(thing.Id))
                return dug.Opened.Count > 0 && Cells(thing, shape.Drawn).Any(at => _stirred.Contains(ST14SectorLayout.Tile(at)));

            return Cells(thing, shape.Solid).Any(at => dug.Opened.Contains(ST14SectorLayout.Tile(at)) || Distance(from, to, at) < clears);
        }
    }

    /// <summary>
    /// Copies the part of the level a window lies over
    /// </summary>
    private void LookAt(Hollow pit, Vector2i origin)
    {
        pit.Origin = origin;
        var ground = pit == _was ? _groundWas : _groundNow;
        for (var y = 0; y < Hollow.Height; y++)
        {
            for (var x = 0; x < Hollow.Width; x++)
            {
                var at = Hollow.At(x, y);
                var (tx, ty) = (origin.X + x, origin.Y + y);
                var inside = IsInside(tx, ty);
                pit.Open[at] = inside && _open[At(tx, ty)];
                pit.Void[at] = inside && _void[At(tx, ty)];
                ground[at] = inside ? Grounds[_ground[At(tx, ty)]] : null;
            }
        }
    }

    /// <summary>
    /// The faces are looked for in a part of the window, with so much around it that they are right all over the stretch
    /// </summary>
    private void Frame(Hollow pit, Box2i part)
    {
        pit.Left = Math.Max(0, part.Left - 3);
        pit.Right = Math.Min(Hollow.Width - 1, part.Right + 3);
        pit.Bottom = Math.Max(0, part.Bottom - Wall - 3);
        pit.Top = Math.Min(Hollow.Height - 1, part.Top + Wall + 3);
        Array.Clear(pit.Face);
    }

    private ST14DigRefusal HardAt(int x, int y)
    {
        var tile = _now.Tile(x, y);
        return IsInside(tile.X, tile.Y) ? _hard[At(tile.X, tile.Y)] : ST14DigRefusal.Edge;
    }

    /// <summary>
    /// Takes the rock out. The middle of the stretch has to give way, at its ragged sides whatever holds stays
    /// </summary>
    private bool Carve(Vector2 from, Vector2 to, float half)
    {
        var reach = half + Ragged;
        var low = Vector2.Min(from, to) - new Vector2(reach) - (Vector2) _now.Origin;
        var high = Vector2.Max(from, to) + new Vector2(reach) - (Vector2) _now.Origin;
        for (var y = (int) low.Y; y <= (int) high.Y; y++)
        {
            for (var x = (int) low.X; x <= (int) high.X; x++)
            {
                if (_was.IsFloor(x, y) || _was.IsVoid(x, y))
                    continue;

                var at = (Vector2) _now.Tile(x, y) + new Vector2(0.5f);
                var off = Distance(from, to, at);
                var core = off <= Core;
                if (!core && off > half + Noise(at, 5f, 1) * 1.1f + Noise(at, 2.6f, 2) * 0.5f)
                    continue;

                // the face of the wall over it rises where there is rock now
                var held = ST14DigRefusal.None;
                for (var up = 0; up <= Wall && held == ST14DigRefusal.None; up++)
                {
                    if (!_now.IsOpen(x, y + up))
                        held = HardAt(x, y + up);
                }

                if (held != ST14DigRefusal.None)
                {
                    if (!core)
                        continue;

                    Refusal = held;
                    return false;
                }

                for (var up = 0; up <= Wall; up++)
                {
                    _now.Open[Hollow.At(x, y + up)] = true;
                }
            }
        }

        return true;
    }

    // what crumbled by itself, it never comes back
    private readonly bool[] _fallen = new bool[Hollow.Width * Hollow.Height];
    private readonly List<int> _changes = new();

    /// <summary>
    /// Smooths what was dug until the art has a piece for all of it: nothing open less than three tiles across is left of
    /// it, and no rock like that around it. What was open before stays open. False when rock would come down that must not
    /// </summary>
    private bool Settle(ref Box2i part)
    {
        Array.Clear(_fallen);
        var was = _was.Open;
        var now = _now.Open;
        const int rounds = 40;
        for (var round = 0; round < rounds; round++)
        {
            // where it goes on crumbling up to the edge of the part looked at, that has to be a larger one
            part = Widened(part);

            // cracks of what was dug close again
            _changes.Clear();
            Each(part, (x, y, at) =>
            {
                if (now[at] && !was[at] && !_fallen[at] && !Holds(now, x, y, true))
                    _changes.Add(at);
            });

            var changed = _changes.Count > 0;
            foreach (var at in _changes)
            {
                now[at] = false;
            }

            // slivers of rock crumble, if they are left over from more
            _changes.Clear();
            Each(part, (x, y, at) =>
            {
                if (!now[at] && Holds(was, x, y, false) && !Holds(now, x, y, false))
                    _changes.Add(at);
            });

            if (!Fall(ref changed))
                return false;

            // two rocks or two rooms that touch with a corner only
            Each(part, (_, _, at) =>
            {
                var (right, up, across) = (at + 1, at + Hollow.Width, at + Hollow.Width + 1);
                if (now[at] != now[across] || now[right] != now[up] || now[at] == now[right])
                    return;

                var (open, other) = now[at] ? (at, across) : (right, up);
                if (was[open] && was[other])
                    return;

                var (first, second) = now[at] ? (right, up) : (at, across);
                _changes.Add(HardAt(first % Hollow.Width, first / Hollow.Width) == ST14DigRefusal.None ? first : second);
            });

            if (!Fall(ref changed))
                return false;

            // rock with an edge on both sides
            Each(part, (_, _, at) =>
            {
                if (!now[at] && IsSliver(now, at) && !IsSliver(was, at))
                    _changes.Add(at);
            });

            if (!Fall(ref changed))
                return false;

            if (!changed)
                return true;
        }

        Refusal = ST14DigRefusal.Hard;
        return false;
    }

    /// <summary>
    /// The part of the window with everything in it that has changed so far, and enough around that
    /// </summary>
    private Box2i Widened(Box2i part)
    {
        const int around = 5;
        var box = part;
        Each(part, (x, y, at) =>
        {
            if (_now.Open[at] != _was.Open[at])
                box = new Box2i(Math.Min(box.Left, x - around), Math.Min(box.Bottom, y - around), Math.Max(box.Right, x + around), Math.Max(box.Top, y + around));
        });

        return box;
    }

    private static bool IsSliver(bool[] open, int at)
    {
        return open[at - 1] && open[at + 1] || open[at - Hollow.Width] && open[at + Hollow.Width];
    }

    private static void Each(Box2i part, Action<int, int, int> act)
    {
        for (var y = Math.Max(1, part.Bottom); y <= Math.Min(Hollow.Height - 2, part.Top); y++)
        {
            for (var x = Math.Max(1, part.Left); x <= Math.Min(Hollow.Width - 2, part.Right); x++)
            {
                act(x, y, Hollow.At(x, y));
            }
        }
    }

    private bool Fall(ref bool changed)
    {
        foreach (var at in _changes)
        {
            var held = HardAt(at % Hollow.Width, at / Hollow.Width);
            if (held != ST14DigRefusal.None)
            {
                Refusal = held;
                return false;
            }

            _now.Open[at] = true;
            _fallen[at] = true;
            changed = true;
        }

        _changes.Clear();
        return true;
    }

    /// <summary>
    /// Whether a cross of five tiles of a kind covers a tile
    /// </summary>
    private static bool Holds(bool[] open, int x, int y, bool kind)
    {
        return Cross(x, y) || Cross(x - 1, y) || Cross(x + 1, y) || Cross(x, y - 1) || Cross(x, y + 1);

        bool Cross(int cx, int cy)
        {
            return Is(cx, cy) && Is(cx - 1, cy) && Is(cx + 1, cy) && Is(cx, cy - 1) && Is(cx, cy + 1);
        }

        bool Is(int cx, int cy)
        {
            return (uint) cx < Hollow.Width && (uint) cy < Hollow.Height ? open[Hollow.At(cx, cy)] == kind : !kind;
        }
    }

    /// <summary>
    /// Writes the window back and joins the caves the stretch leads to
    /// </summary>
    private void Keep(ST14DugOut dug, Box2i part)
    {
        dug.Part = new Box2i(_now.Tile(part.Left - 4, part.Bottom - 4), _now.Tile(part.Right + 4, part.Top + 4));
        for (var y = part.Bottom - 4; y <= part.Top + 4; y++)
        {
            for (var x = part.Left - 4; x <= part.Right + 4; x++)
            {
                var tile = _now.Tile(x, y);
                if (!IsInside(tile.X, tile.Y))
                    continue;

                _open[At(tile.X, tile.Y)] = _now.Open[Hollow.At(x, y)];
            }
        }

        foreach (var at in _covered)
        {
            var tile = _now.Tile(at);
            if (IsInside(tile.X, tile.Y))
                _ground[At(tile.X, tile.Y)] = CodeOf(_groundNow[at]);
        }

        var meets = new HashSet<int>();
        foreach (var tile in dug.Opened)
        {
            foreach (var (dx, dy) in Steps)
            {
                if (CaveAt(tile + new Vector2i(dx, dy)) is > 0 and var cave)
                    meets.Add(cave);
            }
        }

        var first = 0;
        foreach (var cave in meets)
        {
            if (first == 0 || cave < first)
                first = cave;
        }

        if (first == 0)
        {
            first = _joined.Count;
            _joined.Add(first);
        }

        foreach (var cave in meets)
        {
            if (meets.Count > 1)
                dug.Joined.Add(cave);

            _joined[cave] = first;
        }

        foreach (var tile in dug.Opened)
        {
            _cave[At(tile.X, tile.Y)] = first;
        }
    }

    #endregion

    #region Walls

    // tiles whose wall is another one now
    private readonly HashSet<Vector2i> _stirred = new();

    private void LayWalls(ST14DugOut dug, Box2i part)
    {
        _stirred.Clear();
        var before = new Rock(_was);
        var after = new Rock(_now);
        var decalsBefore = new List<ST14PlannedDecal>();
        var decalsAfter = new List<ST14PlannedDecal>();

        // a tile wider: the walls look at their neighbours
        for (var y = part.Bottom - Wall - 2; y <= part.Top + 2; y++)
        {
            for (var x = part.Left - 2; x <= part.Right + 2; x++)
            {
                Mark(before, _was, decalsBefore, x, y);
                Mark(after, _now, decalsAfter, x, y);

                var old = _was.IsRock(x, y) ? ST14CaveGenerator.PieceAt(before, _was, x, y) : default;
                var piece = _now.IsRock(x, y) ? ST14CaveGenerator.PieceAt(after, _now, x, y) : default;
                if (old != piece)
                {
                    var tile = _now.Tile(x, y);
                    if (old.Side != Side.None)
                        dug.WallsGone.Add(tile);
                    if (piece.Side != Side.None)
                        dug.Walls.Add(new ST14PlannedEntity(ST14CaveGenerator.WallPiece + Drawing(piece, tile), tile));

                    // its face hangs down over the tiles below it
                    if (old.Side is Side.South or Side.SouthWest or Side.SouthEast)
                    {
                        for (var row = 1; row <= Wall; row++)
                        {
                            _stirred.Add(tile - new Vector2i(0, row));
                        }
                    }
                }

                if (_was.IsRock(x, y) != _now.IsRock(x, y) || _was.Face[Hollow.At(x, y)] != _now.Face[Hollow.At(x, y)])
                    _stirred.Add(_now.Tile(x, y));
            }
        }

        dug.DecalsGone.AddRange(decalsBefore);
        foreach (var decal in decalsAfter)
        {
            if (!dug.DecalsGone.Remove(decal))
                dug.Decals.Add(decal);
        }
    }

    private static void Mark(Block rock, Hollow pit, List<ST14PlannedDecal> decals, int x, int y)
    {
        if (pit.IsRock(x, y))
            ST14CaveGenerator.ShowCorners(rock, ST14CaveGenerator.RockCorner, pit, decals, x, y);
        else if (pit.IsFloor(x, y))
            ST14CaveGenerator.ShowSides(rock, pit, decals, x, y);
    }

    /// <summary>
    /// One of the drawings of a piece. Neighbours along a wall never get the same one
    /// </summary>
    private string Drawing((Side Side, string Height) piece, Vector2i tile)
    {
        var (side, height) = piece;
        var column = tile.X % 3;
        return side switch
        {
            Side.North => side + (_random.Next(2) == 0 ? "A" : "B"),
            Side.SouthWest => $"{side}{height}",
            Side.SouthEast => $"{side}{height}{(_random.Next(2) == 0 ? "A" : "B")}",
            Side.South when height.StartsWith(ST14CaveGenerator.Cut, StringComparison.Ordinal) => $"{side}{height}{ST14CaveGenerator.Fronts[column]}",
            Side.South => $"{side}{height}{ST14CaveGenerator.Fronts[_random.Next(ST14CaveGenerator.Fronts.Length / 3) * 3 + column]}",
            _ => side.ToString(),
        };
    }

    #endregion

    #region Floor

    private static readonly string[] Mosses = ["Red", "Dark", "Moss"];
    private static readonly string?[] Earths = [null, "Brown", "Grey", "Blue"];

    /// <summary>
    /// Everything a tile can be covered with, nothing first
    /// </summary>
    private static readonly Ground?[] Grounds = BuildGrounds();
    private static readonly Dictionary<string, byte> GroundByFloor = BuildNames();

    private static Ground?[] BuildGrounds()
    {
        var grounds = new List<Ground?> { null };
        foreach (var moss in Mosses)
        {
            foreach (var earth in Earths)
            {
                grounds.Add(new Ground(moss, earth));
            }
        }

        return grounds.ToArray();
    }

    private static Dictionary<string, byte> BuildNames()
    {
        var names = new Dictionary<string, byte>();
        for (var i = 1; i < Grounds.Length; i++)
        {
            names[NameOf(Grounds[i]!.Value)] = (byte) i;
        }

        return names;
    }

    private static string NameOf(Ground ground)
    {
        return ground.Earth == null ? ST14CaveGenerator.FloorTile + ground.Moss : $"{ST14CaveGenerator.FloorTile}{ground.Earth}On{ground.Moss}";
    }

    private static byte GroundOf(string floor)
    {
        return GroundByFloor.GetValueOrDefault(floor);
    }

    private static byte CodeOf(Ground? ground)
    {
        return ground is { } here ? GroundOf(NameOf(here)) : (byte) 0;
    }

    // the tiles whose ground is another one now
    private readonly HashSet<int> _covered = new();

    /// <summary>
    /// Bare earth in all that was dug, trodden out a little way into the caves it leads to. The art has no edge between two
    /// kinds of earth and none between two kinds of moss: other earth draws back from it and leaves a strip of moss, and
    /// where two mosses would meet the earth goes on over both
    /// </summary>
    private void Cover(Box2i part)
    {
        _covered.Clear();
        var next = new Queue<int>();
        Each(part, (_, _, at) =>
        {
            if (_was.Open[at] && _groundNow[at] is { })
                next.Enqueue(at);
        });

        while (next.TryDequeue(out var at))
        {
            foreach (var beside in Beside(at))
            {
                if (!_now.Open[beside] || _was.Open[beside] || _groundNow[beside] is { })
                    continue;

                _groundNow[beside] = new Ground(_groundNow[at]!.Value.Moss, Earth);
                _covered.Add(beside);
                next.Enqueue(beside);
            }
        }

        // the bugs have worn the moss away around the mouth of a tunnel, further in some places than in others
        const int furthest = 5;
        var edge = new List<int>(_covered);
        for (var ring = 0; ring < furthest; ring++)
        {
            var worn = new List<int>();
            foreach (var at in edge)
            {
                foreach (var beside in Beside(at))
                {
                    if (_was.Open[beside] && !_covered.Contains(beside) && !IsOvergrown(beside) && _groundNow[beside] is { Earth: null } here &&
                        ring < 1.6f + Noise(_now.Tile(beside), 4.5f, 6) * 3.4f)
                    {
                        _groundNow[beside] = here with { Earth = Earth };
                        _covered.Add(beside);
                        worn.Add(beside);
                    }
                }
            }

            edge = worn;
        }

        // every change may call for another one beside it. A tile only ever goes from other earth to moss to this earth, so
        // that comes to an end
        next = new Queue<int>(_covered);
        while (next.TryDequeue(out var at))
        {
            foreach (var beside in Beside(at))
            {
                if (!_was.Open[beside] || IsOvergrown(beside) || _groundNow[beside] is not { } here || Matched(beside, here) is not { } there)
                    continue;

                _groundNow[beside] = there;
                _covered.Add(beside);
                next.Enqueue(beside);
            }
        }
    }

    /// <summary>
    /// What a tile has to be covered with to go with those around it, null when it does already
    /// </summary>
    private Ground? Matched(int at, Ground here)
    {
        if (here.Earth == Earth)
            return null;

        var mossMeets = false;
        var earthMeets = false;
        foreach (var beside in Beside(at))
        {
            if (_groundNow[beside] is not { } there)
                continue;

            mossMeets |= there.Moss != here.Moss;
            earthMeets |= there.Earth == Earth;
        }

        if (here.Earth == null)
            return mossMeets ? here with { Earth = Earth } : null;

        return !earthMeets ? null : here with { Earth = mossMeets ? Earth : null };
    }

    /// <summary>
    /// The eight tiles around one, inside the window
    /// </summary>
    private static IEnumerable<int> Beside(int at)
    {
        var (x, y) = (at % Hollow.Width, at / Hollow.Width);
        if (x is 0 or Hollow.Width - 1 || y is 0 or Hollow.Height - 1)
            yield break;

        foreach (var (dx, dy) in ST14CaveGenerator.Around)
        {
            yield return at + dx + dy * Hollow.Width;
        }
    }

    private bool IsOvergrown(int at)
    {
        var tile = _now.Tile(at);
        return IsInside(tile.X, tile.Y) && _overgrown[At(tile.X, tile.Y)];
    }

    private void LayFloor(ST14DugOut dug)
    {
        // the ground shows on the rock below a tile too, and on the tiles beside that there may be another edge
        const int around = 2;
        var near = new HashSet<int>();
        foreach (var at in _covered)
        {
            for (var dy = -around; dy <= around; dy++)
            {
                for (var dx = -around; dx <= around; dx++)
                {
                    near.Add(at + dx + dy * Hollow.Width);
                }
            }
        }

        foreach (var at in near)
        {
            if ((uint) at >= _groundNow.Length || Covering(_now, _groundNow, at) is not { } now || Covering(_was, _groundWas, at) == now)
                continue;

            var plain = _random.Next(5) switch { 0 => 0, 1 => 1, 2 => 4, 3 => 5, _ => _random.Next(16) };
            var variant = now.Edge ?? (byte) (now.Ground.Earth == null ? plain : ST14CaveGenerator.Edges + plain);
            dug.Floor.Add((_now.Tile(at), new ST14PlannedFloor(NameOf(now.Ground), variant)));
        }
    }

    /// <summary>
    /// What a tile shows: its ground, and the edge of the earth on it
    /// </summary>
    private static (Ground Ground, byte? Edge)? Covering(Hollow pit, Ground?[] ground, int at)
    {
        if (ST14CaveGenerator.Covered(pit, ground, at) is not { } here)
            return null;

        return (here, here.Earth == null ? null : ST14CaveGenerator.Edge(pit, ground, at, here));
    }

    #endregion

    /// <summary>
    /// How far a point is from a stretch
    /// </summary>
    internal static float Distance(Vector2 from, Vector2 to, Vector2 at)
    {
        var along = to - from;
        var share = Math.Clamp(Vector2.Dot(at - from, along) / MathF.Max(0.0001f, along.LengthSquared()), 0f, 1f);
        return (from + along * share - at).Length();
    }

    private float Noise(Vector2 at, float size, int channel)
    {
        return _noise.GetNoise(at.X / size + channel * 137.31f, at.Y / size - channel * 71.17f);
    }
}
