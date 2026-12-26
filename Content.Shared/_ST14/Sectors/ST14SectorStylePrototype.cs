using Robust.Shared.Prototypes;

namespace Content.Shared._ST14.Sectors;

/// <summary>
/// The character of the ground the sector generator makes: how many cliffs, rocks, pits and how much of everything small.
/// The defaults are read off a piece of ground a mapper laid by hand. Belts, bluffs, hills, ridges, pits, craters, rivers
/// and trails are counts for the whole sector; rocks, grass, dunes and the other small things are measured against that
/// piece of ground: 1 is as much as there, 2 twice as much
/// </summary>
[Prototype("st14SectorStyle")]
public sealed partial class ST14SectorStylePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// The terrain of the galaxy map whose new sectors get their ground in this style (ST14SectorTerrainPrototype.Index),
    /// -1 for none. Of several styles for one terrain every sector gets one at random
    /// </summary>
    [DataField]
    public int Terrain = -1;

    /// <summary>
    /// Escarpments running across the sector from west to east, broken by the roads and by passes
    /// </summary>
    [DataField]
    public int Belts = 6;

    /// <summary>
    /// How much of the sector stays free of cliffs altogether: 0 none of it, 1 all of it
    /// </summary>
    [DataField]
    public float Flats = 0.3f;

    /// <summary>
    /// Bluffs on their own between the escarpments
    /// </summary>
    [DataField]
    public int Bluffs = 16;

    /// <summary>
    /// How wide one bluff may be, in tiles
    /// </summary>
    [DataField]
    public int BluffMinWidth = 16;

    [DataField]
    public int BluffMaxWidth = 90;

    /// <summary>
    /// How often a wide bluff has a second, smaller one on top of it
    /// </summary>
    [DataField]
    public float Terraces = 0.5f;

    /// <summary>
    /// Steep hills closed off all round, nobody gets on top
    /// </summary>
    [DataField]
    public int Hills = 8;

    /// <summary>
    /// Low ridges standing on their own
    /// </summary>
    [DataField]
    public int Ridges = 26;

    /// <summary>
    /// Tiles left free between two cliffs
    /// </summary>
    [DataField]
    public int Pass = 6;

    /// <summary>
    /// The rim of a bluff cut by a narrow cleft, by a steep step: the chance at every turn of the rim
    /// </summary>
    [DataField]
    public float Clefts = 0.22f;

    [DataField]
    public float Steps = 0.12f;

    /// <summary>
    /// Caves under the mountains, each with an arch in the face of one. The queens of the hive sit in them. There are
    /// fewer when the mountains have no room for so many
    /// </summary>
    [DataField]
    public int Caves = 4;

    /// <summary>
    /// How many groups of rocks, 1 is as many as on ground laid by hand, and the largest number of rocks in one
    /// </summary>
    [DataField]
    public float Rocks = 1f;

    [DataField]
    public int RockGroup = 3;

    /// <summary>
    /// No open ground is further than this from something to take cover behind, in tiles
    /// </summary>
    [DataField]
    public float Cover = 8f;

    [DataField]
    public float Cacti = 1f;

    [DataField]
    public int Pits = 22;

    [DataField]
    public int TarPits;

    /// <summary>
    /// Rings of thrown up rock around cracked ground
    /// </summary>
    [DataField]
    public int Craters;

    /// <summary>
    /// How much of everything small, 1 is as much as on ground laid by hand. Against each other they also say what the
    /// stretches of the sector are: the more dunes, the more of it is a field of drifts
    /// </summary>
    [DataField]
    public float Grass = 1f;

    [DataField]
    public float Dunes = 1f;

    [DataField]
    public float Cracks = 1f;

    /// <summary>
    /// Bare rock showing through the sand, and rubble
    /// </summary>
    [DataField]
    public float Scree = 1f;

    /// <summary>
    /// Dry grass: reeds, tufts and mounds in loose bunches
    /// </summary>
    [DataField]
    public float Reeds = 1f;

    /// <summary>
    /// How far across a stretch of ground with a face of its own is, in tiles: a field of drifts, a dried up pan, green
    /// ground, bare rock, dry grass
    /// </summary>
    [DataField]
    public float Stretch = 40f;

    /// <summary>
    /// Beds of dried up rivers winding across the sector
    /// </summary>
    [DataField]
    public int Rivers = 3;

    /// <summary>
    /// Trails of footprints in the whole sector. Rare on purpose: somebody passed here once
    /// </summary>
    [DataField]
    public int Trails = 4;

    /// <summary>
    /// The resource points: the first stands near the middle, the others around it, as far from every pair of sides
    /// </summary>
    [DataField]
    public List<EntProtoId> Points = new() { "ST14ArmiumField", "ST14ArmiumField", "ST14AuronField", "ST14NeftField" };

    /// <summary>
    /// How far from the middle the points around it stand, in tiles
    /// </summary>
    [DataField]
    public float PointDistance = 66f;
}
