using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server._ST14.ZLevels.Core;
using Content.Server.Decals;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.Decals;
using Content.Shared.Light.Components;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Caves;

/// <summary>
/// Digs the caves of a sector and the first tunnels between them out of the level under it: their floors, walls and everything in them, as
/// <see cref="ST14CaveGenerator"/> laid it out, and the way back up in the place of every arch
/// </summary>
public sealed partial class ST14CaveSystem : EntitySystem
{
    /// <summary>
    /// What the level under a sector is filled with. Nobody stands in it
    /// </summary>
    public static readonly ProtoId<ContentTileDefinition> SolidRock = "ST14FloorCaveRock";

    /// <summary>
    /// What the names of everything the caves are made of begin with
    /// </summary>
    public const string Pieces = "ST14Cave";

    /// <summary>
    /// The level a cave lies on
    /// </summary>
    public const int Depth = ST14UndergroundSheet.Depth;

    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14ZLevelMapNetworkUpdatedEvent>(OnLevelsUpdated);
    }

    /// <summary>
    /// It is pitch dark in a cave, like under any roof. Sectors saved before 2026-12-30 have caves lit all over, they go
    /// dark when they are loaded
    /// </summary>
    private void OnLevelsUpdated(ST14ZLevelMapNetworkUpdatedEvent args)
    {
        var query = AllEntityQuery<ST14CavePassageComponent, TransformComponent>();
        while (query.MoveNext(out _, out var passage, out var xform))
        {
            if (passage.Levels <= 0 || !TryComp<RoofComponent>(xform.GridUid, out var roof) || roof.Color == Color.Black)
                continue;

            roof.Color = Color.Black;
            Dirty(xform.GridUid.Value, roof);
        }
    }

    /// <summary>
    /// The arches standing on a map, by the tiles of its ground they stand on
    /// </summary>
    public List<Vector2i> Entrances(EntityUid map)
    {
        var entrances = new List<Vector2i>();
        var query = AllEntityQuery<ST14CavePassageComponent, TransformComponent>();
        while (query.MoveNext(out _, out var passage, out var xform))
        {
            if (passage.Levels < 0 && xform.MapUid == map)
                entrances.Add(TileOf(xform));
        }

        return entrances.OrderBy(e => e.Y).ThenBy(e => e.X).ToList();
    }

    /// <summary>
    /// The arches no cave was dug behind, there was no room for one
    /// </summary>
    public static List<Vector2i> WithoutCave(IEnumerable<Vector2i> entrances, IEnumerable<ST14CavePlan> caves)
    {
        return entrances.Except(caves.SelectMany(cave => cave.Entrances)).ToList();
    }

    /// <summary>
    /// Turns arches into mere niches in the rock: whoever walked into one would be stuck in the ground
    /// </summary>
    public void Close(EntityUid map, IReadOnlyCollection<Vector2i> entrances)
    {
        if (entrances.Count == 0)
            return;

        Log.Warning($"No room for a cave behind the arches at {string.Join(" ", entrances)} of {ToPrettyString(map)}, they lead nowhere");
        var closed = new List<EntityUid>();
        var query = AllEntityQuery<ST14CavePassageComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var passage, out var xform))
        {
            if (passage.Levels < 0 && xform.MapUid == map && entrances.Contains(TileOf(xform)))
                closed.Add(uid);
        }

        foreach (var uid in closed)
        {
            RemComp<ST14CavePassageComponent>(uid);
        }
    }

    private Vector2i TileOf(TransformComponent xform)
    {
        var at = _transform.GetWorldPosition(xform);
        return new Vector2i((int) MathF.Floor(at.X), (int) MathF.Floor(at.Y));
    }

    /// <summary>
    /// Digs the caves and tunnels out of a level. The level is a map that is its own grid, filled with solid rock
    /// </summary>
    public void Build(EntityUid level, ST14UndergroundPlan plan)
    {
        if (plan.Caves.Count == 0 || !TryComp<MapGridComponent>(level, out var grid))
            return;

        _map.SetTiles(level, grid, plan.Floor.Select(f => (f.Key, new Tile(_tiles[f.Value.Tile].TileId, variant: f.Value.Variant))).ToList());
        foreach (var thing in plan.Entities)
        {
            SpawnAttachedTo(thing.Id, new EntityCoordinates(level, thing.Tile + new Vector2(0.5f) + thing.Shift));
        }

        foreach (var decal in plan.Decals)
        {
            var laid = new Decal(decal.Position, decal.Id, null, Angle.FromDegrees(90 * decal.Turn), decal.Layer, false);
            _decals.TryAddDecal(laid, new EntityCoordinates(level, decal.Position), out _);
        }
    }
}
