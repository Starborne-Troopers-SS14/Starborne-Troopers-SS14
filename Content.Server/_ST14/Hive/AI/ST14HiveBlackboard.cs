using System.Numerics;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.MainHub;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The ground of one sector, or of one map outside the war: the bugs on all its levels are counted on it
/// </summary>
public sealed class ST14HiveArea(EntityUid map, EntityUid grid, int cell)
{
    public readonly EntityUid Map = map;
    public readonly EntityUid Grid = grid;

    /// <summary>
    /// The sector of the galaxy map, -1 for any other map
    /// </summary>
    public readonly int Cell = cell;

    public Matrix3x2 ToWorld = Matrix3x2.Identity;
    public Matrix3x2 ToLocal = Matrix3x2.Identity;
    public Angle Rotation;

    public readonly List<Entity<ST14HiveBugMindComponent>> Bugs = new();

    /// <summary>
    /// Living queens on the ground of the area
    /// </summary>
    public readonly List<(EntityUid Uid, Vector2 Position)> Queens = new();

    public ST14HiveInfluence? Influence;
}

/// <summary>
/// The influence maps of an area, over cells of a few tiles
/// </summary>
public sealed class ST14HiveInfluence
{
    public readonly Vector2i Origin;
    public readonly int Cell;
    public readonly int Width;
    public readonly int Height;

    /// <summary>
    /// How many guns cover the cell, in troopers
    /// </summary>
    public readonly float[] Firepower;

    /// <summary>
    /// How thin the cover is next to the strong places: high where the enemy is near and hardly shoots
    /// </summary>
    public readonly float[] Weakness;

    /// <summary>
    /// Worth of the ground: resource points the hive does not hold
    /// </summary>
    public readonly float[] Resource;

    /// <summary>
    /// Who holds the ground: above zero the hive, below the troopers
    /// </summary>
    public readonly float[] Control;

    public ST14HiveInfluence(ST14HiveNavGrid nav, int cell)
    {
        Origin = nav.Origin;
        Cell = cell;
        Width = nav.Width / cell + 1;
        Height = nav.Height / cell + 1;
        Firepower = new float[Width * Height];
        Weakness = new float[Width * Height];
        Resource = new float[Width * Height];
        Control = new float[Width * Height];
    }

    public int Index(Vector2 position)
    {
        var x = (int) MathF.Floor((position.X - Origin.X) / Cell);
        var y = (int) MathF.Floor((position.Y - Origin.Y) / Cell);
        return x < 0 || y < 0 || x >= Width || y >= Height ? -1 : y * Width + x;
    }

    public float At(float[] map, Vector2 position)
    {
        var index = Index(position);
        return index < 0 ? 0f : map[index];
    }

    public Vector2 CenterOf(int index)
    {
        return new Vector2((index % Width + 0.5f) * Cell + Origin.X, (index / Width + 0.5f) * Cell + Origin.Y);
    }

    /// <summary>
    /// Adds a value that fades to nothing towards the edge of the circle
    /// </summary>
    public void Stamp(float[] map, Vector2 position, float value, float range)
    {
        var reach = (int) MathF.Ceiling(range / Cell);
        var cx = (int) MathF.Floor((position.X - Origin.X) / Cell);
        var cy = (int) MathF.Floor((position.Y - Origin.Y) / Cell);
        for (var y = Math.Max(0, cy - reach); y <= Math.Min(Height - 1, cy + reach); y++)
        {
            for (var x = Math.Max(0, cx - reach); x <= Math.Min(Width - 1, cx + reach); x++)
            {
                var index = y * Width + x;
                var distance = (CenterOf(index) - position).Length();
                if (distance < range)
                    map[index] += value * MathF.Min(1f, 1.4f * (1f - distance / range));
            }
        }
    }

    public void Clear()
    {
        Array.Clear(Firepower);
        Array.Clear(Weakness);
        Array.Clear(Resource);
        Array.Clear(Control);
    }
}

/// <summary>
/// A trooper the hive knows of
/// </summary>
public sealed class ST14HiveContact(EntityUid uid, ST14HiveArea area)
{
    public readonly EntityUid Uid = uid;
    public ST14HiveArea Area = area;
    public Vector2 Position;
    public TimeSpan LastSeen;

    /// <summary>
    /// Seen or felt in the last look around
    /// </summary>
    public bool Visible;

    public bool Medic;
    public bool Armed;
    public bool Down;

    /// <summary>
    /// Nobody of their own near
    /// </summary>
    public bool Lone;

    /// <summary>
    /// Part of the health left
    /// </summary>
    public float Health = 1f;

    /// <summary>
    /// Bugs after this trooper
    /// </summary>
    public int Hunters;

    /// <summary>
    /// When the swarm was last stirred by this trooper
    /// </summary>
    public TimeSpan Announced = -TimeSpan.FromHours(1);
}

/// <summary>
/// An enemy building the hive knows of. It is remembered until it is gone
/// </summary>
public sealed class ST14HiveKnownStructure(EntityUid uid, ST14HiveArea area, ST14HiveStructureData data)
{
    public readonly EntityUid Uid = uid;
    public readonly ST14HiveStructureData Data = data;
    public ST14HiveArea Area = area;
    public Vector2 Position;

    /// <summary>
    /// Bugs tearing it down
    /// </summary>
    public int Hunters;
}

/// <summary>
/// A resource point. The hive always knows where they lie, and who held it when a bug last saw it
/// </summary>
public sealed class ST14HiveKnownPoint(EntityUid field, ST14HiveArea area, Vector2 position)
{
    public readonly EntityUid Field = field;
    public readonly ST14HiveArea Area = area;
    public readonly Vector2 Position = position;
    public ST14GalaxyFaction? Holder;
    public TimeSpan LastSeen = -TimeSpan.FromHours(1);

    /// <summary>
    /// The bug on its way to plant a nest here
    /// </summary>
    public EntityUid? Planter;
}

/// <summary>
/// A big squad the brain bug senses far off, roughly
/// </summary>
public sealed record ST14HiveRumour(ST14HiveArea Area, Vector2 Position, int Size, TimeSpan Until);

/// <summary>
/// Troopers standing together
/// </summary>
public sealed record ST14HiveSquad(ST14HiveArea Area, Vector2 Position, List<ST14HiveContact> Members);

/// <summary>
/// The shared memory of the hive. The strategy, the packs and every single bug read it, the senses and the economy write
/// </summary>
public sealed class ST14HiveBlackboard
{
    public readonly Dictionary<EntityUid, ST14HiveContact> Contacts = new();
    public readonly Dictionary<EntityUid, ST14HiveKnownStructure> Structures = new();
    public readonly List<ST14HiveKnownPoint> Points = new();
    public readonly List<ST14HiveRumour> Rumours = new();
    public readonly List<ST14HivePack> Packs = new();
    public readonly List<ST14HiveOperation> Operations = new();

    public readonly Dictionary<ST14HiveBudget, float> Biomass = new();

    /// <summary>
    /// All biomass of the battle, spent or not
    /// </summary>
    public float Gathered;

    /// <summary>
    /// Living nests of the hive
    /// </summary>
    public int Nests;

    public int Population;
    public int WantedPopulation;

    /// <summary>
    /// How hard the hive itself is being hit, 0 to 1, fades away
    /// </summary>
    public float HiveThreat;

    /// <summary>
    /// Where it was hit last
    /// </summary>
    public (ST14HiveArea Area, Vector2 Position, TimeSpan At)? HiveHit;

    /// <summary>
    /// How hard the troopers press: bugs lost and damage to the hive, fades away
    /// </summary>
    public float Aggression;

    public int Phase;
    public TimeSpan Started;
    public TimeSpan LastOperation;

    public void Reset()
    {
        Contacts.Clear();
        Structures.Clear();
        Points.Clear();
        Rumours.Clear();
        Packs.Clear();
        Operations.Clear();
        Biomass.Clear();
        Gathered = 0f;
        Nests = 0;
        Population = 0;
        WantedPopulation = 0;
        HiveThreat = 0f;
        HiveHit = null;
        Aggression = 0f;
        Phase = 0;
    }
}

/// <summary>
/// A strategic action under way
/// </summary>
public sealed class ST14HiveOperation(ST14HiveActionData action, ST14HiveArea area, Vector2 position)
{
    public readonly ST14HiveActionData Action = action;
    public ST14HiveArea Area = area;
    public Vector2 Position = position;

    /// <summary>
    /// The resource point it is after, when it is after one
    /// </summary>
    public ST14HiveKnownPoint? Point;

    public readonly List<ST14HivePack> Packs = new();

    /// <summary>
    /// The tunnel the packs go through
    /// </summary>
    public EntityUid? Tunnel;
}

public enum ST14HivePackState : byte
{
    /// <summary>
    /// The bugs come together
    /// </summary>
    Gathering,

    /// <summary>
    /// On the way to the target
    /// </summary>
    Advancing,

    /// <summary>
    /// The flank lies near the target until the vanguard strikes
    /// </summary>
    Waiting,

    Assault,

    /// <summary>
    /// The target is gone: looking for the next one
    /// </summary>
    Scatter,
}

/// <summary>
/// Bugs acting together
/// </summary>
public sealed class ST14HivePack(string id, ST14HivePackData data, ST14HiveOperation operation)
{
    public readonly string Id = id;
    public readonly ST14HivePackData Data = data;
    public readonly ST14HiveOperation Operation = operation;
    public readonly List<EntityUid> Members = new();

    /// <summary>
    /// How many it set out with
    /// </summary>
    public int Strength;

    public ST14HivePackState State;
    public TimeSpan StateSince;

    /// <summary>
    /// The last time the pack had somebody to fight
    /// </summary>
    public TimeSpan LastContact;

    /// <summary>
    /// Where the bugs come together
    /// </summary>
    public ST14HiveArea RallyArea = operation.Area;
    public Vector2 Rally;

    /// <summary>
    /// Where the pack is going now
    /// </summary>
    public ST14HiveArea GoalArea = operation.Area;
    public Vector2 Goal;

    /// <summary>
    /// How far the middle of the pack has to go, for the fast ones to wait and for the support to keep behind
    /// </summary>
    public float Distance = float.PositiveInfinity;

    /// <summary>
    /// Since when none of the pack has a way to the goal
    /// </summary>
    public TimeSpan? NoWaySince;
}
