using System.Linq;
using System.Threading.Tasks;
using Content.Server._ST14.MainHub;
using Content.Server._ST14.Sectors.Generator;
using Content.Shared._ST14.Sectors;
using Content.Shared.GameTicking;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// The ground of the sectors nobody has fought over yet. Every one gets its own: what the generator lays out in the style
/// made for the terrain of the sector, or now and then a map a mapper drew for that terrain. Which of the two, and the
/// seed the generator starts from, follow from the war and the sector (<see cref="ST14GalaxyWarSystem.GroundSeed"/>), so
/// the ground is settled before anybody sets foot on it.
///
/// Thinking ground out takes up to a second or two. That is done beside the game, for the next battle as soon as its
/// sectors are known, so the start of a round does not wait for it
/// </summary>
public sealed partial class ST14SectorSystem
{
    private static readonly TimeSpan LookAheadEvery = TimeSpan.FromSeconds(1);

    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private ST14SectorGeneratorSystem _generator = default!;

    /// <summary>
    /// Ground thought out, or being thought out, for sectors about to load
    /// </summary>
    private readonly Dictionary<(ST14SectorStylePrototype Style, int Seed), Task<ST14SectorPlan>> _plans = new();

    private TimeSpan _nextLookAhead;

    /// <summary>
    /// What a sector starts from: the map drawn for its terrain when the lot fell on one, otherwise ground from the
    /// generator. The style is there beside a map too, for when the map does not load. With neither the sector is blank
    /// </summary>
    public (ResPath? Map, ST14SectorStylePrototype? Style, int Seed) GroundOf(string planet, int cell, int terrain)
    {
        var seed = _war.GroundSeed(planet, cell);
        var random = new System.Random(seed);

        var styles = _prototype.EnumeratePrototypes<ST14SectorStylePrototype>()
            .Where(s => s.Terrain == terrain)
            .OrderBy(s => s.ID, StringComparer.Ordinal)
            .ToList();
        var style = styles.Count > 0 ? styles[random.Next(styles.Count)] : null;

        var kind = _prototype.EnumeratePrototypes<ST14SectorTerrainPrototype>().FirstOrDefault(t => t.Index == terrain);
        if (kind is { Maps.Count: > 0 } && (style == null || random.NextSingle() < kind.MapChance))
            return (kind.Maps[random.Next(kind.Maps.Count)], style, seed);

        return (null, style, seed);
    }

    /// <summary>
    /// Between two rounds: thinks out the ground of the next battle, and drops what was thought out for sectors the
    /// command has turned away from
    /// </summary>
    private void LookAhead()
    {
        if (_ticker.RunLevel == GameRunLevel.InRound || _timing.RealTime < _nextLookAhead)
            return;

        _nextLookAhead = _timing.RealTime + LookAheadEvery;

        var cells = new List<int>();
        if (NextBattle(out var planet, out var target))
        {
            cells.Add(target);
            if (_war.StagingOf(planet) is >= 0 and var staging)
                cells.Add(staging);
        }

        var wanted = ThinkOut(planet, cells);
        foreach (var plan in _plans.Keys.Except(wanted).ToList())
        {
            _plans.Remove(plan);
        }
    }

    /// <summary>
    /// Starts thinking out the ground of every one of these sectors that needs it, all at the same time
    /// </summary>
    private HashSet<(ST14SectorStylePrototype Style, int Seed)> ThinkOut(string planet, IEnumerable<int> cells)
    {
        var wanted = new HashSet<(ST14SectorStylePrototype, int)>();
        if (!_war.TryGetWar(planet, out var war, out _))
            return wanted;

        foreach (var cell in cells)
        {
            if (HasSave(planet, cell) || GroundOf(planet, cell, war.Cells[cell].Terrain) is not { Map: null, Style: { } style } ground)
                continue;

            wanted.Add((style, ground.Seed));
            ThinkOut(style, ground.Seed);
        }

        return wanted;
    }

    private Task<ST14SectorPlan> ThinkOut(ST14SectorStylePrototype style, int seed)
    {
        if (!_plans.TryGetValue((style, seed), out var plan))
            _plans[(style, seed)] = plan = Task.Run(() => ST14SectorGenerator.Generate(style, seed));

        return plan;
    }

    /// <summary>
    /// The map of a sector nobody has fought over yet. There always is one: without ground of its own the sector is the
    /// blank hexagon, and the round goes on
    /// </summary>
    private (Entity<MapComponent> Map, ST14SectorPlan? Plan) FreshMap(string planet, int cell, int terrain)
    {
        var (file, style, seed) = GroundOf(planet, cell, terrain);
        if (file is { } path)
        {
            if (_mapLoader.TryLoadMap(path, out var drawn, out _, new DeserializationOptions { InitializeMaps = true }))
            {
                Log.Info($"Sector {cell} of {planet} is new: the map {path}");
                return (drawn.Value, null);
            }

            Log.Error($"The sector map {path} does not load");
        }

        ST14SectorPlan? plan = null;
        if (style == null)
        {
            Log.Error($"Terrain {terrain} has no style of the sector generator, sector {cell} of {planet} is blank");
        }
        else
        {
            try
            {
                plan = ThinkOut(style, seed).GetAwaiter().GetResult();
                Log.Info($"Sector {cell} of {planet} is new: ground in the style {style.ID} from the seed {seed}");
            }
            catch (Exception e)
            {
                Log.Error($"The generator failed on the style {style.ID}, seed {seed}, sector {cell} of {planet} is blank: {e}");
            }
        }

        var map = _map.CreateMap(out var id, runMapInit: false);
        if (plan != null)
            _generator.Build(map, plan);
        else
            _generator.BuildBlank(map);

        _map.InitializeMap(id);
        return ((map, Comp<MapComponent>(map)), plan);
    }

    /// <summary>
    /// A sector keeps its save from its first battle on, and is never new again until the war starts over
    /// </summary>
    public bool HasSave(string planet, int cell)
    {
        return _zSave.HasSave(LevelsFolder(planet, cell)) || _resources.UserData.Exists(SavePath(planet, cell));
    }
}
