using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared._ST14.ZLevels.Layers;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Caves;

/// <summary>
/// Shows a mapper what lies behind the arches of a map: digs the caves and all the tunnels between them on a new map of
/// their own and goes there. The map with the arches stays as it is, and only it is saved: a round digs the caves itself
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ST14CaveViewCommand : LocalizedEntityCommands
{
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private ST14CaveSystem _caves = default!;

    public override string Command => "st14_sector_caves";
    public override string Description => Loc.GetString("st14-sector-caves-command-description");
    public override string Help => Loc.GetString("st14-sector-caves-command-help");

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(CompletionHelper.MapIds(EntityManager), Loc.GetString("st14-sector-caves-command-hint-map")),
            2 => CompletionResult.FromHint(Loc.GetString("st14-sector-caves-command-hint-new")),
            3 => CompletionResult.FromHint(Loc.GetString("st14-sector-caves-command-hint-seed")),
            _ => CompletionResult.Empty,
        };
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var seed = 1;
        if (args.Length is < 2 or > 3 || !int.TryParse(args[0], out var from) || !int.TryParse(args[1], out var to) || to <= 0 ||
            args.Length > 2 && !int.TryParse(args[2], out seed))
        {
            shell.WriteError(Help);
            return;
        }

        if (!_maps.TryGetMap(new MapId(from), out var source))
        {
            shell.WriteError(Loc.GetString("st14-sector-caves-command-no-map", ("map", from)));
            return;
        }

        if (_maps.MapExists(new MapId(to)))
        {
            shell.WriteError(Loc.GetString("st14-sector-generate-command-taken", ("map", to)));
            return;
        }

        var entrances = _caves.Entrances(source.Value);
        if (entrances.Count == 0)
        {
            shell.WriteError(Loc.GetString("st14-sector-caves-command-no-entrances", ("map", from)));
            return;
        }

        var caves = ST14CaveGenerator.Generate(entrances, seed);
        var tunnels = ST14CaveGenerator.Connect(caves, seed);
        var level = _maps.CreateMap(new MapId(to), runMapInit: false);
        EntityManager.EnsureComponent<MapGridComponent>(level);

        // all the tunnels there can be: which of them are there when the battle begins depends on where the troopers land
        _caves.Build(level, ST14CaveGenerator.LayUnderground(caves, tunnels, tunnels.Routes));
        shell.WriteLine(Loc.GetString("st14-sector-caves-command-done", ("caves", caves.Count), ("entrances", entrances.Count), ("tunnels", tunnels.Routes.Count), ("map", to)));
        if (ST14CaveSystem.WithoutCave(entrances, caves) is { Count: > 0 } shut)
            shell.WriteError(Loc.GetString("st14-sector-caves-command-shut", ("entrances", string.Join(" ", shut))));

        if (caves.Count == 0 || shell.Player?.AttachedEntity is not { Valid: true } body)
            return;

        if (EntityManager.GetComponent<MetaDataComponent>(body).EntityPrototype is not { } proto || proto != ServerGameTicker.AdminObserverPrototypeName)
            shell.ExecuteCommand("aghost");

        shell.ExecuteCommand($"tp {(int) caves[0].Queen.X} {(int) caves[0].Queen.Y} {to}");

        // a paused map is pitch dark until the client turns its lighting off
        shell.RemoteExecuteCommand("mappingclientsidesetup");
    }
}
