using System.Linq;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// Fills a cave the way the artist's maps are filled: big things lean against the walls, grass grows along their feet,
/// the middle of a room stays open with a few marks and stones on it. Every room has something that glows
/// </summary>
public sealed partial class ST14CaveGenerator
{
    /// <summary>
    /// Floor of a room by where it is: under a wall, beside one, at the edge of the rock below, in a corner, out in the open
    /// </summary>
    private sealed class Floors
    {
        public readonly List<Vector2> All = new();
        public readonly List<Vector2> Foot = new();
        public readonly List<Vector2> Side = new();
        public readonly List<Vector2> Brink = new();
        public readonly List<Vector2> Corner = new();
        public readonly List<Vector2> Middle = new();

        /// <summary>
        /// Straight stretches of the wall over it: the first and the last column and the row of the rim
        /// </summary>
        public readonly List<(int Left, int Right, int Rim)> Fronts = new();

        /// <summary>
        /// Ledges with room for something on top
        /// </summary>
        public readonly List<Vector2> Shelves = new();
    }

    private void Furnish(Hollow pit, ST14CavePlan plan)
    {
        PaintCave(pit);

        // nothing lies on the stones along the edge of a chasm
        foreach (var edge in plan.Entities.Where(e => e.Id.StartsWith(ChasmPiece, StringComparison.Ordinal)))
        {
            _canvas.Paint(ST14SectorShapes.Get(edge.Id).Drawn, edge.Tile.X * PerTile, edge.Tile.Y * PerTile, FaceCell);
        }

        var rooms = Survey(pit);
        foreach (var (room, floors) in rooms)
        {
            PlaceRocks(plan, room, floors);
        }

        foreach (var (room, floors) in rooms)
        {
            Grow(plan, room, floors);
            Hang(pit, plan, room, floors);
        }

        DropHoles(plan, rooms);
        foreach (var (_, floors) in rooms)
        {
            Plant(plan, floors);
        }

        Litter(pit, plan, rooms.Values.SelectMany(f => f.Middle).ToList());
    }

    private Dictionary<Chamber, Floors> Survey(Hollow pit)
    {
        var rooms = pit.Rooms.ToDictionary(r => r, _ => new Floors());
        for (var y = 1; y < Hollow.Height - 1; y++)
        {
            for (var x = 1; x < Hollow.Width - 1; x++)
            {
                if (!pit.IsOpen(x, y))
                    continue;

                var tile = pit.Tile(x, y);
                var at = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
                var floors = rooms[RoomAt(pit, at)];
                if (pit.Shelf[Hollow.At(x, y)])
                    floors.Shelves.Add(at);

                if (!pit.IsFloor(x, y) || pit.Blocked[Hollow.At(x, y)] || pit.Mouths[Hollow.At(x, y)] != Mouth.None)
                    continue;

                floors.All.Add(at);
                var up = !pit.IsFloor(x, y + 1);
                var down = !pit.IsFloor(x, y - 1);
                var side = !pit.IsFloor(x - 1, y) || !pit.IsFloor(x + 1, y);
                if (up)
                    floors.Foot.Add(at);
                if (down)
                    floors.Brink.Add(at);
                if (side)
                    floors.Side.Add(at);
                if (side && (up || down))
                    floors.Corner.Add(at);
                if (!up && !down && !side)
                    floors.Middle.Add(at);
            }
        }

        // straight walls, read along the rims
        var rock = new Rock(pit);
        for (var y = 1; y < Hollow.Height; y++)
        {
            for (var x = 1; x < Hollow.Width - 1; x++)
            {
                if (!Flat(x, y) || Flat(x - 1, y))
                    continue;

                var right = x;
                while (Flat(right + 1, y))
                {
                    right++;
                }

                rooms[RoomAt(pit, (Vector2) pit.Tile((x + right) / 2, y - pit.Wall))].Fronts.Add((x, right, y));
            }
        }

        return rooms;

        bool Flat(int x, int y)
        {
            return pit.IsRock(x, y) && rock.SideOf(x, y) == Side.South;
        }
    }

    #region Rocks

    private void PlaceRocks(ST14CavePlan plan, Chamber room, Floors floors)
    {
        var walls = floors.Foot.Concat(floors.Foot).Concat(floors.Side).Concat(floors.Brink).ToList();
        var (great, some, small) = room.Role switch
        {
            Role.Hall => (Chance(0.75f) ? 1 : 0, _random.Next(1, 4), _random.Next(2, 5)),
            Role.Den => (0, _random.Next(1, 3), _random.Next(1, 4)),
            Role.Gate => (0, _random.Next(0, 2), _random.Next(1, 3)),
            _ => (0, _random.Next(0, 2), _random.Next(1, 3)),
        };

        Lean(plan, GreatRocks, walls, great, 0.85f, 1.5f);
        Lean(plan, Rocks, walls, some, 0.7f, 1.2f);
        Lean(plan, SmallRocks, walls, small, 0.45f, 0.5f);
        Lean(plan, Heaps, walls, Chance(room.Role == Role.Hall ? 0.8f : 0.3f) ? 1 : 0, 0.8f, 0.8f);

        // stalagmites grow in the corners, small ones around the great
        for (var i = _random.Next(room.Role == Role.Hall ? 1 : 0, room.Role is Role.Hall or Role.Den ? 4 : 2); i > 0 && floors.Corner.Count > 0; i--)
        {
            for (var tries = 0; tries < 20; tries++)
            {
                var corner = Pick(floors.Corner) + new Vector2(Between(-0.8f, 0.8f), Between(0f, 1.2f));
                if (Put(plan, Stalagmites, corner) is not { } group)
                    continue;

                for (var j = _random.Next(1, 5); j > 0; j--)
                {
                    PutBeside(plan, SmallStalagmites, group, 1.6f, 2);
                }

                break;
            }
        }

        Lean(plan, SmallStalagmites, walls, _random.Next(0, 4), 0f, 0.6f);
    }

    /// <summary>
    /// Puts something solid against the walls, with what came down along with it
    /// </summary>
    private void Lean(ST14CavePlan plan, Kind kind, List<Vector2> walls, int count, float company, float reach)
    {
        for (var i = 0; i < count && walls.Count > 0; i++)
        {
            for (var tries = 0; tries < 60; tries++)
            {
                // a rock is higher than it is deep: its middle comes to lie over the foot of the wall behind it
                if (Put(plan, kind, Pick(walls) + new Vector2(Between(-reach, reach), Between(-reach * 0.4f, reach)), 1, 4) is not { } rock)
                    continue;

                if (Chance(company))
                    PutBeside(plan, kind == GreatRocks && Chance(0.5f) ? Heaps : Rubble, rock, 1.2f);
                if (Chance(company))
                    PutBeside(plan, SmallRocks, rock, 1f);
                for (var j = _random.Next(0, 4); j > 0; j--)
                {
                    PutBeside(plan, Stones, rock, 1f, 1, MathF.PI, MathF.Tau);
                }

                break;
            }
        }
    }

    /// <summary>
    /// Holes in the ground, off the ways and never near the den
    /// </summary>
    private void DropHoles(ST14CavePlan plan, Dictionary<Chamber, Floors> rooms)
    {
        var places = rooms.Where(r => r.Key.Role is Role.Hall or Role.Nook).SelectMany(r => r.Value.All).ToList();
        for (var i = _random.Next(0, 4); i > 0 && places.Count > 0; i--)
        {
            for (var tries = 0; tries < 40; tries++)
            {
                if (Put(plan, Holes, Pick(places), 5) is not { } hole)
                    continue;

                for (var j = _random.Next(0, 3); j > 0; j--)
                {
                    PutBeside(plan, Crumbs, hole, 1.2f);
                }

                break;
            }
        }
    }

    #endregion

    #region Growth

    private void Grow(ST14CavePlan plan, Chamber room, Floors floors)
    {
        // on the ledges first, they are overgrown
        var tops = floors.Shelves;
        if (tops.Count > 0)
        {
            for (var i = Math.Min(4, 1 + tops.Count / 7); i > 0; i--)
            {
                Mushrooms(plan, tops, 0.9f);
            }

            for (var i = tops.Count / 5; i > 0; i--)
            {
                Bunch(plan, Chance(0.5f) ? OrangeFlowers : Chance(0.5f) ? WhiteFlowers : Tufts, Pick(tops), _random.Next(1, 4), 0.6f, 1.2f);
            }

            for (var i = tops.Count / 6; i > 0; i--)
            {
                Put(plan, Crumbs, Pick(tops), 0);
            }
        }

        // and something that glows in every room, more of it in the larger ones
        var clumps = 1 + floors.All.Count / 130 + (room.Role == Role.Den ? 2 : 0);
        for (var i = 0; i < clumps; i++)
        {
            Mushrooms(plan, Chance(0.7f) ? floors.Foot : floors.Side, 0.6f);
        }
    }

    private void Mushrooms(ST14CavePlan plan, List<Vector2> places, float company)
    {
        if (places.Count == 0)
            return;

        for (var tries = 0; tries < 24; tries++)
        {
            if (Put(plan, BigMushrooms, Pick(places) + new Vector2(Between(-0.4f, 0.4f), Between(-0.4f, 0.2f)), 0) is not { } big)
                continue;

            for (var i = _random.Next(1, 4); i > 0; i--)
            {
                PutBeside(plan, SmallMushrooms, big, 0.6f, 0);
            }

            if (Chance(company))
                PutBeside(plan, Chance(0.5f) ? Tufts : OrangeFlowers, big, 0.8f, 0);
            return;
        }
    }

    /// <summary>
    /// Webs and shelf fungi on the walls
    /// </summary>
    private void Hang(Hollow pit, ST14CavePlan plan, Chamber room, Floors floors)
    {
        var fronts = floors.Fronts.ToList();
        if (fronts.Count == 0)
            return;

        var webs = room.Role switch { Role.Den => 4, Role.Hall => 2, _ => 1 };
        for (var i = 0; i < webs; i++)
        {
            var (left, right, rim) = Pick(fronts);
            var origin = (Vector2) pit.Origin;
            var top = rim + origin.Y;
            switch (_random.Next(4))
            {
                case 0 when right - left >= 1:
                    Put(plan, HangingWebs, new Vector2(Between(left + 1f, right) + origin.X, top - 0.75f), 0, 2);
                    break;
                case 1:
                    Put(plan, LeftWebs, new Vector2(left + 0.6f + origin.X, top - 0.8f), 0);
                    break;
                case 2:
                    Put(plan, RightWebs, new Vector2(right + 0.4f + origin.X, top - 0.8f), 0);
                    break;
                default:
                    Put(plan, StandingWebs, new Vector2(Between(left, right + 1f) + origin.X, top - pit.Wall + 0.1f), 0);
                    break;
            }
        }

        if (!Chance(room.Role == Role.Gate ? 0.2f : 0.55f))
            return;

        // a family of fungi on one stretch of the wall, red and blue between each other
        var front = fronts.MaxBy(f => f.Right - f.Left + Between(0f, 2f));
        var kinds = Chance(0.4f) ? new[] { BlueShelves } : Chance(0.3f) ? [RedShelves] : [BlueShelves, RedShelves];
        for (var i = 2 + (front.Right - front.Left) * _random.Next(1, 3); i > 0; i--)
        {
            var at = new Vector2(Between(front.Left - 0.8f, front.Right + 1.8f), Between(front.Rim - pit.Wall + 1.1f, front.Rim - 0.3f));
            Put(plan, Pick(kinds), at + (Vector2) pit.Origin, 2, 2);
        }
    }

    /// <summary>
    /// Reeds along the foot of the walls and around the rocks, flowers and tufts between them
    /// </summary>
    private void Plant(ST14CavePlan plan, Floors floors)
    {
        var edges = floors.Foot.Concat(floors.Foot).Concat(floors.Side).Concat(floors.Brink).ToList();
        if (edges.Count == 0)
            return;

        for (var i = Some(floors.All.Count / 34f); i > 0; i--)
        {
            Bunch(plan, Reeds, Pick(edges), _random.Next(2, 8), 0.95f, 1.6f);
        }

        for (var i = Some(floors.All.Count / 85f); i > 0; i--)
        {
            Bunch(plan, Chance(0.65f) ? WhiteFlowers : OrangeFlowers, Pick(edges), _random.Next(1, 5), 0.8f, 1.5f);
        }

        for (var i = Some(floors.All.Count / 110f); i > 0; i--)
        {
            Bunch(plan, Tufts, Pick(edges), _random.Next(2, 5), 0.7f, 1.2f);
        }
    }

    /// <summary>
    /// The open floor: old scratches in twos and threes, and stones
    /// </summary>
    private void Litter(Hollow pit, ST14CavePlan plan, List<Vector2> middle)
    {
        if (middle.Count == 0)
            return;

        for (var i = middle.Count / 26; i > 0; i--)
        {
            var at = Pick(middle);
            for (var j = _random.Next(1, 4); j > 0; j--)
            {
                Put(plan, IsBrown(plan, at) ? BrownMarks : DarkMarks, at);
                at += new Vector2(Between(-1.6f, 1.6f), Between(-1.4f, 1.4f));
            }
        }

        for (var i = middle.Count / 18; i > 0; i--)
        {
            Put(plan, Chance(0.35f) ? Stones : Crumbs, Pick(middle), 2);
        }
    }

    private static bool IsBrown(ST14CavePlan plan, Vector2 at)
    {
        return plan.Floor.TryGetValue(ST14SectorLayout.Tile(at), out var floor) && floor.Tile.Contains("Brown", StringComparison.Ordinal);
    }

    /// <summary>
    /// A whole number that comes out as <paramref name="average"/> on the average
    /// </summary>
    private int Some(float average)
    {
        return (int) average + (Chance(average - MathF.Floor(average)) ? 1 : 0);
    }

    #endregion
}
