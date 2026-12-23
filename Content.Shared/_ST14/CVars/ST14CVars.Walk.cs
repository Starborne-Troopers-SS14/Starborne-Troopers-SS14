using Robust.Shared.Configuration;

namespace Content.Shared._ST14.CCVar;

public static partial class ST14CVars
{
    /// <summary>
    /// Whether people and bugs move their limbs and body, else they are plain sprites. Drawn by each client for itself
    /// </summary>
    public static readonly CVarDef<bool> WalkAnimation =
        CVarDef.Create("st14.walk_anim", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Degrees a leg swings forward and back from the hip on a walking step
    /// </summary>
    public static readonly CVarDef<float> WalkAnimLegsWalk =
        CVarDef.Create("st14.walk_anim_legs_walk", 28f, CVar.CLIENTONLY);

    /// <summary>
    /// Degrees a leg swings forward and back from the hip on a running step
    /// </summary>
    public static readonly CVarDef<float> WalkAnimLegsRun =
        CVarDef.Create("st14.walk_anim_legs_run", 34f, CVar.CLIENTONLY);

    /// <summary>
    /// Degrees the knee bends at most while the leg is carried forward on a walking step
    /// </summary>
    public static readonly CVarDef<float> WalkAnimKneeWalk =
        CVarDef.Create("st14.walk_anim_knee_walk", 55f, CVar.CLIENTONLY);

    /// <summary>
    /// Degrees the knee bends at most while the leg is carried forward on a running step
    /// </summary>
    public static readonly CVarDef<float> WalkAnimKneeRun =
        CVarDef.Create("st14.walk_anim_knee_run", 70f, CVar.CLIENTONLY);

    /// <summary>
    /// Degrees an empty arm swings forward and back from the shoulder when walking, seen from the side
    /// </summary>
    public static readonly CVarDef<float> WalkAnimArmsWalk =
        CVarDef.Create("st14.walk_anim_arms_walk", 16f, CVar.CLIENTONLY);

    /// <summary>
    /// Degrees an empty arm swings forward and back from the shoulder when running, seen from the side
    /// </summary>
    public static readonly CVarDef<float> WalkAnimArmsRun =
        CVarDef.Create("st14.walk_anim_arms_run", 26f, CVar.CLIENTONLY);

    /// <summary>
    /// Seen from the front or the back, how many pixels a foot rises on a walking step
    /// </summary>
    public static readonly CVarDef<float> WalkAnimLiftWalk =
        CVarDef.Create("st14.walk_anim_lift_walk", 1.5f, CVar.CLIENTONLY);

    /// <summary>
    /// Seen from the front or the back, how many pixels a foot rises on a running step
    /// </summary>
    public static readonly CVarDef<float> WalkAnimLiftRun =
        CVarDef.Create("st14.walk_anim_lift_run", 2f, CVar.CLIENTONLY);

    /// <summary>
    /// Steps per walked tile are taken from the footstep sounds, this scales them: 2 makes twice as many steps
    /// </summary>
    public static readonly CVarDef<float> WalkAnimCadence =
        CVarDef.Create("st14.walk_anim_cadence", 1f, CVar.CLIENTONLY);
}
