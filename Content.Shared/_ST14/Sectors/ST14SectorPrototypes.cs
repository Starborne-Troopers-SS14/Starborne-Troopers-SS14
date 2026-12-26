using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._ST14.Sectors;

/// <summary>
/// A kind of ground a sector of a war planet can have. A sector nobody has fought over yet gets ground of its own from
/// the generator, in the style made for its terrain (<see cref="ST14SectorStylePrototype.Terrain"/>), or now and then
/// one of the maps mappers drew for it. From its first battle on it keeps that in its save
/// </summary>
[Prototype("st14SectorTerrain")]
public sealed partial class ST14SectorTerrainPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// The terrain index of the sectors on the galaxy map, from 0
    /// </summary>
    [DataField(required: true)]
    public int Index;

    /// <summary>
    /// Map files mappers drew for the sectors of this kind
    /// </summary>
    [DataField]
    public List<ResPath> Maps = new();

    /// <summary>
    /// How often a new sector takes one of these maps instead of ground from the generator: 0 never, 1 always
    /// </summary>
    [DataField]
    public float MapChance = 0.5f;
}

/// <summary>
/// Rules of the sector maps that do not belong to one terrain
/// </summary>
[Prototype("st14SectorSettings")]
public sealed partial class ST14SectorSettingsPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// Queens put into the queen places of a sector map at the start of a round
    /// </summary>
    [DataField]
    public int Queens = 2;

    /// <summary>
    /// The queen put into the queen places. Plain id: the hive may not be on this server
    /// </summary>
    [DataField]
    public string? Queen;

    /// <summary>
    /// How many of the tunnels between the caves of a new sector are there from the beginning, at least and at most. The
    /// others the hive digs during the battle
    /// </summary>
    [DataField]
    public int LeastTunnels = 1;

    [DataField]
    public int MostTunnels = 2;

    /// <summary>
    /// How many bugs of the hive dig at a tunnel, and how long into the battle they begin
    /// </summary>
    [DataField]
    public int TunnelWorkers = 2;

    [DataField]
    public TimeSpan TunnelDelay = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Mobs of this faction are the hive: the round goes on while one of them lives
    /// </summary>
    [DataField]
    public string HiveFaction = "Hive";

    /// <summary>
    /// No side loses before this much of the round has passed, so a round does not end before everyone has spawned
    /// </summary>
    [DataField]
    public TimeSpan GracePeriod = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How often the round checks whether one side is wiped out
    /// </summary>
    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a side must hold every resource point of a sector of the battle, with the enemy driven out of it, for
    /// the sector to be taken. A battle has no time limit otherwise: it lasts until one is taken
    /// </summary>
    [DataField]
    public TimeSpan HoldTime = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A side with fewer live fighters than this in a sector (all its z-levels) counts as driven out of it: a forgotten
    /// bug or two stragglers do not hold a sector
    /// </summary>
    [DataField]
    public int DrivenOutBelow = 3;

    /// <summary>
    /// Components of the things a saved sector does not keep. Corpses, ghosts and spent casings go anyway
    /// </summary>
    [DataField]
    public List<string> TrashComponents = new();

    /// <summary>
    /// Components of living mobs that cannot be written to a map file: they go from the mob when the sector is saved
    /// </summary>
    [DataField]
    public List<string> UnsaveableComponents = new();

    /// <summary>
    /// Tags of the decals a saved sector does not keep. Plain strings: blood decals may not be on this server
    /// </summary>
    [DataField]
    public List<string> TrashDecalTags = new();

    /// <summary>
    /// The z-levels every sector gets around its map (see ST14ZLayerSetPrototype), null for a flat sector
    /// </summary>
    [DataField]
    public ProtoId<Content.Shared._ST14.ZLevels.Layers.ST14ZLayerSetPrototype>? Layers;

    /// <summary>
    /// The parallax of every sector map and every z-level of it: what is seen where there is no floor. Plain id,
    /// parallaxes are client prototypes
    /// </summary>
    [DataField]
    public string Parallax = "ST14Sandstorm";
}
