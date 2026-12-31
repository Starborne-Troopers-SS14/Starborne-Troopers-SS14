using System.Numerics;
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Hive;

public sealed partial class ST14HiveEvolveActionEvent : InstantActionEvent;

public sealed partial class ST14EatCorpseActionEvent : EntityTargetActionEvent;

public sealed partial class ST14BrainSuckActionEvent : EntityTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class ST14EatCorpseDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class ST14BrainSuckDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public enum ST14BrainBugVisuals : byte
{
    Sucking,
}

public sealed partial class ST14BugGrabActionEvent : WorldTargetActionEvent;

public sealed partial class ST14BugBarricadeActionEvent : InstantActionEvent;

public sealed partial class ST14BugExecuteActionEvent : WorldTargetActionEvent;

public sealed partial class ST14LarvaRideActionEvent : WorldTargetActionEvent;

public sealed partial class ST14ThrowRiderActionEvent : WorldTargetActionEvent;

public sealed partial class ST14BrainStuporActionEvent : WorldTargetActionEvent;

public sealed partial class ST14BrainScreamActionEvent : InstantActionEvent;

public sealed partial class ST14AcidLobActionEvent : WorldTargetActionEvent;

public sealed partial class ST14CrushSpitActionEvent : WorldTargetActionEvent;

public sealed partial class ST14AcidBreathActionEvent : WorldTargetActionEvent;

public sealed partial class ST14ShardRainActionEvent : WorldTargetActionEvent;

public sealed partial class ST14ShardBurstActionEvent : InstantActionEvent;

public sealed partial class ST14GroundSpikesActionEvent : WorldTargetActionEvent;

/// <summary>
/// The button of the plain shot of a bug
/// </summary>
public sealed partial class ST14BugShotActionEvent : InstantActionEvent;

/// <summary>
/// How the player has bent the way of the spikes, sent right before they strike the ground
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14BendSpikesEvent(float bend) : EntityEventArgs
{
    public readonly float Bend = bend;
}

/// <summary>
/// The spitter has gathered its glob and throws it
/// </summary>
[Serializable, NetSerializable]
public sealed partial class ST14AcidLobDoAfterEvent : DoAfterEvent
{
    /// <summary>
    /// The place its player pointed at
    /// </summary>
    [DataField]
    public Vector2 Point;

    private ST14AcidLobDoAfterEvent()
    {
    }

    public ST14AcidLobDoAfterEvent(Vector2 point)
    {
        Point = point;
    }

    public override DoAfterEvent Clone()
    {
        return this;
    }
}

/// <summary>
/// Blood trails of the wounded troopers, sent only to the bugs that can smell them
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14BloodScentEvent(List<ST14BloodTrail> trails) : EntityEventArgs
{
    public readonly List<ST14BloodTrail> Trails = trails;
}

/// <summary>
/// Trail of one trooper: points on the map from the oldest to the newest and how many seconds ago each was left
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14BloodTrail
{
    public NetEntity Trooper;
    public MapId Map;
    public List<Vector2> Points = new();
    public List<float> Ages = new();
}
