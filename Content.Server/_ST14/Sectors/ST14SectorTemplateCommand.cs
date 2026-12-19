using System.Numerics;
using Content.Server.Administration;
using Content.Shared._ST14.Sectors;
using Content.Shared.Administration;
using Content.Shared.Parallax;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// Makes a blank sector map for mappers to start from: a hexagon of ground with its points up, the sandstorm along its
/// edges all round (every stretch of an edge leads into the next sector, see ST14SectorCrossingSystem), the sandstorm
/// sky where there is no floor, the landing zone of the troopers along the south-west edge, the hive's spawn points and queen
/// places along the north-east edge. Saved into the server's data folder
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ST14SectorTemplateCommand : IConsoleCommand
{
    public const int Size = ST14SectorGeometry.Size;
    public const int StormDepth = 4;

    /// <summary>
    /// From the centre to the middle of an edge: a hexagon with its points up (see ST14SectorGeometry)
    /// </summary>
    public const float Apothem = ST14SectorGeometry.Apothem;

    private const int Edges = 6;

    private const string DefaultTile = "ST14FloorDunes";
    private const string Storm = "ST14SandstormWall";
    private const string Parallax = "ST14Sandstorm";
    private static readonly Color Daylight = Color.FromHex("#E6D6B8");

    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private ITileDefinitionManager _tileDef = default!;

    public string Command => "st14_sector_template";
    public string Description => Loc.GetString("st14-sector-template-command-description");
    public string Help => Loc.GetString("st14-sector-template-command-help");

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var path = new ResPath(args.Length > 0 ? args[0] : "/st14_sector_template.yml").ToRootedPath();
        var tileId = args.Length > 1 ? args[1] : DefaultTile;

        if (!_tileDef.TryGetDefinition(tileId, out var tileDef))
        {
            shell.WriteError(Loc.GetString("st14-sector-template-command-no-tile", ("tile", tileId)));
            return;
        }

        var map = Build(new Tile(tileDef.TileId));
        if (!_entMan.System<MapLoaderSystem>().TrySaveMap(map, path))
        {
            shell.WriteError(Loc.GetString("st14-sector-template-command-failed", ("path", path.ToString())));
            return;
        }

        shell.WriteLine(Loc.GetString("st14-sector-template-command-done", ("path", path.ToString())));
        _entMan.DeleteEntity(map);
    }

    /// <summary>
    /// Builds the blank sector on a new map and returns the map
    /// </summary>
    public EntityUid Build(Tile ground)
    {
        var mapSystem = _entMan.System<SharedMapSystem>();
        var map = mapSystem.CreateMap(out var mapId, runMapInit: false);
        mapSystem.SetAmbientLight(mapId, Daylight);
        _entMan.EnsureComponent<ParallaxComponent>(map).Parallax = Parallax;

        var grid = mapSystem.CreateGridEntity(mapId);
        _entMan.System<MetaDataSystem>().SetEntityName(grid, "Sector");

        var tiles = new List<(Vector2i, Tile)>(Size * Size);
        var storm = new List<Vector2i>();
        for (var x = 0; x < Size; x++)
        {
            for (var y = 0; y < Size; y++)
            {
                var depth = EdgeDepth(x, y);
                if (depth < 0)
                    continue;

                tiles.Add((new Vector2i(x, y), ground));

                // the storm runs unbroken along every edge: a mob crosses into the next sector by wading into it
                if (depth < StormDepth)
                    storm.Add(new Vector2i(x, y));
            }
        }

        mapSystem.SetTiles(grid, tiles);

        foreach (var tile in storm)
        {
            Place(grid, Storm, tile.X, tile.Y);
        }

        // troopers land along the south-west edge, in a strip a little way off the storm
        for (var i = -5; i <= 5; i++)
        {
            Place(grid, "ST14SpawnPointEngineer", AlongEdge(TrooperEdge, 14, i * SpawnSpacing));
            Place(grid, "SpawnPointLatejoin", AlongEdge(TrooperEdge, 11, i * SpawnSpacing));
        }

        // the hive comes from the north-east edge, across the map from them; the brain bug sits further in, the queens
        // in the depth of the hive's side
        for (var i = -5; i <= 5; i++)
        {
            Place(grid, "ST14SpawnPointBug", AlongEdge(HiveEdge, 14, i * SpawnSpacing));
        }

        Place(grid, "ST14SpawnPointBrainBug", AlongEdge(HiveEdge, 18, 0));
        Place(grid, "ST14SectorQueenSlot", AlongEdge(HiveEdge, 24, 30));
        Place(grid, "ST14SectorQueenSlot", AlongEdge(HiveEdge, 24, -30));
        Place(grid, "ST14SectorQueenSlot", AlongEdge(HiveEdge, 38, 0));

        return map;
    }

    /// <summary>
    /// The edges of the two sides, counted counter-clockwise from the east: the troopers on the south-west, the hive
    /// on the north-east
    /// </summary>
    public const int TrooperEdge = 4;
    public const int HiveEdge = 1;

    private const int SpawnSpacing = 12;

    /// <summary>
    /// The tile <paramref name="inset"/> tiles in from the storm of an edge, <paramref name="along"/> tiles from the
    /// middle of that edge along it
    /// </summary>
    private static Vector2i AlongEdge(int edge, float inset, float along)
    {
        var normal = EdgeNormal(edge);
        var tangent = new Vector2(-normal.Y, normal.X);
        var at = new Vector2(Size / 2f) + normal * (Apothem - StormDepth - inset) + tangent * along;
        return new Vector2i((int) MathF.Floor(at.X), (int) MathF.Floor(at.Y));
    }

    private static Vector2 EdgeNormal(int edge)
    {
        var angle = MathF.PI / 3 * edge;
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    }

    /// <summary>
    /// How deep a tile lies inside the hexagon, negative outside it
    /// </summary>
    private static float EdgeDepth(int x, int y)
    {
        var offset = new Vector2(x + 0.5f - Size / 2f, y + 0.5f - Size / 2f);
        var depth = float.MaxValue;
        for (var i = 0; i < Edges; i++)
        {
            depth = MathF.Min(depth, Apothem - Vector2.Dot(offset, EdgeNormal(i)));
        }

        return depth;
    }

    /// <summary>
    /// Puts one thing on the template. The hive's spawn points only exist on a server that has the hive, without it
    /// they are left out
    /// </summary>
    private void Place(EntityUid grid, string prototype, Vector2i tile)
    {
        Place(grid, prototype, tile.X, tile.Y);
    }

    private void Place(EntityUid grid, string prototype, int x, int y)
    {
        if (!_prototype.HasIndex<EntityPrototype>(prototype))
            return;

        _entMan.SpawnAtPosition(prototype, new EntityCoordinates(grid, new Vector2(x + 0.5f, y + 0.5f)));
    }
}
