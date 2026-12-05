using System.Numerics;
using Content.Shared._ST14.Sandstorm;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.Parallax;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Client._ST14.Sandstorm;

/// <summary>
/// Draws the sandstorm. The storm tiles have no sprites of their own: one overlay paints a single storm texture across all
/// of them in world space, so the wall is one continuous cloud, softens its edge towards open ground, and fills the screen
/// with dust as the player gets close
/// </summary>
public sealed partial class ST14SandstormSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private readonly HashSet<Entity<ST14SandstormWallComponent>> _near = new();
    private ST14SandstormOverlay _screenOverlay = default!;
    private ST14SandstormWallOverlay _wallOverlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        // textures load on the first draw: a client without graphics, like the test one, never loads them
        _screenOverlay = new ST14SandstormOverlay(_sprite,
            new SpriteSpecifier.Rsi(new ResPath("/Textures/_ST14/Effects/Sandstorm/screen.rsi"), "screen"));
        _wallOverlay = new ST14SandstormWallOverlay(EntityManager, _resources, _lookup, _map, _transform);

        _overlays.AddOverlay(_screenOverlay);
        _overlays.AddOverlay(_wallOverlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_screenOverlay);
        _overlays.RemoveOverlay(_wallOverlay);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // the sprite is only an icon for menus, in the world the overlay paints the storm
        var query = EntityQueryEnumerator<ST14SandstormWallComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var wall, out var sprite, out var xform))
        {
            if (wall.SpriteHidden || xform.GridUid == null)
                continue;

            _sprite.SetVisible((uid, sprite), false);
            wall.SpriteHidden = true;
        }

        _screenOverlay.Target = HazeTarget();
        _screenOverlay.Advance(frameTime);
        _wallOverlay.Advance(frameTime);
    }

    /// <summary>
    /// How thick the dust on the screen should be now: by the distance from the local player to the closest storm tile
    /// </summary>
    private float HazeTarget()
    {
        if (_player.LocalEntity is not { } player || !TryComp(player, out TransformComponent? xform) || xform.MapID == MapId.Nullspace)
            return 0f;

        var pos = _transform.GetWorldPosition(xform);
        _near.Clear();
        _lookup.GetEntitiesInRange(xform.Coordinates, ST14SandstormWallComponent.MaxHazeRange, _near, LookupFlags.Static);

        var target = 0f;
        foreach (var wall in _near)
        {
            // distance to the edge of the tile, not its centre
            var distance = MathF.Max(0f, (_transform.GetWorldPosition(wall) - pos).Length() - 0.5f);
            var range = Math.Clamp(wall.Comp.HazeRange, 0.01f, ST14SandstormWallComponent.MaxHazeRange);
            var closeness = 1f - Math.Clamp(distance / range, 0f, 1f);
            target = MathF.Max(target, closeness * closeness * wall.Comp.HazeStrength);
        }

        return target;
    }
}

/// <summary>
/// The storm itself. Every storm tile on screen shows the part of one big repeating texture that lies under it,
/// two layers of sand drift with the wind at different scales, gusts of wind streak over them, and on the sides that
/// face open ground a ragged band of dust spills out of the tile.
/// On a map with the sandstorm sky (the sectors, see the ST14Sandstorm parallax) the storm also fills the void where no
/// level has ground, with the same texture at the same place in the wind, so the wall runs on into it without a seam.
/// The parallax stays under it for the views the fill does not cover
/// </summary>

public sealed class ST14SandstormWallOverlay : Overlay
{
    // drawn among the entities, over the mobs that wade into it, so it is lit like the rest of the world and does not glow
    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    private const string TexturePath = "/Textures/_ST14/Effects/Sandstorm/";

    // texture pixels per tile: the 256 px textures repeat every 4 tiles, the far layer every 8
    private const float PixelsPerTile = 64f;

    // every storm texture repeats after this many pixels, the edge along its length
    private const float TextureSize = 256f;
    private const float EdgeDrift = 24f;
    private const float FringeAlpha = 0.78f;
    private const float EdgeReach = 0.75f;

    // the parallax a map gets when the storm fills its void, and how many levels down the fill looks for ground
    private const string StormSky = "ST14Sandstorm";
    private const int MaxLevelsBelow = 8;

    private static readonly Vector2 NearWind = new(-38f, 6f);
    private static readonly Vector2 FarWind = new(-16f, -4f);
    private static readonly Vector2 GustWind = new(-150f, 0f);

    private static readonly (Vector2i Offset, Angle Rotation)[] Sides =
    {
        (new Vector2i(1, 0), Angle.Zero),
        (new Vector2i(0, 1), Angle.FromDegrees(90)),
        (new Vector2i(-1, 0), Angle.FromDegrees(180)),
        (new Vector2i(0, -1), Angle.FromDegrees(270)),
    };

    private readonly IEntityManager _entMan;
    private readonly IResourceCache _resources;
    private readonly EntityLookupSystem _lookup;
    private readonly SharedMapSystem _map;
    private readonly SharedTransformSystem _transform;

    private readonly HashSet<Entity<ST14SandstormWallComponent>> _walls = new();
    private readonly Dictionary<Vector2i, bool> _tiles = new();
    private List<Entity<MapGridComponent>> _grids = new();
    private List<Entity<MapGridComponent>> _levelGrids = new();
    private readonly HashSet<Vector2i> _ground = new();

    private Texture? _body;
    private Texture? _streaks;
    private Texture? _edge;
    // how far each layer has drifted with the wind, kept within one texture so it never grows and loses precision
    private Vector2 _nearShift;
    private Vector2 _farShift;
    private Vector2 _gustShift;
    private float _edgeShift;

    public ST14SandstormWallOverlay(IEntityManager entMan, IResourceCache resources, EntityLookupSystem lookup,
        SharedMapSystem map, SharedTransformSystem transform)
    {
        _entMan = entMan;
        _resources = resources;
        _lookup = lookup;
        _map = map;
        _transform = transform;
        ZIndex = (int) DrawDepth.Overdoors;
    }

    public void Advance(float frameTime)
    {
        _nearShift = Wrap(_nearShift + NearWind * frameTime);
        _farShift = Wrap(_farShift + FarWind * frameTime);
        _gustShift = Wrap(_gustShift + GustWind * frameTime);
        _edgeShift = Repeat(_edgeShift + EdgeDrift * frameTime, TextureSize);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        _body ??= _resources.GetResource<TextureResource>(new ResPath(TexturePath + "body.png")).Texture;
        _streaks ??= _resources.GetResource<TextureResource>(new ResPath(TexturePath + "streaks.png")).Texture;
        _edge ??= _resources.GetResource<TextureResource>(new ResPath(TexturePath + "edge.png")).Texture;

        var handle = args.WorldHandle;
        var fillVoid = FillsVoid(args.MapId);
        if (fillVoid)
            DrawVoid(handle, args.MapId, args.WorldAABB);

        _grids.Clear();
        _map.FindGridsIntersecting(args.MapId, args.WorldAABB, ref _grids);

        foreach (var grid in _grids)
        {
            var matrix = _transform.GetWorldMatrix(grid);
            Matrix3x2.Invert(matrix, out var inverse);
            var local = inverse.TransformBox(args.WorldAABB).Enlarged(1.5f);

            _walls.Clear();
            _lookup.GetLocalEntitiesIntersecting(grid.Owner, local, _walls, LookupFlags.Static | LookupFlags.Sensors | LookupFlags.Approximate);
            if (_walls.Count == 0)
                continue;

            _tiles.Clear();
            foreach (var wall in _walls)
            {
                var xform = _entMan.GetComponent<TransformComponent>(wall);
                if (!xform.Anchored)
                    continue;

                _tiles[_map.TileIndicesFor(grid.Owner, grid.Comp, xform.Coordinates)] = wall.Comp.Fringe;
            }

            handle.SetTransform(matrix);
            DrawBody(handle, grid, fillVoid);
            DrawEdges(handle, grid, fillVoid);
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private void DrawBody(DrawingHandleWorld handle, Entity<MapGridComponent> grid, bool fillVoid)
    {
        foreach (var (tile, fringe) in _tiles)
        {
            // the thin edge of the storm shows the ground through it; on the side of the void the storm runs on
            var thin = fringe && (!fillVoid || TouchesGround(grid, tile));
            DrawStormTile(handle, tile, thin ? FringeAlpha : 1f);
        }
    }

    /// <summary>
    /// Whether a storm tile has open ground (floor without storm) next to it, corners included
    /// </summary>
    private bool TouchesGround(Entity<MapGridComponent> grid, Vector2i tile)
    {
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                var next = tile + new Vector2i(dx, dy);
                if ((dx != 0 || dy != 0) && !_tiles.ContainsKey(next) &&
                    _map.TryGetTileRef(grid.Owner, grid.Comp, next, out var tileRef) && !tileRef.Tile.IsEmpty)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void DrawStormTile(DrawingHandleWorld handle, Vector2i tile, float alpha)
    {
        var box = Box2.FromDimensions(tile, Vector2.One);
        handle.DrawTextureRectRegion(_body!, box, Color.White.WithAlpha(alpha), Region(tile, PixelsPerTile, _nearShift));
        // a second, bigger and slower layer of the same sand breaks the four-tile repeat and gives depth
        handle.DrawTextureRectRegion(_body!, box, Color.White.WithAlpha(alpha * 0.45f), Region(tile, PixelsPerTile / 2f, _farShift));
        handle.DrawTextureRectRegion(_streaks!, box, Color.White.WithAlpha(alpha), Region(tile, PixelsPerTile, _gustShift));
    }

    /// <summary>
    /// Whether the storm fills the void of this map: a map with the sandstorm sky that is the ground level of its
    /// z-levels (or has none). The levels above are drawn shifted over it and would cover it, those below lie under it
    /// </summary>
    private bool FillsVoid(MapId mapId)
    {
        var map = _map.GetMapOrInvalid(mapId);
        if (!_entMan.TryGetComponent<ParallaxComponent>(map, out var parallax) || parallax.Parallax != StormSky)
            return false;

        return !_entMan.TryGetComponent<ST14ZMapComponent>(map, out var zMap) || zMap.Depth == 0;
    }

    /// <summary>
    /// The storm over every tile in view that has no ground on this level nor on any level below it, so a trench or a
    /// tunnel seen through a hole in the ground stays in sight. Drawn in world tiles: a sector's grid lies at the
    /// origin of its map, so its storm tiles and the void share one texture
    /// </summary>
    private void DrawVoid(DrawingHandleWorld handle, MapId mapId, Box2 worldAABB)
    {
        var view = worldAABB.Enlarged(1f);
        _ground.Clear();

        EntityUid? level = _map.GetMapOrInvalid(mapId);
        for (var i = 0; i <= MaxLevelsBelow && level is { } current; i++)
        {
            if (!_entMan.TryGetComponent<MapComponent>(current, out var map))
                break;

            _levelGrids.Clear();
            _map.FindGridsIntersecting(map.MapId, view, ref _levelGrids);
            foreach (var grid in _levelGrids)
            {
                var matrix = _transform.GetWorldMatrix(grid.Owner);
                var tiles = _map.GetTilesIntersecting(grid.Owner, grid.Comp, view);
                while (tiles.MoveNext(out var tile))
                {
                    var world = Vector2.Transform((Vector2) tile.GridIndices + new Vector2(0.5f), matrix);
                    _ground.Add(new Vector2i((int) MathF.Floor(world.X), (int) MathF.Floor(world.Y)));
                }
            }

            level = _entMan.TryGetComponent<ST14ZMapComponent>(current, out var zMap) ? zMap.MapBelow : null;
        }

        handle.SetTransform(Matrix3x2.Identity);
        var left = (int) MathF.Floor(view.Left);
        var bottom = (int) MathF.Floor(view.Bottom);
        var right = (int) MathF.Ceiling(view.Right);
        var top = (int) MathF.Ceiling(view.Top);
        for (var x = left; x < right; x++)
        {
            for (var y = bottom; y < top; y++)
            {
                var tile = new Vector2i(x, y);
                if (!_ground.Contains(tile))
                    DrawStormTile(handle, tile, 1f);
            }
        }
    }

    /// <summary>
    /// Ragged dust spilling out of every side that faces a tile without storm. Where the storm fills the void the side
    /// facing it gets none: the storm runs on there, a band of dust would show as a seam
    /// </summary>
    private void DrawEdges(DrawingHandleWorld handle, Entity<MapGridComponent> grid, bool fillVoid)
    {
        var size = _edge!.Size;
        foreach (var (tile, _) in _tiles)
        {
            foreach (var (offset, rotation) in Sides)
            {
                if (_tiles.ContainsKey(tile + offset))
                    continue;

                if (fillVoid && (!_map.TryGetTileRef(grid.Owner, grid.Comp, tile + offset, out var next) || next.Tile.IsEmpty))
                    continue;

                // the band lies outside the tile on that side; the texture fades along its x, which points away from the storm
                var center = (Vector2) tile + new Vector2(0.5f) + (Vector2) offset * (0.5f + EdgeReach / 2f);
                var quad = new Box2Rotated(Box2.CenteredAround(center, new Vector2(EdgeReach, 1f)), rotation, center);

                // along the edge the texture follows the world, so neighbouring bands join; it drifts with the wind
                var along = offset.X != 0 ? tile.Y : tile.X;
                var start = Repeat(along * PixelsPerTile, TextureSize) + _edgeShift;
                var region = new UIBox2(0f, start, size.X, start + PixelsPerTile);

                handle.DrawTextureRectRegion(_edge, quad, Color.White, region);
            }
        }
    }

    /// <summary>
    /// The part of a repeating texture under a tile, shifted by the wind. Texture rows go down while world y goes up.
    /// Coordinates stay within a texture or two however far the tile is or however long the server runs
    /// </summary>
    private static UIBox2 Region(Vector2i tile, float pixelsPerTile, Vector2 shift)
    {
        var x = Repeat(tile.X * pixelsPerTile, TextureSize) + shift.X;
        var y = Repeat(-(tile.Y + 1) * pixelsPerTile, TextureSize) + shift.Y;
        return new UIBox2(x, y, x + pixelsPerTile, y + pixelsPerTile);
    }

    private static Vector2 Wrap(Vector2 shift)
    {
        return new Vector2(Repeat(shift.X, TextureSize), Repeat(shift.Y, TextureSize));
    }

    private static float Repeat(float value, float length)
    {
        return value - MathF.Floor(value / length) * length;
    }
}

/// <summary>
/// Dust over the whole screen: two layers of the same tileable cloud drifting with the wind at different speeds
/// </summary>
public sealed class ST14SandstormOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    private readonly SpriteSystem _sprite;
    private readonly SpriteSpecifier _textureSpec;
    private Texture? _texture;
    private float _strength;

    // how far each dust layer has drifted, kept within its own size so it never grows and loses precision
    private Vector2 _nearOffset;
    private Vector2 _farOffset;

    private const float NearSize = 512f;
    private const float FarSize = 320f;
    private static readonly Vector2 NearVelocity = new(90f, 12f);
    private static readonly Vector2 FarVelocity = new(170f, -20f);

    /// <summary>
    /// Thickness the dust eases towards
    /// </summary>
    public float Target;

    public ST14SandstormOverlay(SpriteSystem sprite, SpriteSpecifier texture)
    {
        _sprite = sprite;
        _textureSpec = texture;
        ZIndex = 5;
    }

    public void Advance(float frameTime)
    {
        _nearOffset = Wrap(_nearOffset + NearVelocity * frameTime, NearSize);
        _farOffset = Wrap(_farOffset + FarVelocity * frameTime, FarSize);
        // eases in and out over about a second, walking along the wall does not flicker
        _strength += (Target - _strength) * MathF.Min(1f, frameTime * 2.5f);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _strength > 0.005f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        _texture ??= _sprite.Frame0(_textureSpec);
        var handle = args.ScreenHandle;
        var bounds = args.ViewportBounds;

        DrawLayer(handle, _texture, bounds, NearSize, _nearOffset, _strength * 0.7f);
        DrawLayer(handle, _texture, bounds, FarSize, _farOffset, _strength * 0.5f);
    }

    private static void DrawLayer(DrawingHandleScreen handle, Texture texture, UIBox2i bounds, float size, Vector2 offset, float alpha)
    {
        var color = Color.White.WithAlpha(Math.Clamp(alpha, 0f, 1f));

        for (var x = bounds.Left - size + offset.X; x < bounds.Right; x += size)
        {
            for (var y = bounds.Top - size + offset.Y; y < bounds.Bottom; y += size)
            {
                handle.DrawTextureRect(texture, UIBox2.FromDimensions(new Vector2(x, y), new Vector2(size, size)), color);
            }
        }
    }

    private static Vector2 Wrap(Vector2 offset, float size)
    {
        return new Vector2(Repeat(offset.X, size), Repeat(offset.Y, size));
    }

    private static float Repeat(float value, float length)
    {
        return value - MathF.Floor(value / length) * length;
    }
}
