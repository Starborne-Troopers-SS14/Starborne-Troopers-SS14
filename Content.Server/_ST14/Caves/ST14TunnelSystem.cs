using System.Linq;
using System.Numerics;
using Content.Server._ST14.Hive;
using Content.Server._ST14.Sectors;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Server.Chat.Managers;
using Content.Server.Decals;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.Sectors;
using Content.Shared.Camera;
using Content.Shared.Chat;
using Content.Shared.Decals;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Caves;

/// <summary>
/// The tunnels between the caves of the hive. One or two are there from the beginning, the others the hive digs itself
/// (the .Workers part), and the bugs of the players can dig wherever they like (the .Diggers part). They are real ways
/// through the rock on the level under the sector: whoever gets into a cave gets into them, the troopers too
/// </summary>
public sealed partial class ST14TunnelSystem : EntitySystem
{
    private static readonly SoundSpecifier Scrape = new SoundCollectionSpecifier("ST14BugDigScrape", AudioParams.Default.WithVolume(-7).WithMaxDistance(18).WithVariation(0.08f));
    private static readonly SoundSpecifier Crumble = new SoundCollectionSpecifier("ST14BugDigCrumble", AudioParams.Default.WithVolume(3).WithMaxDistance(24).WithVariation(0.06f));
    private static readonly SoundSpecifier Through = new SoundCollectionSpecifier("ST14BugDigThrough", AudioParams.Default.WithVolume(5).WithMaxDistance(45));

    /// <summary>
    /// The arc a claw draws over the rock
    /// </summary>
    private const string Claw = "WeaponArcClaw";

    [Dependency] private IChatManager _chat = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14HiveSystem _hive = default!;
    [Dependency] private ST14SectorSystem _sectors = default!;

    public override void Initialize()
    {
        base.Initialize();

        InitializeDiggers();
        InitializeWorkers();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        UpdateDiggers();
        UpdateWorkers();
    }

    /// <summary>
    /// Tells a new level which tunnels there can be in it, and which of them have been dug
    /// </summary>
    public void Settle(EntityUid level, ST14UndergroundPlan under, ST14TunnelNetwork network, IReadOnlyCollection<ST14TunnelRoute> dug)
    {
        var tunnels = EnsureComp<ST14TunnelsComponent>(level);
        tunnels.Seed = network.Seed;
        tunnels.Wall = under.Wall;
        tunnels.Caves = under.Caves.Select(c => c.Queen).ToList();
        tunnels.Tunnels = network.Routes
            .Select(r => new ST14Tunnel { From = r.From, To = r.To, Way = r.Way.ToList(), Dug = dug.Contains(r) ? r.Way.Count - 1 : 0 })
            .ToList();
        tunnels.Current = null;
        tunnels.Ground = null;
    }

    /// <summary>
    /// Reads a level while it is loaded, so nobody has to wait for that when the first bug digs
    /// </summary>
    public void Prepare(EntityUid level)
    {
        if (TryComp<ST14TunnelsComponent>(level, out var tunnels))
            GroundOf((level, tunnels));
    }

    /// <summary>
    /// The level somebody can dig in who is on this map
    /// </summary>
    private Entity<ST14TunnelsComponent>? LevelOf(EntityUid uid)
    {
        return Transform(uid).MapUid is { } map && TryComp<ST14TunnelsComponent>(map, out var tunnels) ? (map, tunnels) : null;
    }

    private Vector2 PositionOf(EntityUid uid)
    {
        return _transform.GetWorldPosition(uid);
    }

    #region Digging

    /// <summary>
    /// What is rock and what is open on a level. Read off it the first time, from then on whoever digs keeps it up
    /// </summary>
    private ST14TunnelGround GroundOf(Entity<ST14TunnelsComponent> level)
    {
        if (level.Comp.Ground is { } known)
            return known;

        var grid = Comp<MapGridComponent>(level);
        var rock = _tiles[ST14CaveSystem.SolidRock.Id].TileId;
        var floor = new List<(Vector2i, string)>();
        var tiles = _map.GetAllTiles(level, grid);
        while (tiles.MoveNext(out var tile))
        {
            if (tile.Value.Tile.TypeId != rock)
                floor.Add((tile.Value.GridIndices, _tiles[tile.Value.Tile.TypeId].ID));
        }

        var things = new List<ST14PlannedEntity>();
        var children = Transform(level).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (MetaData(child).EntityPrototype?.ID is { } id && id.StartsWith(ST14CaveSystem.Pieces, StringComparison.Ordinal))
                things.Add(ThingAt(child, id));
        }

        return level.Comp.Ground = ST14TunnelGround.Read(level.Comp.Seed, level.Comp.Wall, floor, things);
    }

    private ST14PlannedEntity ThingAt(EntityUid uid, string id)
    {
        var position = Transform(uid).LocalPosition;
        var tile = ST14SectorLayout.Tile(position);
        return new ST14PlannedEntity(id, tile) { Shift = position - (Vector2) tile - new Vector2(0.5f) };
    }

    /// <summary>
    /// Digs a stretch of a tunnel. Null when nothing gave way, the ground knows why
    /// </summary>
    private ST14DugOut? Dig(Entity<ST14TunnelsComponent> level, Vector2 from, Vector2 to, float clears = ST14TunnelGround.Core)
    {
        var ground = GroundOf(level);
        var before = level.Comp.Caves.Select(c => ground.CaveAt(ST14SectorLayout.Tile(c))).ToList();
        if (ground.Dig(from, to, clears: clears) is not { } dug)
            return null;

        ground.Litter(dug);
        GiveWay(level, dug, from, to);
        if (dug.Joined.Count > 1)
            TellJoined(level, dug, before, to);

        return dug;
    }

    private void GiveWay(Entity<ST14TunnelsComponent> level, ST14DugOut dug, Vector2 from, Vector2 to)
    {
        Change(level, dug);
        var at = new EntityCoordinates(level, to);
        ShowDigging(at, to - from, true);
        _audio.PlayPvs(Crumble, at);
    }

    /// <summary>
    /// Lays the walls and the floor around a stretch anew
    /// </summary>
    private void Change(Entity<ST14TunnelsComponent> level, ST14DugOut dug)
    {
        var grid = Comp<MapGridComponent>(level);
        _map.SetTiles(level, grid, dug.Floor.Select(f => (f.Tile, new Tile(_tiles[f.Floor.Tile].TileId, variant: f.Floor.Variant))).ToList());

        var gone = new List<EntityUid>();
        foreach (var tile in dug.WallsGone)
        {
            gone.AddRange(Anchored((level, grid), tile, (_, id) => id.StartsWith(ST14CaveGenerator.WallPiece, StringComparison.Ordinal)));
        }

        foreach (var thing in dug.ThingsGone)
        {
            gone.AddRange(Anchored((level, grid), thing.Tile, (uid, id) => id == thing.Id && (ThingAt(uid, id).Shift - thing.Shift).Length() < 0.05f).Take(1));
        }

        foreach (var thing in dug.Walls.Concat(dug.Things))
        {
            SpawnAttachedTo(thing.Id, new EntityCoordinates(level, thing.Tile + new Vector2(0.5f) + thing.Shift));
        }

        foreach (var uid in gone)
        {
            Del(uid);
        }

        foreach (var decal in dug.DecalsGone)
        {
            foreach (var (index, _) in _decals.GetDecalsInRange(level, decal.Position + new Vector2(0.5f), 0.05f, d => d.Id == decal.Id).Take(1))
            {
                _decals.RemoveDecal(level, index);
            }
        }

        foreach (var decal in dug.Decals)
        {
            _decals.TryAddDecal(new Decal(decal.Position, decal.Id, null, Angle.Zero, decal.Layer, false), new EntityCoordinates(level, decal.Position), out _);
        }

        if (dug.Part is not { } part)
            return;

        var ev = new ST14RockGaveWayEvent(level, part);
        RaiseLocalEvent(ref ev);
    }

    private IEnumerable<EntityUid> Anchored(Entity<MapGridComponent> grid, Vector2i tile, Func<EntityUid, string, bool> match)
    {
        var anchored = _map.GetAnchoredEntities(grid, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (MetaData(uid.Value).EntityPrototype?.ID is { } id && match(uid.Value, id))
                yield return uid.Value;
        }
    }

    /// <summary>
    /// A blow at the rock ahead: the bug lunges at it, it scrapes, and a few stones fly
    /// </summary>
    private void Strike(EntityUid uid, Entity<ST14TunnelsComponent> level, Vector2 way)
    {
        const float ahead = 1.1f;
        _melee.DoLunge(uid, uid, Angle.FromDegrees(60), way, Claw, predicted: false);
        _audio.PlayPvs(Scrape, uid);
        ShowDigging(new EntityCoordinates(level, PositionOf(uid) + way * ahead), way, false);
    }

    private void ShowDigging(EntityCoordinates at, Vector2 way, bool falls)
    {
        RaiseNetworkEvent(new ST14DigEffectEvent(GetNetCoordinates(at), way, falls), Filter.Pvs(at, entityMan: EntityManager));
    }

    #endregion

    #region What the hive hears of it

    /// <summary>
    /// Two parts of the hive have found together: the ground shakes, and every bug of the sector hears which they are
    /// </summary>
    private void TellJoined(Entity<ST14TunnelsComponent> level, ST14DugOut dug, List<int> before, Vector2 at)
    {
        const float shakes = 14f;
        _audio.PlayPvs(Through, new EntityCoordinates(level, at));
        var near = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (near.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid == level.Owner && PositionOf(uid) - at is var way && way.Length() < shakes)
                _recoil.KickCamera(uid, (way.LengthSquared() > 0.01f ? Vector2.Normalize(way) : Vector2.UnitY) * (1f - way.Length() / shakes));
        }

        // the nearest cave on either side of the last wall
        var sides = dug.Joined
            .Select(number => Enumerable.Range(0, before.Count).Where(i => before[i] == number).Select(i => level.Comp.Caves[i]).OrderBy(c => (c - at).Length()).ToList())
            .Where(caves => caves.Count > 0)
            .Select(caves => WayTo(ST14SectorGeometry.Center, caves[0]))
            .ToList();

        if (sides.Count < 2)
            return;

        TellHive(level, sides[0] == sides[1]
            ? Loc.GetString("st14-tunnel-joined-same")
            : Loc.GetString("st14-tunnel-joined", ("first", CaveName(sides[0])), ("second", CaveName(sides[1]))));
    }

    private void TellHive(EntityUid level, string message)
    {
        var channel = _prototype.Index(SharedST14HiveSystem.HiveChannel);
        var wrapped = Loc.GetString("st14-tunnel-hive-message", ("color", channel.Color), ("channel", channel.LocalizedName), ("message", message));
        var cell = _sectors.CellOf(level);
        var bugs = EntityQueryEnumerator<ST14HiveMemberComponent, ActorComponent, TransformComponent>();
        while (bugs.MoveNext(out _, out _, out var actor, out var xform))
        {
            if (xform.MapUid == level || cell >= 0 && xform.MapUid is { } map && _sectors.CellOf(map) == cell)
                _chat.ChatMessageToOne(ChatChannel.Radio, message, wrapped, default, false, actor.PlayerSession.Channel);
        }
    }

    /// <summary>
    /// The direction from one place to another, a number from 0 for the east on, counter-clockwise. The texts are numbered
    /// the same way
    /// </summary>
    private static int WayTo(Vector2 from, Vector2 to)
    {
        var way = to - from;
        return (int) MathF.Round(MathF.Atan2(way.Y, way.X) / (MathF.PI / 4f) + 8f) % 8;
    }

    private string CaveName(int side)
    {
        return Loc.GetString($"st14-tunnel-cave-{side}");
    }

    /// <summary>
    /// The name of a cave as it stands after "from the ... cave" and "to the ... cave"
    /// </summary>
    private string CaveNameOf(Vector2 cave)
    {
        return Loc.GetString($"st14-tunnel-cave-of-{WayTo(ST14SectorGeometry.Center, cave)}");
    }

    #endregion
}
