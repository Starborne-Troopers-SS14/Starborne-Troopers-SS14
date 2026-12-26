using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.Sectors;
using Content.Shared.CombatMode;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Caves;

/// <summary>
/// The hive digging by itself: one tunnel after another, until all of its caves are joined. Some workers come up out of
/// the ground where the tunnel goes on, dig, and go back into the ground when it is through. Killed ones are replaced
/// after a while, as long as a queen lives on the level: that is how troopers stop the digging for good
/// </summary>
public sealed partial class ST14TunnelSystem
{
    private static readonly EntProtoId Worker = "ST14MobBugWorker";
    private static readonly ProtoId<ST14SectorSettingsPrototype> Settings = "Default";
    private static readonly SoundSpecifier Emerges = new SoundCollectionSpecifier("ST14BugEmerge", AudioParams.Default.WithVolume(-3).WithMaxDistance(20));
    private static readonly SoundSpecifier Burrows = new SoundPathSpecifier("/Audio/_ST14/Mobs/Bugs/burrow.ogg", AudioParams.Default.WithVolume(-1).WithMaxDistance(20));

    /// <summary>
    /// How often the hive looks after its tunnels
    /// </summary>
    private static readonly TimeSpan SiteInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the hive rests between two tunnels, and how long it takes until another worker comes for a dead one
    /// </summary>
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan Replacement = TimeSpan.FromSeconds(75);

    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(0.4);

    /// <summary>
    /// How near to its place a worker digs, how long it tries to get there when somebody stands in its way, and how far it
    /// can be from there before it goes back into the ground
    /// </summary>
    private const float AtPlace = 0.35f;
    private const float Strays = 7f;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);

    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private RotateToFaceSystem _rotate = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;

    private readonly HashSet<Entity<MobStateComponent>> _near = new();
    private TimeSpan _nextSites;

    private void InitializeWorkers()
    {
        // what a mob means to do counts only in the tick it was told so, that has to be before it moves
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));

        SubscribeLocalEvent<ST14TunnelWorkerComponent, MapInitEvent>(OnWorkerInit);
    }

    private void OnWorkerInit(Entity<ST14TunnelWorkerComponent> ent, ref MapInitEvent args)
    {
        // it can only bite in earnest
        if (TryComp<CombatModeComponent>(ent, out var combat))
            _combat.SetInCombatMode(ent, true, combat);
    }

    private void UpdateWorkers()
    {
        var now = _timing.CurTime;
        if (now >= _nextSites)
        {
            _nextSites = now + SiteInterval;
            var levels = EntityQueryEnumerator<ST14TunnelsComponent>();
            while (levels.MoveNext(out var uid, out var tunnels))
            {
                UpdateSite((uid, tunnels));
            }
        }

        var workers = EntityQueryEnumerator<ST14TunnelWorkerComponent, InputMoverComponent>();
        while (workers.MoveNext(out var uid, out var worker, out var mover))
        {
            if (!_mobState.IsAlive(uid))
                continue;

            if (LevelOf(uid) is not { } level || worker.Tunnel is not { } tunnel || level.Comp.Current != tunnel || tunnel.Done)
            {
                GoBack((uid, worker));
                continue;
            }

            Work((uid, worker, mover), level, tunnel);
        }
    }

    #region Where the hive digs

    private void UpdateSite(Entity<ST14TunnelsComponent> level)
    {
        var tunnels = level.Comp;
        var now = _timing.CurTime;
        if (tunnels.Tunnels.All(t => t.Done))
            return;

        var settings = _prototype.Index(Settings);
        tunnels.Next ??= now + settings.TunnelDelay;
        if (tunnels.Current == null && now < tunnels.Next)
            return;

        // without a queen nobody digs any more
        var queens = Queens(level);
        if (queens.Count == 0)
        {
            tunnels.Current = null;
            return;
        }

        if (tunnels.Current is { } digging && PlacesOf(digging).Count + tunnels.Wanted < settings.TunnelWorkers)
        {
            // one was killed, or is gone for some other reason: after a while there comes another
            tunnels.Wanted++;
            tunnels.Next = now + Replacement;
        }

        if (now < tunnels.Next || tunnels.Current != null && tunnels.Wanted <= 0)
            return;

        if (tunnels.Current == null)
        {
            if (Choose(level, queens) is not { } next)
            {
                tunnels.Next = now + Rest;
                return;
            }

            PassOpen(GroundOf(level), next);
            if (next.Done)
                return;

            tunnels.Current = next;
            tunnels.Wanted = settings.TunnelWorkers;
            TellHive(level, Loc.GetString("st14-tunnel-hive-digs", ("from", CaveNameOf(tunnels.Caves[next.From])), ("to", CaveNameOf(tunnels.Caves[next.To]))));
        }

        ComeUp(level, tunnels.Current, settings.TunnelWorkers);
        tunnels.Wanted--;
        tunnels.Next = now + TimeSpan.FromSeconds(_random.NextFloat(1f, 2.5f));
    }

    /// <summary>
    /// Where the living queens of a level sit
    /// </summary>
    private List<Vector2> Queens(EntityUid level)
    {
        var seats = new List<Vector2>();
        var queens = EntityQueryEnumerator<ST14HiveQueenComponent, TransformComponent>();
        while (queens.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid == level && !_mobState.IsDead(uid))
                seats.Add(_transform.GetWorldPosition(xform));
        }

        return seats;
    }

    /// <summary>
    /// The tunnel to dig next, begun at the end the hive can get to: first out of the caves of the queens, the shorter ones
    /// first, and those last that only spare a detour
    /// </summary>
    private ST14Tunnel? Choose(Entity<ST14TunnelsComponent> level, List<Vector2> queens)
    {
        const float seat = 4f;
        var ground = GroundOf(level);
        var caves = level.Comp.Caves;
        var numbers = caves.Select(c => ground.CaveAt(ST14SectorLayout.Tile(c))).ToList();
        var homes = Enumerable.Range(0, caves.Count).Where(i => queens.Any(q => (q - caves[i]).Length() < seat)).ToHashSet();
        var reached = queens.Select(ground.CaveNear).ToHashSet();
        var next = level.Comp.Tunnels
            .Where(t => !t.Done && (reached.Contains(numbers[t.From]) || reached.Contains(numbers[t.To])))
            .OrderBy(t => numbers[t.From] == numbers[t.To])
            .ThenByDescending(t => homes.Contains(t.From) || homes.Contains(t.To))
            .ThenBy(t => t.Way.Count - t.Dug)
            .FirstOrDefault();

        if (next is not { Dug: 0 } || reached.Contains(numbers[next.From]) && (homes.Contains(next.From) || !homes.Contains(next.To)))
            return next;

        // from the other end
        (next.From, next.To) = (next.To, next.From);
        next.Way.Reverse();
        return next;
    }

    /// <summary>
    /// The place of a worker at the end of a tunnel, some tiles to the side of its middle
    /// </summary>
    private static Vector2 PlaceAt(ST14Tunnel tunnel, float side)
    {
        const float ahead = 0.4f;
        var at = tunnel.Way[tunnel.Dug];
        var along = Vector2.Normalize(tunnel.Way[tunnel.Dug + 1] - at);
        return at + along * ahead + new Vector2(-along.Y, along.X) * side;
    }

    /// <summary>
    /// The places of the living workers of a tunnel, see <see cref="PlaceAt"/>
    /// </summary>
    private List<float> PlacesOf(ST14Tunnel tunnel)
    {
        var places = new List<float>();
        var workers = EntityQueryEnumerator<ST14TunnelWorkerComponent>();
        while (workers.MoveNext(out var uid, out var worker))
        {
            if (worker.Tunnel == tunnel && _mobState.IsAlive(uid))
                places.Add(worker.Side);
        }

        return places;
    }

    private void ComeUp(Entity<ST14TunnelsComponent> level, ST14Tunnel tunnel, int count)
    {
        // side by side, the first free place
        const float apart = 1.45f;
        var taken = PlacesOf(tunnel);
        var side = Enumerable.Range(0, count).Select(i => (i - (count - 1) / 2f) * apart).Where(s => taken.All(t => MathF.Abs(t - s) > 0.1f)).FirstOrDefault();
        var ground = GroundOf(level);
        var place = PlaceAt(tunnel, side);
        if (!ground.IsFloor(ST14SectorLayout.Tile(place)))
            place = tunnel.Way[tunnel.Dug];

        var at = new EntityCoordinates(level, place);
        var bug = SpawnAttachedTo(Worker, at);
        var worker = EnsureComp<ST14TunnelWorkerComponent>(bug);
        worker.Tunnel = tunnel;
        worker.Side = side;
        worker.Next = _timing.CurTime + worker.Swing;
        _transform.SetWorldRotation(bug, Angle.FromWorldVec(tunnel.Way[tunnel.Dug + 1] - tunnel.Way[tunnel.Dug]));
        _audio.PlayPvs(Emerges, at);
        ShowDigging(at, Vector2.UnitY, true);
    }

    private void GoBack(Entity<ST14TunnelWorkerComponent> ent)
    {
        // not all at once
        var now = _timing.CurTime;
        ent.Comp.Leaves ??= now + TimeSpan.FromSeconds(_random.NextFloat(0.5f, 3f));
        if (now < ent.Comp.Leaves)
            return;

        var at = Transform(ent).Coordinates;
        _audio.PlayPvs(Burrows, at);
        ShowDigging(at, Vector2.UnitY, true);
        QueueDel(ent);
    }

    #endregion

    #region A worker

    private void Work(Entity<ST14TunnelWorkerComponent, InputMoverComponent> ent, Entity<ST14TunnelsComponent> level, ST14Tunnel tunnel)
    {
        var (uid, worker, _) = ent;
        var now = _timing.CurTime;
        if (now >= worker.NextLook)
        {
            worker.NextLook = now + LookInterval;
            worker.Bites = Bite((uid, worker));
        }

        if (worker.Bites)
        {
            Walk(ent, Vector2.Zero);
            return;
        }

        var place = PlaceAt(tunnel, worker.Side);
        var way = place - PositionOf(uid);
        var off = way.Length();
        if (off > Strays)
        {
            // somebody dragged it away: it goes back into the ground, and another one comes up at the right place
            worker.Tunnel = null;
            level.Comp.Wanted++;
            level.Comp.Next = now + Patience;
            return;
        }

        if (off < worker.Nearest - 0.05f)
        {
            worker.Nearest = off;
            worker.Tries = now + Patience;
        }

        if (off > AtPlace && now < worker.Tries)
        {
            Walk(ent, way);
            return;
        }

        Walk(ent, Vector2.Zero);
        if (now < worker.Next)
            return;

        worker.Next = now + worker.Swing * _random.NextFloat(0.85f, 1.15f);
        var ahead = Vector2.Normalize(tunnel.Way[tunnel.Dug + 1] - tunnel.Way[tunnel.Dug]);
        _rotate.TryFaceAngle(uid, Angle.FromWorldVec(ahead));
        Strike(uid, level, ahead);
        if (++worker.Done < worker.Swings)
            return;

        worker.Done = 0;
        DigOn(level, tunnel);

        // everybody goes on to the new end
        var others = EntityQueryEnumerator<ST14TunnelWorkerComponent>();
        while (others.MoveNext(out _, out var other))
        {
            if (other.Tunnel != tunnel)
                continue;

            other.Nearest = float.MaxValue;
            other.Tries = now + Patience;
        }
    }

    /// <summary>
    /// Digs the next stretch of a tunnel
    /// </summary>
    public void DigOn(Entity<ST14TunnelsComponent> level, ST14Tunnel tunnel)
    {
        if (tunnel.Done)
            return;

        var ground = GroundOf(level);
        if (Dig(level, tunnel.Way[tunnel.Dug], tunnel.Way[tunnel.Dug + 1]) != null || ground.Refusal == ST14DigRefusal.Open)
        {
            tunnel.Dug++;
            PassOpen(ground, tunnel);
        }
        else
        {
            Log.Warning($"The tunnel from cave {tunnel.From} to {tunnel.To} of {ToPrettyString(level)} gets stuck at {tunnel.Way[tunnel.Dug]}, the hive gives it up");
            tunnel.Dug = tunnel.Way.Count - 1;
        }

        if (!tunnel.Done)
            return;

        level.Comp.Current = null;
        level.Comp.Wanted = 0;
        level.Comp.Next = _timing.CurTime + Rest;
    }

    /// <summary>
    /// What is open already, because it lies in a cave or somebody else has dug there, is passed by
    /// </summary>
    private static void PassOpen(ST14TunnelGround ground, ST14Tunnel tunnel)
    {
        while (!tunnel.Done && !ground.IsShut(tunnel.Way[tunnel.Dug], tunnel.Way[tunnel.Dug + 1]))
        {
            tunnel.Dug++;
        }
    }

    /// <summary>
    /// Bites the nearest stranger within reach, if there is one
    /// </summary>
    private bool Bite(Entity<ST14TunnelWorkerComponent> ent)
    {
        _near.Clear();
        _lookup.GetEntitiesInRange(Transform(ent).Coordinates, ent.Comp.Reach, _near);
        var at = PositionOf(ent);
        var victim = _near
            .Where(m => m.Owner != ent.Owner && _mobState.IsAlive(m, m) && !HasComp<ST14HiveMemberComponent>(m) && !HasComp<ST14HiveQueenComponent>(m))
            .OrderBy(m => (PositionOf(m) - at).LengthSquared())
            .Select(m => (EntityUid?) m.Owner)
            .FirstOrDefault();

        if (victim is not { } target || !TryComp<MeleeWeaponComponent>(ent, out var claws))
            return false;

        _rotate.TryFaceCoordinates(ent, PositionOf(target));
        _melee.AttemptLightAttack(ent, ent, claws, target);
        return true;
    }

    /// <summary>
    /// Goes some way, or stands still
    /// </summary>
    private void Walk(Entity<ST14TunnelWorkerComponent, InputMoverComponent> ent, Vector2 way)
    {
        var (uid, worker, mover) = ent;
        var moves = way != Vector2.Zero;
        mover.CurTickSprintMovement = moves ? (-_mover.GetParentGridAngle(mover)).RotateVec(Vector2.Normalize(way)) : Vector2.Zero;
        mover.LastInputTick = _timing.CurTick;
        mover.LastInputSubTick = ushort.MaxValue;
        if (worker.Moves == moves)
            return;

        worker.Moves = moves;
        var ev = new SpriteMoveEvent(moves);
        RaiseLocalEvent(uid, ref ev);
    }

    #endregion
}
