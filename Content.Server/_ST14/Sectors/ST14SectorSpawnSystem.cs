using Content.Shared._ST14.MainHub;
using Content.Shared.GameTicking;
using Content.Shared.Roles;
using Content.Shared.Spawners.Components;
using Content.Shared.Spawners.EntitySystems;
using Content.Shared.Station.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// Where players come in on a sector round. Everyone comes in anew, in a fresh kit: nothing of last round's body is
/// kept. They come in at the job spawn points of the sector their side starts in
/// </summary>
public sealed partial class ST14SectorSpawnSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private ST14SectorSystem _sectors = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private StationSpawningSystem _stationSpawning = default!;

    private readonly List<EntityCoordinates> _points = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawningEvent>(OnPlayerSpawning, before: new[] { typeof(SpawnPointSystem) });
    }

    private void OnPlayerSpawning(PlayerSpawningEvent args)
    {
        // players of a round that is starting spawn before it counts as in the round, on a sector round they come here too
        if (args.SpawnResult != null || _ticker.RunLevel != GameRunLevel.InRound && _sectors.Planet == null || args.Job == null)
            return;

        var side = SideOfJob(args.Job.Value);

        var start = _sectors.StartOf(side);
        var map = start >= 0 && _sectors.LoadedMaps.TryGetValue(start, out var uid) ? uid : (EntityUid?) null;

        // only maps that lay out spawn points for the job take part, every other map keeps the stock rule
        // a job no map lays out points for, like the medic, starts with the others of its side
        if (!FindPoints(args, map, false) && !FindPoints(args, map, true) &&
            (map == null || !FindPoints(args, null, false) && !FindPoints(args, null, true)))
        {
            return;
        }

        args.SpawnResult = _stationSpawning.SpawnPlayerMob(_random.Pick(_points), args.Job, args.HumanoidCharacterProfile, args.Station);
    }

    private bool FindPoints(PlayerSpawningEvent args, EntityUid? map, bool anyOfSide)
    {
        _points.Clear();
        var side = SideOfJob(args.Job!.Value);
        var query = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var point, out var xform))
        {
            if (point.SpawnType != SpawnPointType.Job || point.Job is not { } job)
                continue;

            if (anyOfSide ? SideOfJob(job) != side : job != args.Job)
                continue;

            if (map != null && xform.MapUid != map)
                continue;

            if (args.Station != null && _station.GetOwningStation(uid, xform) != args.Station)
                continue;

            _points.Add(xform.Coordinates);
        }

        return _points.Count > 0;
    }

    private ST14GalaxyFaction SideOfJob(ProtoId<JobPrototype> job)
    {
        return _prototype.TryIndex(ST14GalaxyWarRules.BugTheme, out var bugs) && bugs.Jobs.Contains(job)
            ? ST14GalaxyFaction.Arachnid
            : ST14GalaxyFaction.Federation;
    }
}
