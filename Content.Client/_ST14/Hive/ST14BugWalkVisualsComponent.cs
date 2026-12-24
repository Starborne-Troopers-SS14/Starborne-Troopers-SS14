using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;

namespace Content.Client._ST14.Hive;

/// <summary>
/// Client state of a walking bug, added by <see cref="ST14BugWalkSystem"/>
/// </summary>
[RegisterComponent]
public sealed partial class ST14BugWalkVisualsComponent : Component
{
    /// <summary>
    /// The shader of the body
    /// </summary>
    [ViewVariables]
    public ShaderInstance? Shader;

    /// <summary>
    /// The shader of the wounds drawn over the body
    /// </summary>
    [ViewVariables]
    public ShaderInstance? OverlayShader;

    /// <summary>
    /// The shader of the layer with the proboscis out, only for the bugs that have one
    /// </summary>
    [ViewVariables]
    public ShaderInstance? TubeShader;

    [ViewVariables]
    public bool Applied;

    [ViewVariables]
    public EntityCoordinates? LastPosition;

    /// <summary>
    /// Tiles per second, smoothed over a few frames
    /// </summary>
    [ViewVariables]
    public float Speed;

    /// <summary>
    /// 0 when walking, 1 when running, eased in between
    /// </summary>
    [ViewVariables]
    public float Run;

    /// <summary>
    /// The bug goes with its back first, so the legs go round the other way
    /// </summary>
    [ViewVariables]
    public bool Backwards;

    /// <summary>
    /// Where in their round the legs are, 0 to 1: a pair of feet comes down at 0 and the other one at 0.5
    /// </summary>
    [ViewVariables]
    public float Cycle;

    /// <summary>
    /// 0 when standing, 1 when walking, eased in between so stopping does not snap
    /// </summary>
    [ViewVariables]
    public float Amount;

    /// <summary>
    /// Where in the round of its standing pose the bug is, 0 to 1. Every bug begins at another place, so a crowd does not
    /// breathe as one
    /// </summary>
    [ViewVariables]
    public float Rest;

    /// <summary>
    /// 1 when the bug has calmed down after a walk, 0 while it goes, eased in between
    /// </summary>
    [ViewVariables]
    public float Calm;

    /// <summary>
    /// Seconds since the queen began to lay a larva, null when she does not
    /// </summary>
    [ViewVariables]
    public float? Birth;

    /// <summary>
    /// Tiles the top of a soft body is away from its place because it did not keep up, in the world
    /// </summary>
    [ViewVariables]
    public Vector2 Slosh;

    /// <summary>
    /// How fast the top of a soft body goes itself, tiles per second in the world
    /// </summary>
    [ViewVariables]
    public Vector2 SloshSpeed;

    /// <summary>
    /// How much each part goes with the flesh, given to the shader
    /// </summary>
    public readonly float[] Soft = new float[ST14BugWalkSystem.Parts];

    /// <summary>
    /// The pose given to the shader, three vectors for each part, kept so it is not made anew every frame
    /// </summary>
    public readonly Vector2[] Pose = new Vector2[ST14BugWalkSystem.Parts * 3];

    /// <summary>
    /// How the shader draws each part, one of the kinds of <see cref="ST14BugWalkSystem"/>
    /// </summary>
    public readonly float[] Kind = new float[ST14BugWalkSystem.Parts];

    /// <summary>
    /// The swells given to the shader, two vectors for each: the place, then the radius and the strength
    /// </summary>
    public readonly Vector2[] Swells = new Vector2[ST14BugWalkSystem.Swells * 2];

    /// <summary>
    /// The turn, pivot and place of each swaying part this frame, for the parts that hang on it
    /// </summary>
    public readonly (float Angle, Vector2 Pivot, Vector2 Place)[] Turns =
        new (float, Vector2, Vector2)[ST14BugWalkSystem.Parts + 1];

    /// <summary>
    /// Whether the layer is now drawn by the walk shader
    /// </summary>
    public bool IsWalkLayer(SpriteComponent.Layer layer)
    {
        return Applied && layer.Shader is { } shader && (shader == Shader || shader == OverlayShader || shader == TubeShader);
    }
}
