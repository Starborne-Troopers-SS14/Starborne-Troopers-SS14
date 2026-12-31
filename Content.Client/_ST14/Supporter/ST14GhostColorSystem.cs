using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Supporter;

/// <summary>
/// Paints ghosts in the colours their supporters picked, the same in the game and on the support screen. A ghost is thin and
/// a dark colour cannot be seen on it, so a coloured one gets a shader that makes up for that, see ghost.swsl
/// </summary>
public sealed partial class ST14GhostColorSystem : EntitySystem
{
    private static readonly ProtoId<ShaderPrototype> ColoredShader = "ST14Ghost";

    [Dependency] private SpriteSystem _sprite = default!;

    /// <summary>
    /// White is the plain ghost
    /// </summary>
    public void Paint(Entity<SpriteComponent?> ghost, Color color)
    {
        if (!Resolve(ghost, ref ghost.Comp, false))
            return;

        _sprite.LayerSetColor(ghost, 0, color);
        ghost.Comp.LayerSetShader(0, color == Color.White ? SpriteSystem.UnshadedId : ColoredShader);
    }
}
