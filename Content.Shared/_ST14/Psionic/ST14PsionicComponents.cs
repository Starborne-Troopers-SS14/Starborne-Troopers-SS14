using System.Numerics;
using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._ST14.Psionic;

/// <summary>
/// A psionic of the Federation. Calls up a phantom trooper the bugs take for a real one and feels a bug rush at it
/// from where it does not look. The powers cost psi points, see ST14PsionicComponent.Points
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ST14PsionicComponent : Component
{
    [DataField]
    public EntProtoId PhantomAction = "ST14ActionPsiPhantom";

    [DataField, AutoNetworkedField]
    public EntityUid? PhantomActionEntity;

    [DataField]
    public EntProtoId Phantom = "ST14PsiPhantom";

    /// <summary>
    /// The phantom of this psionic now standing, a new one takes its place
    /// </summary>
    [ViewVariables]
    public EntityUid? CurrentPhantom;

    /// <summary>
    /// Farthest point a phantom is called up at, in tiles; the psionic has to see the place
    /// </summary>
    [DataField]
    public float PhantomRange = 12f;

    /// <summary>
    /// Bugs closer than this are felt when the hive sends them at the psionic
    /// </summary>
    [DataField]
    public float PremonitionRange = 11f;

    /// <summary>
    /// A bug the psionic looks at within this angle from where it faces, and sees, is no surprise and is not felt
    /// </summary>
    [DataField]
    public float PremonitionSeenAngle = 70f;

    /// <summary>
    /// The same bug is felt again    /// <summary>
    /// The same bug is felt again only after this
    /// </summary>
    [DataField]
    public TimeSpan PremonitionRepeat = TimeSpan.FromSeconds(6);

    [ViewVariables]
    public readonly Dictionary<EntityUid, TimeSpan> Felt = new();

    [DataField]
    public SoundSpecifier? PhantomSound;

    /// <summary>
    /// What the psionic hears when it feels a danger, played only to it
    /// </summary>
    [DataField]
    public SoundSpecifier? PremonitionSound;
}

/// <summary>
/// A phantom trooper: the hive sees it, hears it and sends bugs at it, the troopers see a shimmering copy of the
/// psionic. Nothing hits it but claws, and a few of them break it
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ST14PsiPhantomComponent : Component
{
    /// <summary>
    /// The psionic it copies
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Source;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField]
    public TimeSpan End;

    [DataField]
    public TimeSpan Lifetime = TimeSpan.FromSeconds(20);

    [DataField]
    public int Hits = 3;

    [ViewVariables]
    public TimeSpan NextTurn;

    [DataField]
    public EntProtoId? BreakEffect;

    [DataField]
    public SoundSpecifier? BreakSound;
}

public sealed partial class ST14PsiPhantomActionEvent : WorldTargetActionEvent;

/// <summary>
/// The psionic feels a danger: a bug rushing at it
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14PremonitionEvent(Vector2 direction) : EntityEventArgs
{
    /// <summary>
    /// World direction from the psionic to the danger, not normalised
    /// </summary>
    public readonly Vector2 Direction = direction;
}
