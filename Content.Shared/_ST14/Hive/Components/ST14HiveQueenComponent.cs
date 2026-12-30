using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Hive.Components;

/// <summary>
/// A queen of the hive. It does nothing but lay larvae for ghosts to take
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class ST14HiveQueenComponent : Component
{
    [DataField]
    public TimeSpan LayInterval = TimeSpan.FromMinutes(4);

    [DataField, AutoPausedField]
    public TimeSpan NextLay;

    /// <summary>
    /// The queen stops laying while this many of her larvae are still waiting for a player
    /// </summary>
    [DataField]
    public int MaxWaitingLarvae = 3;

    [DataField]
    public EntProtoId Larva = "ST14MobBugLarva";

    [DataField]
    public SoundSpecifier? LaySound = new SoundPathSpecifier("/Audio/_ST14/Mobs/Bugs/larva_laid.ogg");

    /// <summary>
    /// How long after the birth began the sound plays: when the tail opens and the larva comes out
    /// </summary>
    [DataField]
    public TimeSpan LaySoundDelay = TimeSpan.FromSeconds(1.55);

    /// <summary>
    /// When the sound of the birth now playing comes, null when it has
    /// </summary>
    [DataField, AutoPausedField]
    public TimeSpan? NextLaySound;

    [ViewVariables]
    public List<EntityUid> Laid = new();

    /// <summary>
    /// How long the birth plays on the sprite, see her rig in walk_rigs.yml; the larva comes into being at its end
    /// </summary>
    [DataField]
    public TimeSpan LayDuration = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Where the larva lies at the end of the birth, from the queen's centre, in tiles
    /// </summary>
    [DataField]
    public Vector2 LarvaOffset = new(2.3125f, -1.6875f);

    /// <summary>
    /// When the birth now playing ends, if one is
    /// </summary>
    [DataField, AutoPausedField]
    public TimeSpan? LayingUntil;

    /// <summary>
    /// Played when she gets hurt, at most once per <see cref="PainCooldown"/>
    /// </summary>
    [DataField]
    public SoundSpecifier? PainSound;

    [DataField]
    public TimeSpan PainCooldown = TimeSpan.FromSeconds(2);

    [ViewVariables]
    public TimeSpan NextPain;

    /// <summary>
    /// Her last cry
    /// </summary>
    [DataField]
    public SoundSpecifier? DeathSound;
}

[Serializable, NetSerializable]
public enum ST14HiveQueenVisuals : byte
{
    Laying,
}
