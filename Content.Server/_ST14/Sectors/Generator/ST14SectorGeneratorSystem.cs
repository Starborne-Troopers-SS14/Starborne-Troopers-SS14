using System.Numerics;
using Content.Server._ST14.Tiles;
using Content.Server.Decals;
using Content.Shared._ST14.Sectors;
using Content.Shared.Decals;
using Content.Shared.Parallax;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Puts the ground of a sector on a map: the blank hexagon every sector map starts from, and on it what
/// <see cref="ST14SectorGenerator"/> laid out. The map is a new one, not initialized yet: a mapper goes on with it as it
/// is and saves it, a round initializes it
/// </summary>
public sealed partial class ST14SectorGeneratorSystem : EntitySystem
{
    public const string DefaultTile = "ST14FloorDunes";

    private const string Storm = "ST14SandstormWall";
    private const string Sky = "ST14Sandstorm";
    private static readonly Color Daylight = Color.FromHex("#E6D6B8");

    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private ITileDefinitionManager _tileDef = default!;
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private ST14MultiTileSystem _multiTile = default!;

    /// <summary>
    /// Lays a plan out on a map
    /// </summary>
    public void Build(EntityUid map, ST14SectorPlan plan)
    {
        var grid = BuildBlank(map);

        foreach (var (thing, tile) in plan.Entities)
        {
            Place(grid, thing, tile);
        }

        foreach (var decal in plan.Decals)
        {
            var laid = new Decal(decal.Position, decal.Id, null, Angle.FromDegrees(90 * decal.Turn), decal.Layer, false);
            _decals.TryAddDecal(laid, new EntityCoordinates(grid, decal.Position), out _);
        }
    }

    /// <summary>
    /// The blank sector: a hexagon of ground with its points up, the sandstorm along its edges all round (every stretch of
    /// an edge leads into the next sector, see ST14SectorCrossingSystem), the sandstorm sky where there is no floor, the
    /// landing strip of the troopers along one edge and the spawn points and queen places of the hive along the opposite
    /// one. Returns the grid
    /// </summary>
    public EntityUid BuildBlank(EntityUid map, Tile? floor = null)
    {
        var ground = floor ?? new Tile(_tileDef[DefaultTile].TileId);
        _map.SetAmbientLight(Transform(map).MapID, Daylight);
        EnsureComp<ParallaxComponent>(map).Parallax = Sky;

        var grid = _map.CreateGridEntity(map);
        _meta.SetEntityName(grid, "Sector");

        const int size = ST14SectorGeometry.Size;
        var tiles = new List<(Vector2i, Tile)>(size * size);
        var storm = new List<Vector2i>();
        for (var x = 0; x < size; x++)
        {
            for (var y = 0; y < size; y++)
            {
                var depth = ST14SectorLayout.EdgeDepth(x, y);
                if (depth < 0)
                    continue;

                var tile = new Vector2i(x, y);
                tiles.Add((tile, _multiTile.Fitted(ground, tile)));

                // the storm runs unbroken along every edge: a mob crosses into the next sector by wading into it
                if (depth < ST14SectorLayout.StormDepth)
                    storm.Add(tile);
            }
        }

        _map.SetTiles(grid, tiles);

        foreach (var tile in storm)
        {
            Place(grid, Storm, tile);
        }

        foreach (var marker in ST14SectorLayout.Markers)
        {
            var edge = marker.Hive ? ST14SectorLayout.HiveEdge : ST14SectorLayout.TrooperEdge;
            Place(grid, marker.Id, ST14SectorLayout.Tile(ST14SectorLayout.AlongEdge(edge, marker.Inset, marker.Along)));
        }

        return grid;
    }

    /// <summary>
    /// The spawn points of the hive only exist on a server that has the hive, without it they are left out
    /// </summary>
    private void Place(EntityUid grid, string prototype, Vector2i tile)
    {
        if (_prototype.HasIndex<EntityPrototype>(prototype))
            Spawn(prototype, new EntityCoordinates(grid, new Vector2(tile.X + 0.5f, tile.Y + 0.5f)));
    }
}
