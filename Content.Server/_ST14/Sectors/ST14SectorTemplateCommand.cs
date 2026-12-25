using Content.Server._ST14.Sectors.Generator;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// Makes a blank sector map for mappers to start from (see ST14SectorGeneratorSystem.BuildBlank) and saves it into the
/// server's data folder. st14_sector_generate makes one with the ground already laid out
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ST14SectorTemplateCommand : IConsoleCommand
{
    public const int StormDepth = ST14SectorLayout.StormDepth;

    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private ITileDefinitionManager _tileDef = default!;

    public string Command => "st14_sector_template";
    public string Description => Loc.GetString("st14-sector-template-command-description");
    public string Help => Loc.GetString("st14-sector-template-command-help");

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var path = new ResPath(args.Length > 0 ? args[0] : "/st14_sector_template.yml").ToRootedPath();
        var tileId = args.Length > 1 ? args[1] : ST14SectorGeneratorSystem.DefaultTile;

        if (!_tileDef.TryGetDefinition(tileId, out var tileDef))
        {
            shell.WriteError(Loc.GetString("st14-sector-template-command-no-tile", ("tile", tileId)));
            return;
        }

        var map = _entMan.System<SharedMapSystem>().CreateMap(out _, runMapInit: false);
        _entMan.System<ST14SectorGeneratorSystem>().BuildBlank(map, new Tile(tileDef.TileId));
        if (!_entMan.System<MapLoaderSystem>().TrySaveMap(map, path))
        {
            shell.WriteError(Loc.GetString("st14-sector-template-command-failed", ("path", path.ToString())));
            return;
        }

        shell.WriteLine(Loc.GetString("st14-sector-template-command-done", ("path", path.ToString())));
        _entMan.DeleteEntity(map);
    }
}
