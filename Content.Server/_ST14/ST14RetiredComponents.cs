namespace Content.Server._ST14;

/// <summary>
/// Components ST14 removed that sector saves written before the removal may still carry.
/// Unlike <see cref="Entry.IgnoredComponents"/> they exist on neither side, so they live apart:
/// the vanilla list must only hold components the client still has.
/// </summary>
public static class ST14RetiredComponents
{
    public static readonly string[] List =
    {
        "ST14CallingMedic", // the medic marks over the wounded

        // the bunkers
        "ST14BunkerRoof",
        "ST14DugoutPart",
        "ST14RoofPlacer",
        "ST14BunkerUpgrade",
        "ST14BunkerTop",
        "ST14BunkerGarrison",
        "ST14BunkerGarrisonGun",
        "ST14BunkerBase",
        "ST14BunkerObservation",
        "ST14BunkerObserver",
        "ST14BunkerSlit",
        "ST14BunkerPassage",
        "ST14BunkerLadder",
        "ST14BunkerRamp",
        "ST14BigBug",

        // trenches, rot and maintenance
        "ST14TrenchDigger",
        "ST14TrenchBlueprint",
        "ST14TrenchRim",
        "ST14TrenchMod",
        "ST14ClimbUp",
        "ST14TrenchRot",
        "ST14Decay",
        "ST14MaintenanceProvider",

        "ST14SectorGate", // the passages between the sectors, any stretch of an edge leads over now
        "ST14Venomous", // the venom on the claws of the tigers, it comes from the acid of the spitters now
    };
}
