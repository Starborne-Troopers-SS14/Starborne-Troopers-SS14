using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Hive.AI;

/// <summary>
/// Everything the mind of the hive can be tuned with: how often it thinks, what it sees, how it spends biomass, how it
/// values its strategic actions, how its packs are made up and how a single bug picks a target.
/// The server runs on the prototype named by the cvar st14.hive_ai_mind
/// </summary>
[Prototype("st14HiveMind")]
public sealed partial class ST14HiveMindPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    #region Time slicing

    /// <summary>
    /// How often the hive weighs its strategic actions
    /// </summary>
    [DataField]
    public TimeSpan StrategyInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How often the packs are driven
    /// </summary>
    [DataField]
    public TimeSpan TacticsInterval = TimeSpan.FromSeconds(0.25);

    /// <summary>
    /// How often the hive looks around with the eyes of its bugs
    /// </summary>
    [DataField]
    public TimeSpan SenseInterval = TimeSpan.FromSeconds(0.25);

    /// <summary>
    /// How often buildings are looked for and the influence maps are drawn anew
    /// </summary>
    [DataField]
    public TimeSpan InfluenceInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How often one bug picks its target and its way again. Bugs take turns, they do not all think in one tick
    /// </summary>
    [DataField]
    public TimeSpan MicroInterval = TimeSpan.FromSeconds(0.1);

    /// <summary>
    /// The hive starts no new operation sooner than this after the last one: the window for a counterattack
    /// </summary>
    [DataField]
    public TimeSpan StrategyPause = TimeSpan.FromSeconds(25);

    /// <summary>
    /// Flow fields built in one tick at most, the rest wait for the next ticks
    /// </summary>
    [DataField]
    public int FieldsPerTick = 3;

    /// <summary>
    /// Known buildings that count as troopers dug in to the fullest, summed by the fortification of each
    /// </summary>
    [DataField]
    public float FullFortification = 8f;

    #endregion

    [DataField]
    public ST14HiveSenses Senses = new();

    [DataField]
    public ST14HiveEconomy Economy = new();

    /// <summary>
    /// From the first to the last. The hive moves on when the next phase lets it in and never goes back
    /// </summary>
    [DataField(required: true)]
    public List<ST14HivePhase> Phases = new();

    /// <summary>
    /// The operations the hive can choose between
    /// </summary>
    [DataField(required: true)]
    public List<ST14HiveActionData> Actions = new();

    /// <summary>
    /// Packs an operation can be made of, by name
    /// </summary>
    [DataField(required: true)]
    public Dictionary<string, ST14HivePackData> Packs = new();

    /// <summary>
    /// The castes the hive fights with
    /// </summary>
    [DataField(required: true)]
    public List<ST14HiveCasteData> Castes = new();

    /// <summary>
    /// Enemy buildings the hive knows the worth of. Checked in order, the first that fits counts
    /// </summary>
    [DataField]
    public List<ST14HiveStructureData> Structures = new();

    [DataField]
    public ST14HiveTactics Tactics = new();

    [DataField]
    public ST14HiveMicro Micro = new();

    [DataField]
    public ST14HiveTunnelData Tunnel = new();

    [DataField]
    public ST14HiveWarWeights War = new();
}

[DataDefinition]
public sealed partial class ST14HiveSenses
{
    /// <summary>
    /// Tiles in one side of a cell of the influence maps
    /// </summary>
    [DataField]
    public int CellSize = 4;

    /// <summary>
    /// How far a bug sees, unless something opaque is in the way
    /// </summary>
    [DataField]
    public float SightRange = 13f;

    /// <summary>
    /// How far a bug feels the steps of whoever moves, through walls and on the levels above and below
    /// </summary>
    [DataField]
    public float VibrationRange = 7f;

    /// <summary>
    /// Slower than this nobody is felt
    /// </summary>
    [DataField]
    public float VibrationSpeed = 1.5f;

    /// <summary>
    /// How long the hive remembers a trooper it no longer sees
    /// </summary>
    [DataField]
    public TimeSpan ContactMemory = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Troopers closer to each other than this are one squad
    /// </summary>
    [DataField]
    public float SquadRange = 8f;

    /// <summary>
    /// A squad this big that comes into sight stirs the packs at once
    /// </summary>
    [DataField]
    public int SquadSize = 3;

    /// <summary>
    /// A living brain bug, or <see cref="RumoursAlways"/>, gives away squads this big anywhere on the map, roughly
    /// </summary>
    [DataField]
    public int RumourSquad = 5;

    [DataField]
    public TimeSpan RumourInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How far off the place of a rumour may be, in tiles
    /// </summary>
    [DataField]
    public float RumourError = 10f;

    /// <summary>
    /// High difficulty: the hive hears of big squads without a brain bug
    /// </summary>
    [DataField]
    public bool RumoursAlways;

    /// <summary>
    /// How far the guns of a trooper weigh on the influence map
    /// </summary>
    [DataField]
    public float FirepowerRange = 12f;

    [DataField]
    public float TrooperFirepower = 1f;

    /// <summary>
    /// Jobs whose owners count as medics
    /// </summary>
    [DataField]
    public HashSet<string> MedicJobs = new();
}

[DataDefinition]
public sealed partial class ST14HiveEconomy
{
    /// <summary>
    /// Biomass the hive starts a battle with
    /// </summary>
    [DataField]
    public float StartBiomass = 40;

    /// <summary>
    /// Biomass a minute from every living queen
    /// </summary>
    [DataField]
    public float QueenIncome = 12;

    /// <summary>
    /// Biomass a minute from every nest on a resource point
    /// </summary>
    [DataField]
    public float NestIncome = 10;

    /// <summary>
    /// Biomass the hive gets for every bite a larva takes out of a corpse
    /// </summary>
    [DataField]
    public float BiteBiomass = 1;

    /// <summary>
    /// What laying one larva costs the basic budget
    /// </summary>
    [DataField]
    public float LarvaCost = 2;

    /// <summary>
    /// What one unit of growth of a larva costs the basic budget, when the hive feeds it instead of a corpse
    /// </summary>
    [DataField]
    public float FeedCost = 1;

    [DataField]
    public TimeSpan FeedInterval = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Health a wounded elite bug gets back near a queen for the same price and in the same time
    /// </summary>
    [DataField]
    public float HealPerFeed = 15f;

    /// <summary>
    /// The hive feeds only the larvae this close to a queen
    /// </summary>
    [DataField]
    public float FeedRange = 14f;

    /// <summary>
    /// A queen lays no sooner than this after the last larva
    /// </summary>
    [DataField]
    public TimeSpan LayPause = TimeSpan.FromSeconds(12);

    /// <summary>
    /// Elite biomass for one missing evolution point of a bug picked to become elite
    /// </summary>
    [DataField]
    public float PointPrice = 0.12f;

    /// <summary>
    /// Expansion biomass for one hive point, which opens the tiers when no brains come in
    /// </summary>
    [DataField]
    public float HivePointPrice = 0.5f;

    /// <summary>
    /// Bugs the hive wants: this many, and so many more for every trooper in the round, within the limits
    /// </summary>
    [DataField]
    public int BasePopulation = 8;

    [DataField]
    public float PopulationPerTrooper = 2f;

    [DataField]
    public int MinPopulation = 10;

    [DataField]
    public int MaxPopulation = 120;

    /// <summary>
    /// Part of the wanted population that stands ready at the start of a battle
    /// </summary>
    [DataField]
    public float StartPopulation = 0.6f;

    /// <summary>
    /// The bug the battle starts with
    /// </summary>
    [DataField]
    public EntProtoId StartBug = "ST14MobBugWarrior";

    [DataField]
    public EntProtoId? BrainBug = "ST14MobBrainBug";

    /// <summary>
    /// Queens the sector the hive starts a battle in has at least: without one there is no hive to fight
    /// </summary>
    [DataField]
    public int MinQueens = 1;

    /// <summary>
    /// No more than this part of the swarm is elite
    /// </summary>
    [DataField]
    public float MaxEliteShare = 0.35f;
}

/// <summary>
/// The three purses of the hive. Income is split between them, so cheap larvae never eat up what is being saved
/// </summary>
public enum ST14HiveBudget : byte
{
    Basic,
    Elite,
    Expansion,
}

[DataDefinition]
public sealed partial class ST14HivePhase
{
    [DataField(required: true)]
    public string Id = string.Empty;

    /// <summary>
    /// The battle has to last this long for the phase to begin
    /// </summary>
    [DataField]
    public TimeSpan MinTime;

    /// <summary>
    /// The phase begins without waiting for its time when the troopers press this hard, 0 to 1
    /// </summary>
    [DataField]
    public float Aggression = 1.1f;

    /// <summary>
    /// Part of the wanted population the hive needs to enter the phase
    /// </summary>
    [DataField]
    public float MinPopulation;

    /// <summary>
    /// Biomass the hive has to have gathered over the whole battle
    /// </summary>
    [DataField]
    public float MinGathered;

    /// <summary>
    /// How income is split between the purses
    /// </summary>
    [DataField]
    public Dictionary<ST14HiveBudget, float> Budget = new();

    /// <summary>
    /// Multipliers of the actions in this phase, one for those not named
    /// </summary>
    [DataField]
    public Dictionary<string, float> ActionWeights = new();

    /// <summary>
    /// Operations at the same time
    /// </summary>
    [DataField]
    public int MaxOperations = 1;

    /// <summary>
    /// Part of the swarm that never leaves the hive
    /// </summary>
    [DataField]
    public float GuardShare = 0.2f;
}

/// <summary>
/// What an operation is after
/// </summary>
public enum ST14HiveObjective : byte
{
    /// <summary>
    /// A resource point the hive does not hold
    /// </summary>
    Point,

    /// <summary>
    /// Troopers the hive knows of
    /// </summary>
    Troopers,

    /// <summary>
    /// The strongest known fortification
    /// </summary>
    Fortification,

    /// <summary>
    /// The queens and nests of the hive itself
    /// </summary>
    Hive,
}

/// <summary>
/// What the hive knows, as numbers from 0 to 1 the actions are weighed by
/// </summary>
public enum ST14HiveInput : byte
{
    /// <summary>
    /// Free bugs against the wanted population
    /// </summary>
    Strength,

    /// <summary>
    /// The elite among the free bugs
    /// </summary>
    Elite,

    /// <summary>
    /// Firepower of the known turrets, bunkers and fences
    /// </summary>
    Fortification,

    /// <summary>
    /// Known vehicles
    /// </summary>
    Vehicles,

    /// <summary>
    /// Known troopers against the bugs
    /// </summary>
    Enemies,

    /// <summary>
    /// How hard the hive is being hit right now
    /// </summary>
    HiveThreat,

    /// <summary>
    /// Bugs lost and damage taken lately
    /// </summary>
    Aggression,

    /// <summary>
    /// Part of the resource points the hive does not hold
    /// </summary>
    OpenPoints,

    /// <summary>
    /// How thinly the weakest side of the target is covered
    /// </summary>
    Breach,

    /// <summary>
    /// Biomass of the expansion purse against the price of a tunnel
    /// </summary>
    Expansion,

    /// <summary>
    /// Time since the last operation
    /// </summary>
    Patience,
}

/// <summary>
/// One reason for or against an action: the input between from and to becomes 0 to 1, bent by the power.
/// From bigger than to turns it round
/// </summary>
[DataDefinition]
public sealed partial class ST14HiveConsideration
{
    [DataField(required: true)]
    public ST14HiveInput Input;

    [DataField]
    public float From;

    [DataField]
    public float To = 1f;

    [DataField]
    public float Power = 1f;

    /// <summary>
    /// What the score is multiplied by when the reason does not hold at all. Zero forbids the action
    /// </summary>
    [DataField]
    public float Floor;

    public float Score(float value)
    {
        var t = MathF.Abs(To - From) < 0.0001f ? (value >= To ? 1f : 0f) : Math.Clamp((value - From) / (To - From), 0f, 1f);
        return Floor + (1f - Floor) * MathF.Pow(t, Power);
    }
}

[DataDefinition]
public sealed partial class ST14HiveActionData
{
    [DataField(required: true)]
    public string Id = string.Empty;

    [DataField(required: true)]
    public ST14HiveObjective Objective;

    [DataField]
    public float Weight = 1f;

    /// <summary>
    /// Below this the hive rather waits
    /// </summary>
    [DataField]
    public float Threshold = 0.15f;

    [DataField]
    public List<ST14HiveConsideration> Considerations = new();

    /// <summary>
    /// The packs sent together. A pack that cannot be filled is left out, but the first one has to be there
    /// </summary>
    [DataField(required: true)]
    public List<string> Packs = new();

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(40);

    /// <summary>
    /// The packs come up out of a tunnel near the target
    /// </summary>
    [DataField]
    public bool Tunnel;

    /// <summary>
    /// Not bound by <see cref="ST14HiveMindPrototype.StrategyPause"/> and the limit of operations
    /// </summary>
    [DataField]
    public bool Urgent;
}

public enum ST14HiveRole : byte
{
    /// <summary>
    /// The line of the swarm
    /// </summary>
    Swarm,

    /// <summary>
    /// Fast, goes for the weak and the wounded from the side
    /// </summary>
    Hunter,

    /// <summary>
    /// Breaks walls and bunkers
    /// </summary>
    Siege,

    /// <summary>
    /// Shoots from behind the swarm
    /// </summary>
    Ranged,

    /// <summary>
    /// Digs under the lines
    /// </summary>
    Burrower,

    /// <summary>
    /// Eats and grows, does not fight
    /// </summary>
    Larva,

    /// <summary>
    /// Stays in the hive
    /// </summary>
    Brain,
}

public enum ST14HiveStance : byte
{
    /// <summary>
    /// Straight at the target
    /// </summary>
    Vanguard,

    /// <summary>
    /// Round the guns, strikes when the vanguard is engaged
    /// </summary>
    Flank,

    /// <summary>
    /// Keeps behind the vanguard
    /// </summary>
    Support,

    /// <summary>
    /// Stays where it is and strikes whoever comes
    /// </summary>
    Guard,
}

[DataDefinition]
public sealed partial class ST14HivePackData
{
    [DataField]
    public ST14HiveStance Stance;

    /// <summary>
    /// Roles taken into the pack, the first preferred
    /// </summary>
    [DataField(required: true)]
    public List<ST14HiveRole> Roles = new();

    [DataField]
    public int Min = 3;

    [DataField]
    public int Max = 12;

    /// <summary>
    /// Part of the free bugs of the fitting roles the pack takes at most
    /// </summary>
    [DataField]
    public float Share = 1f;

    /// <summary>
    /// How much longer a way the pack takes to stay out of fire: cost of a tile under the guns of one trooper
    /// </summary>
    [DataField]
    public float Caution = 0.5f;

    /// <summary>
    /// The pack sets off with this part of it gathered
    /// </summary>
    [DataField]
    public float GatherShare = 0.8f;

    /// <summary>
    /// Or after this long with whoever came
    /// </summary>
    [DataField]
    public TimeSpan GatherTime = TimeSpan.FromSeconds(25);
}

[DataDefinition]
public sealed partial class ST14HiveCasteData
{
    [DataField(required: true)]
    public ProtoId<ST14HiveCastePrototype> Caste;

    [DataField(required: true)]
    public ST14HiveRole Role;

    /// <summary>
    /// Bought with elite biomass
    /// </summary>
    [DataField]
    public bool Elite;

    /// <summary>
    /// Elite biomass for raising one
    /// </summary>
    [DataField]
    public float Cost;

    /// <summary>
    /// How much the bug weighs against a trooper
    /// </summary>
    [DataField]
    public float Power = 1f;

    /// <summary>
    /// With less health than this the bug pulls back to the hive. Zero: it fights until it drops
    /// </summary>
    [DataField]
    public float RetreatBelow;

    /// <summary>
    /// Wanted more when the troopers dig in, by how much at the fullest
    /// </summary>
    [DataField]
    public float AgainstFortification;

    [DataField]
    public float AgainstVehicles;

    [DataField]
    public float AgainstTroopers = 1f;

    /// <summary>
    /// Keeps this far from its target, for castes that shoot
    /// </summary>
    [DataField]
    public float StandOff;
}

public enum ST14HiveStructureKind : byte
{
    Turret,
    Fence,
    Wall,
    Vehicle,
    Other,
}

[DataDefinition]
public sealed partial class ST14HiveStructureData
{
    [DataField(required: true)]
    public ST14HiveStructureKind Kind;

    /// <summary>
    /// The component such a building has. Components unknown to this server are skipped
    /// </summary>
    [DataField(required: true)]
    public string Component = string.Empty;

    [DataField]
    public EntityWhitelist? Whitelist;

    /// <summary>
    /// Troopers its guns are worth
    /// </summary>
    [DataField]
    public float Firepower;

    [DataField]
    public float Range = 8f;

    /// <summary>
    /// How much it adds to the fortification of the sector
    /// </summary>
    [DataField]
    public float Fortification = 0.5f;

    /// <summary>
    /// Bugs tear it down when they come by
    /// </summary>
    [DataField]
    public bool Target = true;
}

[DataDefinition]
public sealed partial class ST14HiveTactics
{
    /// <summary>
    /// A pack this close to its target attacks
    /// </summary>
    [DataField]
    public float AssaultRange = 14f;

    /// <summary>
    /// Bugs this close to the place of gathering count as gathered
    /// </summary>
    [DataField]
    public float GatherRange = 7f;

    /// <summary>
    /// With no enemy near for this long the assault is over and the pack looks for the next target
    /// </summary>
    [DataField]
    public TimeSpan AssaultPatience = TimeSpan.FromSeconds(12);

    /// <summary>
    /// A flanking pack waits for the vanguard no longer than this
    /// </summary>
    [DataField]
    public TimeSpan FlankPatience = TimeSpan.FromSeconds(40);

    /// <summary>
    /// How far from the target a flanking pack lies in wait
    /// </summary>
    [DataField]
    public float FlankDistance = 20f;

    /// <summary>
    /// How far behind the vanguard the support keeps
    /// </summary>
    [DataField]
    public float SupportDistance = 7f;

    /// <summary>
    /// A scattered pack looks for new targets within this range
    /// </summary>
    [DataField]
    public float ScatterRange = 60f;

    [DataField]
    public TimeSpan ScatterTime = TimeSpan.FromSeconds(8);

    /// <summary>
    /// A pack that has not reached its target in this time gives up
    /// </summary>
    [DataField]
    public TimeSpan AdvanceTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Packs and free bugs this close to a hurt queen or nest come to its help
    /// </summary>
    [DataField]
    public float DefenceRange = 70f;

    /// <summary>
    /// A squad that comes into sight this close to a pack on the move is attacked at once
    /// </summary>
    [DataField]
    public float InterceptRange = 24f;

    /// <summary>
    /// How long the fight for the hive goes on after the last blow
    /// </summary>
    [DataField]
    public TimeSpan DefenceTime = TimeSpan.FromSeconds(20);
}

[DataDefinition]
public sealed partial class ST14HiveMicro
{
    /// <summary>
    /// A bug goes for enemies within this range of it
    /// </summary>
    [DataField]
    public float AggroRange = 13f;

    /// <summary>
    /// Points lost per tile to the target
    /// </summary>
    [DataField]
    public float DistanceWeight = 1f;

    /// <summary>
    /// Points for a trooper with nobody of their own near
    /// </summary>
    [DataField]
    public float LoneWeight = 4f;

    [DataField]
    public float LoneRange = 6f;

    [DataField]
    public float MedicWeight = 3f;

    /// <summary>
    /// Points for a target that holds a gun
    /// </summary>
    [DataField]
    public float ArmedWeight = 1.5f;

    /// <summary>
    /// Points for whoever hurt this bug last
    /// </summary>
    [DataField]
    public float AttackerWeight = 3f;

    /// <summary>
    /// Points for a target as it loses its health, multiplied by the part lost
    /// </summary>
    [DataField]
    public float WoundedWeight = 3f;

    /// <summary>
    /// Points for a trooper who is down already
    /// </summary>
    [DataField]
    public float DownedWeight = -6f;

    /// <summary>
    /// Points for keeping to the target the bug has
    /// </summary>
    [DataField]
    public float StickyWeight = 2f;

    /// <summary>
    /// More bugs than this on one target push the others to look elsewhere
    /// </summary>
    [DataField]
    public int CrowdSize = 4;

    [DataField]
    public float CrowdWeight = -2f;

    /// <summary>
    /// Points for a building against a trooper at the same distance, by role
    /// </summary>
    [DataField]
    public Dictionary<ST14HiveRole, float> StructureWeight = new();

    /// <summary>
    /// Bugs closer than this push each other apart
    /// </summary>
    [DataField]
    public float SeparationRange = 1.7f;

    [DataField]
    public float SeparationWeight = 0.9f;

    /// <summary>
    /// How far the walls push a bug away, in tiles
    /// </summary>
    [DataField]
    public float WallRange = 1.1f;

    [DataField]
    public float WallWeight = 0.45f;

    /// <summary>
    /// A bug that wanted to walk and moved less than this in <see cref="StuckTime"/> is stuck
    /// </summary>
    [DataField]
    public float StuckDistance = 0.5f;

    [DataField]
    public TimeSpan StuckTime = TimeSpan.FromSeconds(1.2);

    [DataField]
    public TimeSpan SidestepTime = TimeSpan.FromSeconds(0.6);

    /// <summary>
    /// A larva goes for a corpse within this range
    /// </summary>
    [DataField]
    public float CorpseRange = 40f;

    /// <summary>
    /// Bugs of one swarm that carry troopers to the brain bug at the same time
    /// </summary>
    [DataField]
    public int MaxCarriers = 2;

    /// <summary>
    /// How bugs use their actions. Checked in order
    /// </summary>
    [DataField]
    public List<ST14HiveAbilityData> Abilities = new();
}

/// <summary>
/// When a bug presses one of its actions. Works for any action a caste has, the conditions all have to hold
/// </summary>
[DataDefinition]
public sealed partial class ST14HiveAbilityData
{
    [DataField(required: true)]
    public EntProtoId Action;

    [DataField]
    public float MinRange;

    [DataField]
    public float MaxRange = 8f;

    /// <summary>
    /// Troopers within <see cref="ClusterRange"/> of the target, itself included
    /// </summary>
    [DataField]
    public int MinCluster = 1;

    [DataField]
    public float ClusterRange = 4f;

    /// <summary>
    /// Count the troopers round the bug instead of the target
    /// </summary>
    [DataField]
    public bool ClusterAroundSelf;

    /// <summary>
    /// The bug has less than this part of its health
    /// </summary>
    [DataField]
    public float SelfHealthBelow = 1.1f;

    /// <summary>
    /// The target has less than this part of its health, or is down
    /// </summary>
    [DataField]
    public float TargetHealthBelow = 1.1f;

    /// <summary>
    /// The bug was hurt within the last two seconds
    /// </summary>
    [DataField]
    public bool UnderFire;

    /// <summary>
    /// Other bugs within four tiles
    /// </summary>
    [DataField]
    public int MinAllies;

    /// <summary>
    /// Nothing opaque or solid between the bug and the target. Rocks let an aimed shot through, so this is asked for
    /// every leap and every shot
    /// </summary>
    [DataField]
    public bool ClearLine = true;

    /// <summary>
    /// Only with a living brain bug on the same map to carry the victim to, and not too many carriers already
    /// </summary>
    [DataField]
    public bool NeedsBrain;

    /// <summary>
    /// The bug waits at least this long before it tries again, on top of the cooldown of the action
    /// </summary>
    [DataField]
    public TimeSpan Pause = TimeSpan.FromSeconds(1);
}

[DataDefinition]
public sealed partial class ST14HiveTunnelData
{
    /// <summary>
    /// Expansion biomass for a tunnel
    /// </summary>
    [DataField]
    public float Cost = 30;

    [DataField]
    public EntProtoId Entity = "ST14HiveTunnel";

    /// <summary>
    /// The ground shakes this long before the tunnel opens: troopers near it have time to get ready
    /// </summary>
    [DataField]
    public TimeSpan DigTime = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long it stays open
    /// </summary>
    [DataField]
    public TimeSpan Lifetime = TimeSpan.FromSeconds(90);

    /// <summary>
    /// One bug goes through in this time
    /// </summary>
    [DataField]
    public TimeSpan PassTime = TimeSpan.FromSeconds(0.7);

    /// <summary>
    /// How close to the target the tunnel comes up, and how far
    /// </summary>
    [DataField]
    public float MinDistance = 12f;

    [DataField]
    public float MaxDistance = 30f;

    /// <summary>
    /// The tunnel comes up only where the known guns weigh less than this
    /// </summary>
    [DataField]
    public float MaxFirepower = 0.6f;
}

/// <summary>
/// How the hive picks the sector to strike at on the galaxy map when the turn is its own
/// </summary>
[DataDefinition]
public sealed partial class ST14HiveWarWeights
{
    /// <summary>
    /// For every neighbour of the sector the hive holds
    /// </summary>
    [DataField]
    public float HiveNeighbour = 1f;

    /// <summary>
    /// For every neighbour the Federation holds
    /// </summary>
    [DataField]
    public float TrooperNeighbour = -0.4f;

    [DataField]
    public float Base = 1.5f;

    /// <summary>
    /// For a sector the hive has to land in with no ground of its own beside it
    /// </summary>
    [DataField]
    public float NoStaging = -5f;

    /// <summary>
    /// For the share of troopers among the dead of the sector
    /// </summary>
    [DataField]
    public float Bloodshed = 1f;

    /// <summary>
    /// Up to this much at random, so the hive does not strike the same way every war
    /// </summary>
    [DataField]
    public float Whim = 0.5f;
}

[Serializable, NetSerializable]
public enum ST14HiveTunnelVisuals : byte
{
    Open,
}
