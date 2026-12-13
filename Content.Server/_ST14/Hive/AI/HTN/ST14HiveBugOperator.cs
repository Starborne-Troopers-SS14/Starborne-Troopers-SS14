using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._ST14.Hive.AI.HTN;

/// <summary>
/// Gives the bug a behaviour for as long as the fact it rests on holds. The mind of the hive carries it out, in turns
/// for the whole swarm, so a plan costs next to nothing
/// </summary>
public sealed partial class ST14HiveBugOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public ST14HiveBugBehaviour Behaviour;

    /// <summary>
    /// The fact the behaviour needs, none runs until a better plan comes
    /// </summary>
    [DataField]
    public ST14HiveBugFacts While;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        if (Bug(blackboard) is { } bug)
            bug.Behaviour = Behaviour;
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (Bug(blackboard) is not { } bug)
            return HTNOperatorStatus.Failed;

        if (While != ST14HiveBugFacts.None && (bug.Facts & While) == 0)
            return HTNOperatorStatus.Finished;

        bug.Behaviour = Behaviour;
        return HTNOperatorStatus.Continuing;
    }

    private ST14HiveBugMindComponent? Bug(NPCBlackboard blackboard)
    {
        return _entManager.GetComponentOrNull<ST14HiveBugMindComponent>(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}
