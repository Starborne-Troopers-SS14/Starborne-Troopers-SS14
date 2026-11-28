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

    [ViewVariables]
    public List<EntityUid> Laid = new();

    /// <summary>
    /// How long the birth plays on the sprite (the "laying" state of the RSI); the larva comes into being at its end
    /// </summary>
    [DataField]
    public TimeSpan LayDuration = TimeSpan.FromSeconds(2.3);

    /// <summary>
    /// Where the larva lies in the last frame of the birth, from the queen's centre, in tiles
    /// </summary>
    [DataField]
    public Vector2 LarvaOffset = new(2.375f, -1.69f);

    /// <summary>
    /// When the birth now playing ends, if one is
    /// </summary>
    [DataField, AutoPausedField]
    public TimeSpan? LayingUntil;
}

[Serializable, NetSerializable]
public enum ST14HiveQueenVisuals : byte
{
    Laying,
}
