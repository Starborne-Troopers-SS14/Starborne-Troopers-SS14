using System.Numerics;
using System.Threading.Tasks;
using Content.Server._ST14.Sectors.Generator;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Sandstorm;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ZLevels.Core.EntitySystems;
using Content.Shared.Decals;
using Robust.Shared.Enums;
using Robust.Shared.GameStates;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// The map of the ground. It is read off a sector once, when somebody first looks at it: the sector as the round found it.
/// Nothing that moves is on it, a building of the engineers is no more than something solid, and an arch over the way
/// into a cave looks like the rest of the mountain
/// </summary>
public sealed partial class ST14BattleMapSystem
{
    /// <summary>
    /// What the small things on the ground are, by the category a mapper finds them in
    /// </summary>
    private static readonly Dictionary<string, ST14SurfaceCover> CoverCategories = new()
    {
        ["ST14DecalsSand"] = ST14SurfaceCover.Drift,
        ["ST14DecalsCracks"] = ST14SurfaceCover.Crack,
        ["ST14DecalsRocks"] = ST14SurfaceCover.Stone,
        ["ST14DecalsPlants"] = ST14SurfaceCover.Green,
    };

    [Dependency] private ChunkEntitySystem _chunks = default!;
    [Dependency] private FixtureSystem _fixtures = default!;
    [Dependency] private ST14SharedZLevelsSystem _zLevels = default!;

    [Dependency] private EntityQuery<DecalChunkComponent> _decalQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    /// The sectors read this round, ready to be sent. The last part of the work is done beside the game
    /// </summary>
    private readonly Dictionary<int, Task<(byte[] Ground, float Dark)>> _surfaces = new();
    private readonly List<(ICommonSession Session, int Cell)> _surfacesWanted = new();

    /// <summary>
    /// What a decal covers: how much of the ground, and where the middle of that is from its corner, in tiles
    /// </summary>
    private readonly Dictionary<string, (ST14SurfaceCover Cover, Vector2 Middle, float Area)?> _decalCovers = new();

    private void InitializeSurface()
    {
        SubscribeNetworkEvent<ST14BattleMapTerrainRequestEvent>(OnTerrainRequest);
    }

    private void ClearSurface()
    {
        _surfaces.Clear();
        _surfacesWanted.Clear();
        _decalCovers.Clear();
    }

    private void OnTerrainRequest(ST14BattleMapTerrainRequestEvent ev, EntitySessionEventArgs args)
    {
        var wanted = (args.SenderSession, ev.Cell);
        if (!_viewers.ContainsKey(args.SenderSession) || !_sectors.LoadedMaps.TryGetValue(ev.Cell, out var map) || _surfacesWanted.Contains(wanted))
            return;

        if (!_surfaces.ContainsKey(ev.Cell))
            _surfaces[ev.Cell] = ReadSurface(map);

        _surfacesWanted.Add(wanted);
    }

    private void UpdateSurface()
    {
        for (var i = _surfacesWanted.Count - 1; i >= 0; i--)
        {
            var (session, cell) = _surfacesWanted[i];
            var surface = _surfaces[cell];
            if (!surface.IsCompleted)
                continue;

            _surfacesWanted.RemoveAt(i);
            if (session.Status == SessionStatus.Disconnected)
                continue;

            if (!surface.IsCompletedSuccessfully)
            {
                Log.Error($"The battle map of sector {cell} could not be drawn: {surface.Exception}");
                continue;
            }

            var (ground, dark) = surface.GetAwaiter().GetResult();
            RaiseNetworkEvent(new ST14BattleMapTerrainEvent(_ticker.RoundId, cell, ground, dark), session);
        }
    }

    internal Task<(byte[] Ground, float Dark)> ReadSurface(EntityUid map)
    {
        var draft = new ST14SurfaceDraft();
        var (floor, dark) = (0, 0f);
        if (_zLevels.TryGetLayerGrid(map, out var grid))
        {
            var tiles = _map.GetAllTilesEnumerator(grid.Value, grid.Value);
            while (tiles.MoveNext(out var tile))
            {
                draft.AddFloor(tile.Value.GridIndices);
                floor++;
            }

            var things = Transform(grid.Value).ChildEnumerator;
            while (things.MoveNext(out var uid))
            {
                dark += Read(draft, uid);
            }

            foreach (var chunk in _chunks.GetChunks(grid.Value))
            {
                if (!_decalQuery.TryComp(chunk, out var decals))
                    continue;

                foreach (var decal in decals.Decals.Values)
                {
                    if (CoverOf(decal.Id) is { } cover)
                        draft.AddCover(cover.Cover, decal.Coordinates + cover.Middle, cover.Area);
                }
            }
        }

        return Task.Run(() => (draft.Finish().Pack(), dark / Math.Max(1, floor)));
    }

    /// <summary>
    /// Puts something that stands on the ground onto the map. Returns how many tiles of it are a hole or a pool of tar,
    /// those only show in the colour of the whole sector
    /// </summary>
    private float Read(ST14SurfaceDraft draft, EntityUid uid)
    {
        var xform = Transform(uid);
        if (!xform.Anchored || Prototype(uid)?.ID is not { } id || HasComp<ST14SandstormWallComponent>(uid))
            return 0f;

        var tile = new Vector2i((int) MathF.Floor(xform.LocalPosition.X), (int) MathF.Floor(xform.LocalPosition.Y));
        if (HasComp<ST14CavePassageComponent>(uid))
        {
            // the pieces it was cut out of: people have to find the caves by themselves
            draft.AddCliff(ST14SurfaceDraft.Face, tile);
            draft.AddCliff(ST14SurfaceDraft.Face, tile + new Vector2i(2, 0));
            return 0f;
        }

        // what the generator lays is known by its drawing, as long as nobody has turned it
        var known = xform.LocalRotation.EqualsApprox(Angle.Zero);
        if (known && draft.AddCliff(id, tile))
            return 0f;

        if (!_physicsQuery.TryComp(uid, out var body) || body.BodyType != BodyType.Static || !body.CanCollide || !body.Hard)
            return ST14SectorShapes.TryGet(id, out var hole) ? hole.Drawn.Area : 0f;

        if (!known || !draft.AddRock(id, tile))
            AddHitboxes(draft, uid, tile, new Robust.Shared.Physics.Transform(xform.LocalPosition, xform.LocalRotation));

        return 0f;
    }

    /// <summary>
    /// Anything else that is solid: the tile it stands on and what its hitboxes cover beyond that
    /// </summary>
    private void AddHitboxes(ST14SurfaceDraft draft, EntityUid uid, Vector2i tile, Robust.Shared.Physics.Transform at)
    {
        const int perTile = ST14SurfaceSheet.PerTile;
        for (var i = 0; i < perTile * perTile; i++)
        {
            draft.AddSolid(tile.X * perTile + i % perTile, tile.Y * perTile + i / perTile);
        }

        if (!_fixturesQuery.TryComp(uid, out var fixtures))
            return;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            var box = fixture.Shape.ComputeAABB(at, 0);
            for (var y = (int) MathF.Floor(box.Bottom * perTile); y < box.Top * perTile; y++)
            {
                for (var x = (int) MathF.Floor(box.Left * perTile); x < box.Right * perTile; x++)
                {
                    if (_fixtures.TestPoint(fixture.Shape, at, new Vector2(x + 0.5f, y + 0.5f) / perTile))
                        draft.AddSolid(x, y);
                }
            }
        }
    }

    private (ST14SurfaceCover Cover, Vector2 Middle, float Area)? CoverOf(string decal)
    {
        if (_decalCovers.TryGetValue(decal, out var known))
            return known;

        // one a mapper laid that the generator does not know counts as half a tile
        if (!_prototype.TryIndex<DecalPrototype>(decal, out var proto) || proto.SpawnCategory is not { } category || !CoverCategories.TryGetValue(category, out var cover))
            return _decalCovers[decal] = null;

        return _decalCovers[decal] = ST14SectorShapes.TryGet(decal, out var shape) ? (cover, shape.Drawn.Middle, shape.Drawn.Area) : (cover, new Vector2(0.5f), 0.5f);
    }
}
