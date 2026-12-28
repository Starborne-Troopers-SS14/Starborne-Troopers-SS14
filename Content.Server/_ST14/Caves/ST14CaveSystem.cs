using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server._ST14.ZLevels.Core;
using Content.Server._ST14.ZLevels.Roof;
using Content.Server.Decals;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared._ST14.ZLevels.Core.Components;
using Content.Shared.Decals;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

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

    /// <summary>
    /// The light of a cave where nothing glows: enough to tell a wall from the floor, no more
    /// </summary>
    private static readonly Color Dusk = Color.FromHex("#B8B0A8");

    /// <summary>
    /// Tiles from the way out the light of day falls onto
    /// </summary>
    private static readonly Box2i Daylight = new(0, 0, 3, 3);

    /// <summary>
    /// How often somebody looks whether it is day out there
    /// </summary>
    private static readonly TimeSpan LookOut = TimeSpan.FromSeconds(3);

    private TimeSpan _nextLook;

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedRoofSystem _roof = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        // the roofs of every level are drawn up anew whenever the levels are put together, also over the ways out
        SubscribeLocalEvent<ST14ZLevelMapNetworkUpdatedEvent>(OnLevelsUpdated, after: new[] { typeof(ST14ZLevelsRoofSystem) });
        SubscribeLocalEvent<ST14CavePassageComponent, MapInitEvent>(OnPassageInit);
    }

    private void OnLevelsUpdated(ST14ZLevelMapNetworkUpdatedEvent args)
    {
        var query = AllEntityQuery<ST14CavePassageComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var passage, out _))
        {
            LetDaylightIn((uid, passage), true);
        }
    }

    private void OnPassageInit(Entity<ST14CavePassageComponent> ent, ref MapInitEvent args)
    {
        LetDaylightIn(ent, true);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextLook)
            return;

        _nextLook = _timing.CurTime + LookOut;
        var query = EntityQueryEnumerator<ST14CavePassageComponent>();
        while (query.MoveNext(out var uid, out var passage))
        {
            LetDaylightIn((uid, passage), false);
        }
    }

    /// <summary>
    /// By day the light falls in through the way out of a cave: the ground does not cover it. By night it is darker out
    /// there than in here, then there is nothing to let in
    /// </summary>
    private void LetDaylightIn(Entity<ST14CavePassageComponent> ent, bool anew)
    {
        var xform = Transform(ent);
        if (ent.Comp.Levels <= 0 || xform.GridUid is not { } uid || !TryComp<MapGridComponent>(uid, out var grid) || !TryComp<RoofComponent>(uid, out var roof))
            return;

        var day = !TryComp<MapLightComponent>(xform.MapUid, out var sky) || Brightness(sky.AmbientLightColor) > Brightness(Dusk);
        if (!anew && ent.Comp.Daylight == day)
            return;

        ent.Comp.Daylight = day;
        var tile = _map.TileIndicesFor(uid, grid, xform.Coordinates);
        for (var x = Daylight.Left; x <= Daylight.Right; x++)
        {
            for (var y = Daylight.Bottom; y <= Daylight.Top; y++)
            {
                _roof.SetRoof((uid, grid, roof), tile + new Vector2i(x, y), !day);
            }
        }
    }

    private static float Brightness(Color color)
    {
        return 0.3f * color.R + 0.59f * color.G + 0.11f * color.B;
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

        var roof = EnsureComp<RoofComponent>(level);
        roof.Color = Dusk;
        Dirty(level, roof);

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
