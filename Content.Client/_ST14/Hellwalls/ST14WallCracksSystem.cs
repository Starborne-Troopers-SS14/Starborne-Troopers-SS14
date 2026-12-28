using System.Numerics;
using Content.Shared._ST14.Hellwalls;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._ST14.Hellwalls;

/// <summary>
/// Shows how far the bugs have broken a wall, stairs or a gate: cracks, dents and at last holes. The shader
/// <c>ST14WallCracks</c> draws them into the picture of the wall, so they fit every piece it is put together from
/// </summary>
public sealed partial class ST14WallCracksSystem : EntitySystem
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private static readonly ProtoId<ShaderPrototype> CracksShader = "ST14WallCracks";
    private static readonly ResPath Sheet = new("/Textures/_ST14/Structures/Walls/wall_cracks.png");

    /// <summary>
    /// The cells of the sheet, see Tools/_ST14/gen_wall_cracks.py
    /// </summary>
    private const int WallCells = 4;
    private const int GateCell = 4;
    private const int FlightCell = 5;

    /// <summary>
    /// How many pixels each leaf of a gate has gone aside in the frames of its opening; it is out of sight in the last one
    /// </summary>
    private static readonly int[] LeafSlide = { 0, 6, 15, Gone };
    private const int Gone = 99;

    /// <summary>
    /// The middle between the leaves is half a tile from the middle of the tile the gate stands on
    /// </summary>
    private const int LeafMiddle = 16;

    private Texture SheetTexture => _resources.GetResource<TextureResource>(Sheet).Texture;

    /// <summary>
    /// The shader of every damaged wall. Walls that look alike do not share one, see <see cref="FrameUpdate"/>
    /// </summary>
    private readonly Dictionary<EntityUid, (Look Look, ShaderInstance Shader)> _shaders = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14BreakableWallComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<ST14BreakableWallComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        foreach (var (_, shader) in _shaders.Values)
        {
            shader.Dispose();
        }

        _shaders.Clear();
    }

    private void OnState(Entity<ST14BreakableWallComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            Show((ent, ent.Comp, sprite));
    }

    private void OnShutdown(Entity<ST14BreakableWallComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            Hide((ent, sprite));

        if (_shaders.Remove(ent, out var cracks))
            cracks.Shader.Dispose();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // the engine binds the texture of a shader anew only when something about the shader has changed, and in between
        // other shaders (clothes fitted to a body) put theirs in its place. So it is set for every frame, and as a wall is
        // drawn once in a frame, each has a shader of its own
        if (_shaders.Count > 0)
        {
            var sheet = SheetTexture;
            foreach (var (_, shader) in _shaders.Values)
            {
                shader.SetParameter("cracks", sheet);
            }
        }

        var gates = EntityQueryEnumerator<ST14HellGateComponent, ST14BreakableWallComponent, SpriteComponent>();
        while (gates.MoveNext(out var uid, out _, out var wall, out var sprite))
        {
            if (wall.Wear > 0f)
                Show((uid, wall, sprite));
        }
    }

    private void Show(Entity<ST14BreakableWallComponent, SpriteComponent> ent)
    {
        var (uid, wall, sprite) = ent;
        if (!_sprite.TryGetLayer((uid, sprite), 0, out var layer, false))
            return;

        if (wall.Wear <= 0f || GetLook(ent, layer) is not { } look)
        {
            Hide((uid, sprite));
            return;
        }

        var shader = GetShader(uid, look);
        if (layer.Shader != shader)
            sprite.LayerSetShader(0, shader, CracksShader.Id);
    }

    private void Hide(Entity<SpriteComponent> ent)
    {
        if (_sprite.TryGetLayer(ent.AsNullable(), 0, out var layer, false) && layer.ShaderPrototype == CracksShader)
            ent.Comp.LayerSetShader(0, null, null);
    }

    /// <summary>
    /// Null when there is nothing to draw cracks on
    /// </summary>
    private Look? GetLook(Entity<ST14BreakableWallComponent, SpriteComponent> ent, SpriteComponent.Layer layer)
    {
        if (layer.ActualRsi is not { } rsi)
            return null;

        var frame = rsi.Size;
        var offset = ent.Comp2.Offset * EyeManager.PixelsPerMeter;
        var middle = new Vector2(frame.X / 2f - offset.X, frame.Y / 2f - offset.Y);
        var look = new Look(ent.Comp1.Wear, frame, middle, 0, false, false, 0);

        // the same wall has the same cracks every time it is seen, its neighbours have others
        var place = Transform(ent).LocalPosition.Floored();
        var chance = unchecked((uint) (place.X * 73856093 ^ place.Y * 19349663));
        chance ^= chance >> 13;

        switch (ent.Comp1.Cracks)
        {
            case ST14WallCracks.Flight:
                return look with { Cell = FlightCell, Endless = true };

            case ST14WallCracks.Gate:
                // seen from the side the leaves are inside of the wall
                var angle = (_transform.GetWorldRotation(ent) + _eye.CurrentEye.Rotation).Reduced().FlipPositive();
                var direction = SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle);
                if (direction is not (RsiDirection.South or RsiDirection.North))
                    return null;

                var slide = SlideOf(layer);
                if (slide == Gone)
                    return null;

                middle.X += direction == RsiDirection.South ? -LeafMiddle : LeafMiddle;
                return look with { Middle = middle, Cell = GateCell, Slide = slide };

            default:
                return look with { Cell = (int) (chance % WallCells), Mirror = (chance / WallCells & 1) == 1 };
        }
    }

    private static int SlideOf(SpriteComponent.Layer layer)
    {
        var frame = Math.Clamp(layer.AnimationFrame, 0, LeafSlide.Length - 1);
        return layer.State.Name switch
        {
            "closed" => 0,
            "opening" => LeafSlide[frame],
            "closing" => LeafSlide[LeafSlide.Length - 1 - frame],
            _ => Gone,
        };
    }

    private ShaderInstance GetShader(EntityUid uid, Look look)
    {
        if (_shaders.TryGetValue(uid, out var cracks) && cracks.Look == look)
            return cracks.Shader;

        var shader = cracks.Shader ?? ProtoMan.Index(CracksShader).InstanceUnique();
        shader.SetParameter("cracks", SheetTexture);
        shader.SetParameter("wear", look.Wear);
        shader.SetParameter("frame", (Vector2) look.Frame);
        shader.SetParameter("middle", look.Middle);
        shader.SetParameter("cell", (float) look.Cell);
        shader.SetParameter("mirror", look.Mirror ? 1f : 0f);
        shader.SetParameter("endless", look.Endless ? 1f : 0f);
        shader.SetParameter("slide", (float) look.Slide);
        _shaders[uid] = (look, shader);
        return shader;
    }

    private readonly record struct Look(float Wear, Vector2i Frame, Vector2 Middle, int Cell, bool Mirror, bool Endless, int Slide);
}
