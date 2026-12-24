using Robust.Client.Graphics;
using Robust.Shared.Map;

namespace Content.Client._ST14.Movement;

/// <summary>
/// Client state of a walking person, added by <see cref="ST14WalkAnimationSystem"/> to every humanoid it draws
/// </summary>
[RegisterComponent]
public sealed partial class ST14WalkAnimationComponent : Component
{
    /// <summary>
    /// The walk shader of this person, shared by all of its layers
    /// </summary>
    [ViewVariables]
    public ShaderInstance? Shader;

    /// <summary>
    /// The shader of held items: they only rise and fall with the body
    /// </summary>
    [ViewVariables]
    public ShaderInstance? ItemShader;

    /// <summary>
    /// The shader of the arm copies: copies of the person's layers drawn on top of it that show only the swinging
    /// arms, so an arm lies over the chest of every layer, a vest included
    /// </summary>
    [ViewVariables]
    public ShaderInstance? ArmShader;

    /// <summary>
    /// Layers with a displacement map (the jumpsuit of a woman, for one) by their layer key. The map is a parameter
    /// of the shader, so each of them needs shaders of its own
    /// </summary>
    [ViewVariables]
    public readonly Dictionary<object, ST14WalkDisplacedLayer> Displaced = new();

    /// <summary>
    /// How many arm copies the sprite has now, under the layer keys <c>st14-walk-arm-N</c>
    /// </summary>
    [ViewVariables]
    public int ArmLayers;

    /// <summary>
    /// Whether some layers of the sprite have <see cref="Shader"/> now
    /// </summary>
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
    /// Steps taken, 0 to 2: a foot touches the ground at 0 and at 1
    /// </summary>
    [ViewVariables]
    public float Phase;

    /// <summary>
    /// 0 when standing, 1 when walking, eased in between so stopping does not snap
    /// </summary>
    [ViewVariables]
    public float Amount;

    /// <summary>
    /// Where in a breath the person is, 0 to 1. Everyone begins at another place, so a squad does not breathe as one
    /// </summary>
    [ViewVariables]
    public float Breath;

    /// <summary>
    /// How much of a breath is seen: 1 when standing for a while, 0 when walking, eased in between
    /// </summary>
    [ViewVariables]
    public float Calm;

    /// <summary>
    /// How much out of breath the person is after a run, 0 to 1
    /// </summary>
    [ViewVariables]
    public float Tired;

    [ViewVariables]
    public bool Sprinting;

    /// <summary>
    /// Last footstep progress of the local player, to notice a new step
    /// </summary>
    [ViewVariables]
    public float LastStepFraction;
}

/// <summary>
/// Walk shaders of one layer with a displacement map
/// </summary>
public sealed class ST14WalkDisplacedLayer(ShaderInstance shader, ShaderInstance armShader)
{
    public readonly ShaderInstance Shader = shader;
    public readonly ShaderInstance ArmShader = armShader;

    /// <summary>
    /// The layer only rises and falls with the body
    /// </summary>
    public bool Rigid;
}
