using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// What is rock and what is open. Halls are strewn behind the way in, passages join them, and noise eats into the edges.
/// Then everything the art has no piece for is smoothed away: slivers of rock, cracks of floor
/// </summary>
public sealed partial class ST14CaveGenerator
{
    internal enum Role
    {
        /// <summary>
        /// Right behind the way in
        /// </summary>
        Gate,
        Hall,
        Nook,

        /// <summary>
        /// The room of the queen, the furthest one
        /// </summary>
        Den,
    }

    /// <summary>
    /// The noise moves the edges of the rooms and passages by less than this, see <see cref="Depth"/>
    /// </summary>
    private const float Ragged = 3f;

    internal sealed record Chamber(Vector2 Middle, Vector2 Radius, Role Role)
    {
        /// <summary>
        /// How far from its middle the noise can push its edge. A long room is pushed further along than across
        /// </summary>
        public readonly Vector2 Reach = Radius * (1f + Ragged / MathF.Min(Radius.X, Radius.Y));
    }

    internal sealed record Passage(Vector2 From, Vector2 Bend, Vector2 To, float Half)
    {
        private const int Steps = 14;

        /// <summary>
        /// The bent way as a line of short straight pieces
        /// </summary>
        public readonly Vector2[] Line = Enumerable.Range(0, Steps + 1)
            .Select(i => i / (float) Steps)
            .Select(t => Vector2.Lerp(Vector2.Lerp(From, Bend, t), Vector2.Lerp(Bend, To, t), t))
            .ToArray();
    }

    /// <summary>
    /// What is settled about the tiles around a way in
    /// </summary>
    internal enum Mouth : byte
    {
        None,

        /// <summary>
        /// The way itself: two tiles wide under the arch, four behind it
        /// </summary>
        Way,

        /// <summary>
        /// The rock on either side of it
        /// </summary>
        Jamb,
    }

    /// <summary>
    /// A cave being dug, in a window of tiles around its ways in
    /// </summary>
    internal sealed class Hollow
    {
        public const int Width = 132;
        public const int Height = 110;

        /// <summary>
        /// The tiles of the window under the lowest arch
        /// </summary>
        private const int Under = 8;

        public readonly Vector2i[] Entrances;

        /// <summary>
        /// The tile of the level its bottom left corner lies on
        /// </summary>
        public Vector2i Origin;

        /// <summary>
        /// A window that can be laid over any part of the level, see <see cref="ST14TunnelGround"/>
        /// </summary>
        public Hollow(int wall)
        {
            Entrances = [];
            Wall = wall;
        }

        public Hollow(Vector2i[] entrances, int wall)
        {
            Entrances = entrances;
            Wall = wall;
            Origin = new Vector2i((entrances.Min(e => e.X) + entrances.Max(e => e.X)) / 2 + 2 - Width / 2, entrances.Min(e => e.Y) - Under);
            foreach (var entrance in entrances)
            {
                for (var dy = -3; dy <= 4; dy++)
                {
                    for (var dx = -3; dx <= 6; dx++)
                    {
                        var way = dy >= 0 && (dy < 2 ? dx is 1 or 2 : dx is >= 0 and <= 3);
                        var at = Index(entrance + new Vector2i(dx, dy));
                        if (way || Mouths[at] == Mouth.None)
                            Mouths[at] = way ? Mouth.Way : Mouth.Jamb;
                    }
                }
            }
        }

        /// <summary>
        /// How high its walls are drawn, in tiles
        /// </summary>
        public readonly int Wall;

        /// <summary>
        /// The part of the window the rooms lie in, see <see cref="Frame"/>. Around it is nothing but rock
        /// </summary>
        public int Left, Bottom;
        public int Right = Width - 1;
        public int Top = Height - 1;

        public readonly List<Chamber> Rooms = new();
        public readonly List<Passage> Ways = new();

        /// <summary>
        /// Not rock: floor, or the face of the wall over it
        /// </summary>
        public bool[] Open = new bool[Width * Height];

        /// <summary>
        /// The row of a face, counted down from the rim of the rock over it; 0 on the floor and in the rock
        /// </summary>
        public readonly byte[] Face = new byte[Width * Height];

        /// <summary>
        /// The hall whose floor has broken away in the middle, if there is one, and the tiles that are missing
        /// </summary>
        public Chamber? Broken;
        public bool[] Void = new bool[Width * Height];

        /// <summary>
        /// Steps from the way in, infinite where nobody can walk
        /// </summary>
        public readonly float[] Way = new float[Width * Height];

        public readonly Mouth[] Mouths = new Mouth[Width * Height];

        /// <summary>
        /// Kept free: the middles of the passages, the place of the queen
        /// </summary>
        public readonly bool[] Lane = new bool[Width * Height];

        /// <summary>
        /// Floor a ledge stands on, and the tops of the ledges where something can grow
        /// </summary>
        public readonly bool[] Blocked = new bool[Width * Height];
        public readonly bool[] Shelf = new bool[Width * Height];

        /// <summary>
        /// See <see cref="ST14CavePlan"/>
        /// </summary>
        public Vector2 Queen;
        public float WayToQueen;
        public Vector2i Brain;
        public readonly List<Vector2i> Larvae = new();

        /// <summary>
        /// Settles where there is anything to dig once all the rooms are there: most of the window never is
        /// </summary>
        public void Frame()
        {
            // some rock around it, the walls are cut out of that
            const int around = 3;
            var low = new Vector2(float.MaxValue);
            var high = new Vector2(float.MinValue);
            foreach (var room in Rooms)
            {
                low = Vector2.Min(low, room.Middle - room.Reach);
                high = Vector2.Max(high, room.Middle + room.Reach);
            }

            foreach (var way in Ways)
            {
                foreach (var point in way.Line)
                {
                    low = Vector2.Min(low, point - new Vector2(way.Half + Ragged));
                    high = Vector2.Max(high, point + new Vector2(way.Half + Ragged));
                }
            }

            Left = Math.Max(0, (int) low.X - Origin.X - around);
            Bottom = Math.Max(0, (int) low.Y - Origin.Y - around);
            Right = Math.Min(Width - 1, (int) high.X - Origin.X + around);
            Top = Math.Min(Height - 1, (int) high.Y - Origin.Y + Wall + 1 + around);
        }

        public bool Frames(int x, int y)
        {
            return x >= Left && x <= Right && y >= Bottom && y <= Top;
        }

        public int Index(Vector2i tile)
        {
            return At(tile.X - Origin.X, tile.Y - Origin.Y);
        }

        public static int At(int x, int y)
        {
            return y * Width + x;
        }

        public bool IsOpen(int x, int y)
        {
            return (uint) x < Width && (uint) y < Height && Open[y * Width + x];
        }

        public bool IsRock(int x, int y)
        {
            return !IsOpen(x, y);
        }

        /// <summary>
        /// The lowest row of a wall: its ragged edge leaves some of the floor to be seen
        /// </summary>
        public bool IsFoot(int x, int y)
        {
            return IsOpen(x, y) && Face[y * Width + x] == Wall;
        }

        public bool IsVoid(int x, int y)
        {
            return (uint) x < Width && (uint) y < Height && Void[y * Width + x];
        }

        public bool IsFloor(int x, int y)
        {
            return IsOpen(x, y) && Face[y * Width + x] == 0 && !Void[y * Width + x];
        }

        public Vector2i Tile(int index)
        {
            return new Vector2i(Origin.X + index % Width, Origin.Y + index / Width);
        }

        public Vector2i Tile(int x, int y)
        {
            return new Vector2i(Origin.X + x, Origin.Y + y);
        }
    }

    #region Layout

    /// <summary>
    /// How far apart two rooms are, 1 when just the wall between them fits in. Upwards there is more to it: the face of
    /// the lower room stands between them
    /// </summary>
    private static float Apart(Chamber a, Chamber b, int wall)
    {
        const float rock = 2.6f;
        var x = (a.Middle.X - b.Middle.X) / (a.Radius.X + b.Radius.X + rock);
        var y = (a.Middle.Y - b.Middle.Y) / (a.Radius.Y + b.Radius.Y + wall + rock);
        return MathF.Sqrt(x * x + y * y);
    }

    /// <summary>
    /// Whether a tile may be dug out: inside the sector, off the storm, not under the way in of another cave
    /// </summary>
    private bool MayDig(int x, int y)
    {
        return (uint) x < Size && (uint) y < Size && !_taken[y * Size + x] &&
               ST14SectorLayout.EdgeDepth(x, y) >= ST14SectorLayout.StormDepth + Margin;
    }

    private bool HasRoom(Hollow pit, Chamber room)
    {
        const int samples = 16;
        const float edge = 2f;
        for (var i = 0; i < samples; i++)
        {
            var angle = MathF.Tau * i / samples;
            var x = room.Middle.X + MathF.Cos(angle) * (room.Radius.X + edge);
            var y = room.Middle.Y + MathF.Sin(angle) * (room.Radius.Y + edge) + (MathF.Sin(angle) > 0 ? pit.Wall : 0);
            if (!MayDig((int) x, (int) y))
                return false;

            var left = x - pit.Origin.X;
            var up = y - pit.Origin.Y;
            if (left < 3 || up < 3 || left > Hollow.Width - 4 || up > Hollow.Height - 4)
                return false;
        }

        // the rock beside a way in stays
        return pit.Entrances.All(e => Depth(room, e + new Vector2(2f, 0f)) < -3f && Depth(room, e + new Vector2(-2f, 1f)) < -0.5f && Depth(room, e + new Vector2(6f, 1f)) < -0.5f);
    }

    /// <summary>
    /// Strews the rooms and joins them. The den comes last, behind the furthest of the others
    /// </summary>
    private bool LayOut(Hollow pit, int count)
    {
        foreach (var entrance in pit.Entrances)
        {
            var mouth = new Vector2(entrance.X + 2, entrance.Y + 2);
            var gate = new Chamber(mouth + new Vector2(Between(-2.5f, 2.5f), Between(6.5f, 8.5f)), new Vector2(Between(5f, 7f), Between(3.2f, 4f)), Role.Gate);
            if (!HasRoom(pit, gate) || pit.Rooms.Any(r => Apart(r, gate, pit.Wall) < 1f))
                return false;

            pit.Rooms.Add(gate);
            pit.Ways.Add(new Passage(mouth, (mouth + gate.Middle) / 2f, gate.Middle, 2f));
        }

        // the great hall first, it is what one comes into
        var gates = pit.Rooms.Count;
        if (!Strew(pit, pit.Rooms[0], new Vector2(Between(10f, 13.5f), Between(5.8f, 7.4f)), Role.Hall))
            return false;

        for (var i = 2; i < count - 1; i++)
        {
            var big = Chance(0.35f);
            var radius = big ? new Vector2(Between(8f, 11f), Between(4.6f, 6f)) : new Vector2(Between(4.6f, 7.5f), Between(3f, 4.4f));

            // the cave branches: rather off a room dug lately, but not always off the last one
            for (var tries = 0; tries < 6; tries++)
            {
                var from = pit.Rooms[Math.Max(gates, pit.Rooms.Count - 1 - (int) (_random.NextSingle() * _random.NextSingle() * (pit.Rooms.Count - gates + 1)))];
                if (Strew(pit, from, radius, big ? Role.Hall : Role.Nook))
                    break;
            }
        }

        // another way in leads into the room nearest to it
        for (var i = 1; i < gates; i++)
        {
            var gate = pit.Rooms[i];
            var nearest = pit.Rooms.Skip(gates).MinBy(r => Apart(r, gate, pit.Wall))!;
            if (Apart(nearest, gate, pit.Wall) > 2.2f)
                return false;

            Join(pit, gate, nearest, Between(1.9f, 2.4f));
        }

        var ways = Distances(pit);
        foreach (var room in pit.Rooms.Skip(gates).OrderByDescending(r => ways[r]).ToList())
        {
            var radius = new Vector2(Between(8.5f, 10f), Between(5.6f, 6.6f));
            for (var tries = 0; tries < 3; tries++)
            {
                if (!Strew(pit, room, radius, Role.Den))
                    continue;

                Loop(pit);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Digs a room next to another, with a wall between them, and the passage to it
    /// </summary>
    private bool Strew(Hollow pit, Chamber from, Vector2 radius, Role role)
    {
        for (var tries = 0; tries < 24; tries++)
        {
            // to the sides and up, seldom back down
            var angle = Between(-0.35f, MathF.PI + 0.35f);
            var way = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

            // some rooms run into each other, only the den always lies behind a wall
            var gap = role == Role.Den ? Between(1.04f, 1.25f) : Between(0.84f, 1.2f);
            var room = new Chamber(from.Middle, radius, role);
            for (var distance = 6f; distance < 44f; distance += 0.5f)
            {
                room = room with { Middle = from.Middle + way * distance };
                if (Apart(from, room, pit.Wall) >= gap)
                    break;
            }

            if (pit.Rooms.Any(r => Apart(r, room, pit.Wall) < (role == Role.Den ? 1.04f : 0.84f)) || !HasRoom(pit, room))
                continue;

            pit.Rooms.Add(room);
            Join(pit, from, room, role == Role.Den ? Between(2.2f, 2.7f) : Between(1.7f, 2.5f));
            return true;
        }

        return false;
    }

    private void Join(Hollow pit, Chamber a, Chamber b, float half)
    {
        var along = b.Middle - a.Middle;
        var across = new Vector2(-along.Y, along.X);
        pit.Ways.Add(new Passage(a.Middle, (a.Middle + b.Middle) / 2f + across * Between(-0.22f, 0.22f), b.Middle, half));
    }

    /// <summary>
    /// A second way between neighbours: a cave of dead ends is a trap
    /// </summary>
    private void Loop(Hollow pit)
    {
        for (var i = pit.Entrances.Length; i < pit.Rooms.Count; i++)
        {
            for (var j = i + 1; j < pit.Rooms.Count; j++)
            {
                var (a, b) = (pit.Rooms[i], pit.Rooms[j]);
                if (Apart(a, b, pit.Wall) < 1.6f && !pit.Ways.Any(w => w.From == a.Middle && w.To == b.Middle || w.From == b.Middle && w.To == a.Middle) && Chance(b.Role == Role.Den ? 0.5f : 0.75f))
                    Join(pit, a, b, Between(1.6f, 2.3f));
            }
        }
    }

    /// <summary>
    /// How far every room is from the nearest way in, along the passages
    /// </summary>
    private static Dictionary<Chamber, float> Distances(Hollow pit)
    {
        var ways = pit.Rooms.ToDictionary(r => r, r => r.Role == Role.Gate ? 0f : float.PositiveInfinity);
        for (var round = 0; round < pit.Rooms.Count; round++)
        {
            foreach (var way in pit.Ways)
            {
                var a = pit.Rooms.FirstOrDefault(r => r.Middle == way.From);
                var b = pit.Rooms.FirstOrDefault(r => r.Middle == way.To);
                if (a == null || b == null)
                    continue;

                var length = (a.Middle - b.Middle).Length();
                ways[a] = MathF.Min(ways[a], ways[b] + length);
                ways[b] = MathF.Min(ways[b], ways[a] + length);
            }
        }

        return ways;
    }

    #endregion

    #region Carving

    private bool Carve(Hollow pit, bool breaks)
    {
        pit.Frame();
        var walk = new bool[Hollow.Width * Hollow.Height];
        for (var y = pit.Bottom; y <= pit.Top; y++)
        {
            for (var x = pit.Left; x <= pit.Right; x++)
            {
                walk[Hollow.At(x, y)] = IsDug(pit, x, y);
            }
        }

        // blocks of rock stand in a hall or its floor has broken away, never both
        if (breaks)
            pit.Broken = Pick(pit.Rooms.Where(r => r.Role == Role.Hall).ToList());

        PlacePillars(pit, walk);

        for (var round = 0; round < 6; round++)
        {
            Lift(pit, walk);
            pit.Open = Smooth(pit, pit.Open, pit.Mouths);
            FindFaces(pit);
            if (!Flood(pit, walk))
                continue;

            if (!IsSound(pit))
                return false;

            Sink(pit, walk);
            return true;
        }

        return false;
    }

    private bool IsDug(Hollow pit, int x, int y)
    {
        if (pit.Mouths[Hollow.At(x, y)] is not Mouth.None and var mouth)
            return mouth == Mouth.Way;

        // the face of the wall over it belongs to it too
        var tile = pit.Tile(x, y);
        if (!MayDig(tile.X, tile.Y) || !MayDig(tile.X, tile.Y + pit.Wall))
            return false;

        var at = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
        var depth = float.MinValue;
        foreach (var room in pit.Rooms)
        {
            var off = Vector2.Abs(at - room.Middle);
            if (off.X <= room.Reach.X && off.Y <= room.Reach.Y)
                depth = MathF.Max(depth, Depth(room, at));
        }

        foreach (var way in pit.Ways)
        {
            var half = way.Half - Distance(way, at);

            // however the noise falls, the middle of a passage stays open
            if (half > way.Half - 1.55f)
                return true;

            depth = MathF.Max(depth, half);
        }

        if (depth < -Ragged)
            return false;

        return depth + Noise(at.X, at.Y, 8f, 1) * 1.9f + Noise(at.X, at.Y, 3.4f, 2) * 0.8f > 0f;
    }

    /// <summary>
    /// How deep in a room a point is, in tiles, negative outside
    /// </summary>
    private static float Depth(Chamber room, Vector2 at)
    {
        const float roundness = 2.5f;
        var x = MathF.Abs(at.X - room.Middle.X) / room.Radius.X;
        var y = MathF.Abs(at.Y - room.Middle.Y) / room.Radius.Y;
        return (1f - MathF.Pow(MathF.Pow(x, roundness) + MathF.Pow(y, roundness), 1f / roundness)) * MathF.Min(room.Radius.X, room.Radius.Y);
    }

    private static float Distance(Passage way, Vector2 at)
    {
        var best = float.MaxValue;
        var from = way.Line[0];
        foreach (var to in way.Line.AsSpan(1))
        {
            var along = to - from;
            var share = Math.Clamp(Vector2.Dot(at - from, along) / MathF.Max(0.01f, along.LengthSquared()), 0f, 1f);
            best = MathF.Min(best, (from + along * share - at).LengthSquared());
            from = to;
        }

        return MathF.Sqrt(best);
    }

    /// <summary>
    /// Blocks of rock left standing in the great halls. Under each hangs its face, so it takes up more than its top
    /// </summary>
    private void PlacePillars(Hollow pit, bool[] walk)
    {
        foreach (var room in pit.Rooms)
        {
            if (room.Role != Role.Hall || room == pit.Broken || room.Radius.Y < 6.2f || !Chance(0.75f))
                continue;

            var width = _random.Next(3, 7);
            var height = _random.Next(2, 4);
            var left = (int) (room.Middle.X + Between(-0.45f, 0.45f) * room.Radius.X) - width / 2 - pit.Origin.X;
            var bottom = (int) room.Middle.Y - pit.Origin.Y + (pit.Wall - height) / 2;
            for (var y = bottom; y < bottom + height; y++)
            {
                for (var x = left; x < left + width; x++)
                {
                    // the corners are cut off
                    var corner = (x == left || x == left + width - 1) && (y == bottom || y == bottom + height - 1);
                    if (!corner || width < 4)
                        walk[Hollow.At(x, y)] = false;
                }
            }

            // what is left standing keeps its face free of other rock
            for (var y = bottom - pit.Wall; y < bottom; y++)
            {
                for (var x = left; x < left + width; x++)
                {
                    walk[Hollow.At(x, y)] = y < bottom - pit.Wall;
                }
            }
        }
    }

    /// <summary>
    /// Over every floor the wall rises: the tiles above it are open too, they show its face
    /// </summary>
    private static void Lift(Hollow pit, bool[] walk)
    {
        for (var x = pit.Left; x <= pit.Right; x++)
        {
            var left = 0;
            for (var y = pit.Bottom; y <= pit.Top; y++)
            {
                if (walk[Hollow.At(x, y)])
                    left = pit.Wall + 1;

                pit.Open[Hollow.At(x, y)] = left > 0;
                left--;
            }
        }
    }

    /// <summary>
    /// Takes away what the art has no piece for: rock or floor less than three tiles across. The mouths stay as they are
    /// </summary>
    private static bool[] Smooth(Hollow pit, bool[] open, Mouth[] mouths)
    {
        for (var round = 0; round < 8; round++)
        {
            var before = open;
            open = Opened(pit, open, false);
            open = Opened(pit, open, true);
            for (var i = 0; i < mouths.Length; i++)
            {
                if (mouths[i] != Mouth.None)
                    open[i] = mouths[i] == Mouth.Way;
            }

            BreakCorners(pit, open, mouths);
            Trim(pit, open, mouths);
            if (before.AsSpan().SequenceEqual(open))
                break;
        }

        return open;
    }

    /// <summary>
    /// What is left of the tiles of one kind when everything goes that no cross of five tiles fits into
    /// </summary>
    private static bool[] Opened(Hollow pit, bool[] open, bool kind)
    {
        var kept = new bool[open.Length];
        for (var y = pit.Bottom; y <= pit.Top; y++)
        {
            for (var x = pit.Left; x <= pit.Right; x++)
            {
                kept[Hollow.At(x, y)] = Is(x, y) && Is(x - 1, y) && Is(x + 1, y) && Is(x, y - 1) && Is(x, y + 1);
            }
        }

        var grown = new bool[open.Length];
        for (var y = pit.Bottom; y <= pit.Top; y++)
        {
            for (var x = pit.Left; x <= pit.Right; x++)
            {
                var any = Kept(x, y) || Kept(x - 1, y) || Kept(x + 1, y) || Kept(x, y - 1) || Kept(x, y + 1);
                grown[Hollow.At(x, y)] = any == kind;
            }
        }

        return grown;

        // all around there is nothing open
        bool Is(int x, int y)
        {
            return pit.Frames(x, y) ? open[Hollow.At(x, y)] == kind : !kind;
        }

        bool Kept(int x, int y)
        {
            return pit.Frames(x, y) ? kept[Hollow.At(x, y)] : !kind;
        }
    }

    /// <summary>
    /// Two rocks that touch with a corner only, or two rooms that do: one of them gives way
    /// </summary>
    private static void BreakCorners(Hollow pit, bool[] open, Mouth[] mouths)
    {
        for (var y = pit.Bottom; y < pit.Top; y++)
        {
            for (var x = pit.Left; x < pit.Right; x++)
            {
                var a = open[Hollow.At(x, y)];
                var b = open[Hollow.At(x + 1, y)];
                if (a == b || a != open[Hollow.At(x + 1, y + 1)] || b != open[Hollow.At(x, y + 1)])
                    continue;

                var lower = Hollow.At(a ? x : x + 1, y);
                open[mouths[lower] == Mouth.None ? lower : Hollow.At(a ? x + 1 : x, y + 1)] = false;
            }
        }
    }

    /// <summary>
    /// Rock one tile wide or one tile thick crumbles: there is no piece of wall with an edge on both sides
    /// </summary>
    private static void Trim(Hollow pit, bool[] open, Mouth[] mouths)
    {
        bool crumbled;
        do
        {
            crumbled = false;
            for (var y = pit.Bottom + 1; y < pit.Top; y++)
            {
                for (var x = pit.Left + 1; x < pit.Right; x++)
                {
                    var at = Hollow.At(x, y);
                    if (open[at] || mouths[at] != Mouth.None || !(open[at - 1] && open[at + 1] || open[at - Hollow.Width] && open[at + Hollow.Width]))
                        continue;

                    open[at] = true;
                    crumbled = true;
                }
            }
        }
        while (crumbled);
    }

    internal static void FindFaces(Hollow pit)
    {
        for (var x = pit.Left; x <= pit.Right; x++)
        {
            var row = 0;
            for (var y = pit.Top; y >= pit.Bottom; y--)
            {
                var at = Hollow.At(x, y);
                if (!pit.Open[at])
                {
                    row = 1;
                    pit.Face[at] = 0;
                    continue;
                }

                pit.Face[at] = (byte) (row >= 1 && row <= pit.Wall ? row : 0);
                row++;
            }
        }
    }

    /// <summary>
    /// Walks through the cave from the way in. Floor that cannot be reached is filled up again: false, once more then
    /// </summary>
    private static bool Flood(Hollow pit, bool[] walk)
    {
        Array.Fill(pit.Way, float.PositiveInfinity);
        var queue = new PriorityQueue<(int X, int Y), float>();
        for (var i = 1; i <= 2; i++)
        {
            var start = pit.Index(pit.Entrances[0] + new Vector2i(i, 0));
            pit.Way[start] = 0f;
            queue.Enqueue((start % Hollow.Width, start / Hollow.Width), 0f);
        }

        while (queue.TryDequeue(out var at, out var way))
        {
            if (way > pit.Way[Hollow.At(at.X, at.Y)])
                continue;

            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var (x, y) = (at.X + dx, at.Y + dy);

                    // not round the corner of a wall
                    if (!pit.IsFloor(x, y) || !pit.IsFloor(at.X, y) || !pit.IsFloor(x, at.Y))
                        continue;

                    var next = way + (dx != 0 && dy != 0 ? 1.41421f : 1f);
                    if (next >= pit.Way[Hollow.At(x, y)])
                        continue;

                    pit.Way[Hollow.At(x, y)] = next;
                    queue.Enqueue((x, y), next);
                }
            }
        }

        var whole = true;
        for (var i = 0; i < walk.Length; i++)
        {
            var floor = pit.Open[i] && pit.Face[i] == 0 && !pit.Void[i];
            walk[i] = floor && pit.Way[i] < float.PositiveInfinity;
            whole &= floor == walk[i];
        }

        return whole;
    }

    /// <summary>
    /// Every tile of rock at the edge has a piece made for it
    /// </summary>
    private static bool IsSound(Hollow pit)
    {
        for (var y = pit.Bottom; y <= pit.Top; y++)
        {
            for (var x = pit.Left; x <= pit.Right; x++)
            {
                if (pit.IsOpen(x, y))
                    continue;

                if (pit.IsOpen(x - 1, y) && pit.IsOpen(x + 1, y) || pit.IsOpen(x, y - 1) && pit.IsOpen(x, y + 1))
                    return false;
            }
        }

        return true;
    }

    #endregion
}
