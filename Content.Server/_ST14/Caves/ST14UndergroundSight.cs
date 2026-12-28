using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Shared._ST14.Sectors;

namespace Content.Server._ST14.Caves;

/// <summary>
/// What a trooper sees from where they stand in a cave: everything on their screen an open way leads to, and the rock
/// around it. A tunnel that runs behind the rock beside them stays unseen, however near it is
/// </summary>
public sealed class ST14UndergroundSight
{
    /// <summary>
    /// How far a screen reaches from its middle, to a side and up or down, in tiles
    /// </summary>
    public const int Aside = 15;
    public const int Up = 9;

    /// <summary>
    /// How much of the rock around the open ground is seen, in tiles. Between two tunnels there are always three
    /// </summary>
    public const int IntoRock = 2;

    // the screen with the rock around it
    private const int Left = Aside + IntoRock;
    private const int Bottom = Up + IntoRock;
    private const int Width = Left * 2 + 1;
    private const int Height = Bottom * 2 + 1;

    /// <summary>
    /// The tiles of the screen that are on the list already
    /// </summary>
    private readonly bool[] _listed = new bool[Width * Height];

    /// <summary>
    /// The open tiles seen, from the nearest on: how far they are from the one who looks
    /// </summary>
    private readonly (int X, int Y)[] _open = new (int X, int Y)[Width * Height];

    /// <summary>
    /// The tiles seen by the last look, each once
    /// </summary>
    public readonly List<int> Seen = new();

    /// <summary>
    /// Looks around from a tile of a level
    /// </summary>
    /// <param name="level">The level as it is</param>
    public void Look(ST14UndergroundSheet level, int x, int y)
    {
        Seen.Clear();
        Array.Clear(_listed);
        var count = 0;

        // who stands at the ragged foot of a wall may be over a tile that counts as rock
        Reach(0, 0);
        for (var i = 0; i < ST14CaveGenerator.Around.Length && count == 0; i++)
        {
            Reach(ST14CaveGenerator.Around[i].X, ST14CaveGenerator.Around[i].Y);
        }

        for (var next = 0; next < count; next++)
        {
            var (dx, dy) = _open[next];
            var walled = !Reach(dx + 1, dy);
            walled |= !Reach(dx - 1, dy);
            walled |= !Reach(dx, dy + 1);
            walled |= !Reach(dx, dy - 1);
            if (walled)
                SeeRock(dx, dy);
        }

        return;

        // false for rock, true for all that is open, on the screen or beyond its edge
        bool Reach(int dx, int dy)
        {
            if (!IsOpen(level.Get(x + dx, y + dy)))
                return false;

            if (Math.Abs(dx) <= Aside && Math.Abs(dy) <= Up && List(dx, dy))
                _open[count++] = (dx, dy);

            return true;
        }

        void SeeRock(int fromX, int fromY)
        {
            for (var dy = fromY - IntoRock; dy <= fromY + IntoRock; dy++)
            {
                for (var dx = fromX - IntoRock; dx <= fromX + IntoRock; dx++)
                {
                    if (level.Get(x + dx, y + dy) == ST14UndergroundTile.Rock)
                        List(dx, dy);
                }
            }
        }

        // false when the tile is on the list already
        bool List(int dx, int dy)
        {
            ref var listed = ref _listed[(dy + Bottom) * Width + dx + Left];
            if (listed)
                return false;

            listed = true;
            Seen.Add(ST14UndergroundSheet.At(x + dx, y + dy));
            return true;
        }
    }

    private static bool IsOpen(ST14UndergroundTile tile)
    {
        return tile is not (ST14UndergroundTile.Rock or ST14UndergroundTile.Unknown);
    }
}
