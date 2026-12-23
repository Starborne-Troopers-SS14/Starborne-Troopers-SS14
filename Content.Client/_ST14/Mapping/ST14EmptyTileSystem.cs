using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.Placement;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Client._ST14.Mapping;

/// <summary>
/// Marks the cells of a grid without a floor while floors are placed or erased (F6). The sandstorm seen through a hole
/// looks just like the dunes, so an erased tile seemed to be still there
/// </summary>
public sealed partial class ST14EmptyTileSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private PlacementSystem _placement = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public bool Active => _placement.IsActive && _placement.CurrentPermission is { IsTile: true };

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new ST14EmptyTileOverlay(this, _maps, _transform));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ST14EmptyTileOverlay>();
    }

    /// <summary>
    /// The cells without a floor within the bounds, given in the space of the grid. Nothing past the edges of the grid
    /// </summary>
    public IEnumerable<Vector2i> GetEmptyTiles(Entity<MapGridComponent> grid, Box2 bounds)
    {
        var area = bounds.Intersect(grid.Comp.LocalAABB);
        for (var x = (int) MathF.Floor(area.Left); x < area.Right; x++)
        {
            for (var y = (int) MathF.Floor(area.Bottom); y < area.Top; y++)
            {
                var tile = new Vector2i(x, y);
                if (!_maps.TryGetTileRef(grid, grid.Comp, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                    yield return tile;
            }
        }
    }
}

public sealed class ST14EmptyTileOverlay : Overlay
{
    /// <summary>
    /// Zoomed out further than this the marks are too small to see and too many to draw, in tiles
    /// </summary>
    private const float MaxArea = 30000f;

    private static readonly Color Fill = Color.FromHex("#C0202060");
    private static readonly Color Border = Color.FromHex("#FF4040B0");

    private readonly ST14EmptyTileSystem _system;
    private readonly SharedMapSystem _maps;
    private readonly SharedTransformSystem _transform;
    private List<Entity<MapGridComponent>> _grids = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public ST14EmptyTileOverlay(ST14EmptyTileSystem system, SharedMapSystem maps, SharedTransformSystem transform)
    {
        _system = system;
        _maps = maps;
        _transform = transform;
        ZIndex = 90; // under the frame of the cursor
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _system.Active && args.MapId != MapId.Nullspace && args.WorldAABB.Width * args.WorldAABB.Height < MaxArea;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        _grids.Clear();
        _maps.FindGridsIntersecting(args.MapId, args.WorldAABB, ref _grids);

        var handle = args.WorldHandle;
        foreach (var grid in _grids)
        {
            handle.SetTransform(_transform.GetWorldMatrix(grid));
            var bounds = _transform.GetInvWorldMatrix(grid).TransformBox(args.WorldBounds);
            foreach (var tile in _system.GetEmptyTiles(grid, bounds))
            {
                var box = Box2.FromDimensions(tile, Vector2.One);
                handle.DrawRect(box, Fill);
                handle.DrawRect(box, Border, false);
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }
}
