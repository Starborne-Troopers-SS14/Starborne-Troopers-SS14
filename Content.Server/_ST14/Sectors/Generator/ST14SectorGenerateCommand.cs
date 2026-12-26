using System.Linq;
using System.Threading.Tasks;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Server.Mapping;
using Content.Shared._ST14.Sectors;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Makes the ground of a whole sector on a new map and takes the mapper there: cliffs, rocks, pits, resource points and
/// everything small. The map is open for mapping like one opened with "mapping", to go on with by hand and to save
/// </summary>
[AdminCommand(AdminFlags.Mapping)]
public sealed partial class ST14SectorGenerateCommand : LocalizedEntityCommands
{
    private const string DefaultStyle = "Mixed";

    [Dependency] private ILogManager _log = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MappingSystem _mapping = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private ST14SectorGeneratorSystem _generator = default!;

    public override string Command => "st14_sector_generate";
    public override string Description => Loc.GetString("st14-sector-generate-command-description");
    public override string Help => Loc.GetString("st14-sector-generate-command-help", ("styles", Styles()));

    private string Styles()
    {
        return string.Join(", ", _prototype.EnumeratePrototypes<ST14SectorStylePrototype>().Select(s => s.ID).Order());
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHint(Loc.GetString("st14-sector-generate-command-hint-map")),
            2 => CompletionResult.FromHintOptions(CompletionHelper.PrototypeIDs<ST14SectorStylePrototype>(), Loc.GetString("st14-sector-generate-command-hint-style")),
            3 => CompletionResult.FromHint(Loc.GetString("st14-sector-generate-command-hint-seed")),
            _ => CompletionResult.Empty,
        };
    }

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 3 || !int.TryParse(args[0], out var number) || number <= 0)
        {
            shell.WriteError(Help);
            return;
        }

        var id = new MapId(number);
        if (_maps.MapExists(id))
        {
            shell.WriteError(Loc.GetString("st14-sector-generate-command-taken", ("map", number)));
            return;
        }

        var name = args.Length > 1 ? args[1] : DefaultStyle;
        var style = _prototype.EnumeratePrototypes<ST14SectorStylePrototype>().FirstOrDefault(s => s.ID.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (style == null)
        {
            shell.WriteError(Loc.GetString("st14-sector-generate-command-no-style", ("style", name), ("styles", Styles())));
            return;
        }

        var seed = _random.Next(1, 1000000);
        if (args.Length > 2 && !int.TryParse(args[2], out seed))
        {
            shell.WriteError(Loc.GetString("st14-sector-generate-command-no-seed", ("seed", args[2])));
            return;
        }

        shell.WriteLine(Loc.GetString("st14-sector-generate-command-start", ("style", style.ID), ("seed", seed)));

        ST14SectorPlan plan;
        try
        {
            // thinking the ground out takes a second or so, the round goes on meanwhile; only putting it down has to wait
            // for the server
            plan = await Task.Run(() => ST14SectorGenerator.Generate(style, seed));
        }
        catch (Exception e)
        {
            shell.WriteError(Loc.GetString("st14-sector-generate-command-failed", ("error", e.Message)));
            _log.GetSawmill("st14.generator").Error($"Style {style.ID}, seed {seed}: {e}");
            return;
        }

        if (_maps.MapExists(id))
        {
            shell.WriteError(Loc.GetString("st14-sector-generate-command-taken", ("map", number)));
            return;
        }

        _generator.Build(_maps.CreateMap(id, runMapInit: false), plan);
        _mapping.ToggleAutosave(id, $"sector_{style.ID}_{seed}");
        GoThere(shell, number);
        Report(shell, number, plan);
    }

    private void GoThere(IConsoleShell shell, int map)
    {
        if (shell.Player?.AttachedEntity is not { Valid: true } body)
            return;

        if (EntityManager.GetComponent<MetaDataComponent>(body).EntityPrototype is not { } proto || proto != ServerGameTicker.AdminObserverPrototypeName)
            shell.ExecuteCommand("aghost");

        shell.ExecuteCommand($"tp {ST14SectorGeometry.Size / 2} {ST14SectorGeometry.Size / 2} {map}");

        // a paused map is pitch dark until the client turns its lighting off
        shell.RemoteExecuteCommand("mappingclientsidesetup");
    }

    private void Report(IConsoleShell shell, int map, ST14SectorPlan plan)
    {
        shell.WriteLine(Loc.GetString("st14-sector-generate-command-done",
            ("map", map),
            ("bluffs", plan.Bluffs + plan.Hills),
            ("ridges", plan.Ridges),
            ("rocks", plan.Rocks),
            ("pits", plan.Pits),
            ("caves", plan.Caves.Count),
            ("points", plan.Points.Count),
            ("decals", plan.Decals.Count)));
        shell.WriteLine(Loc.GetString("st14-sector-generate-command-ways",
            ("near", (int) plan.ToNearest.Min()),
            ("far", (int) plan.ToNearest.Max()),
            ("uneven", (int) MathF.Round(plan.Unevenness * 100f)),
            ("cover", (int) MathF.Ceiling(plan.Exposed))));
        shell.WriteLine(Loc.GetString("st14-sector-generate-command-next", ("map", map), ("style", plan.Style), ("seed", plan.Seed)));
        if (plan.Caves.Count > 0)
            shell.WriteLine(Loc.GetString("st14-sector-generate-command-caves", ("map", map), ("caves", map + 1)));
    }
}
