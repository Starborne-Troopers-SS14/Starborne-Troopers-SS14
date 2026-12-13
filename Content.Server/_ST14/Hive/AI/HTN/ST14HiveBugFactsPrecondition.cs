using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._ST14.Hive.AI.HTN;

/// <summary>
/// The bug has all of the given facts about itself, and none of the others given
/// </summary>
public sealed partial class ST14HiveBugFactsPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField]
    public List<ST14HiveBugFacts> All = new();

    [DataField]
    public List<ST14HiveBugFacts> None = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<ST14HiveBugMindComponent>(owner, out var bug))
            return false;

        foreach (var fact in All)
        {
            if ((bug.Facts & fact) == 0)
                return false;
        }

        foreach (var fact in None)
        {
            if ((bug.Facts & fact) != 0)
                return false;
        }

        return true;
    }
}
