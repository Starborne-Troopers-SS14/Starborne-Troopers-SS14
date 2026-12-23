using Robust.Shared.Prototypes;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// A bug that moves its legs and claws when it walks. Only the client does something with it
/// </summary>
[RegisterComponent]
public sealed partial class ST14BugWalkComponent : Component
{
    [DataField(required: true)]
    public ProtoId<ST14WalkRigPrototype> Rig;
}
