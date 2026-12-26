using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Content.Shared._ST14.Caves;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Actions;
using Content.Shared.Mobs;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Physics.Components;

namespace Content.Server._ST14.Caves;

/// <summary>
/// Bugs of the players digging. There is nothing to aim at: once a bug is set to dig it digs where it is going, whenever
/// the rock is in its way. So a tunnel goes wherever the player steers
/// </summary>
public sealed partial class ST14TunnelSystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedMoverController _mover = default!;

    /// <summary>
    /// How far to either side of its way a bug clears away what lies there: its own shoulders and a little more, in tiles
    /// </summary>
    private const float Shoulders = 0.9f;

    /// <summary>
    /// How long a bug lets go of rock that does not give way
    /// </summary>
    private static readonly TimeSpan Baulk = TimeSpan.FromSeconds(2);

    private void InitializeDiggers()
    {
        SubscribeLocalEvent<ST14TunnelDiggerComponent, MapInitEvent>(OnDiggerInit);
        SubscribeLocalEvent<ST14TunnelDiggerComponent, ComponentShutdown>(OnDiggerShutdown);
        SubscribeLocalEvent<ST14TunnelDiggerComponent, ST14BugDigActionEvent>(OnDigAction);
        SubscribeLocalEvent<ST14TunnelDiggerComponent, MobStateChangedEvent>(OnDiggerMobState);
    }

    private void OnDiggerInit(Entity<ST14TunnelDiggerComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnDiggerShutdown(Entity<ST14TunnelDiggerComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnDiggerMobState(Entity<ST14TunnelDiggerComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            SetDigging(ent, false);
    }

    private void OnDigAction(Entity<ST14TunnelDiggerComponent> ent, ref ST14BugDigActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (ent.Comp.Digging)
        {
            SetDigging(ent, false);
            return;
        }

        if (LevelOf(ent) is not { } level)
        {
            _popup.PopupEntity(Loc.GetString("st14-tunnel-not-here"), ent, ent, PopupType.SmallCaution);
            return;
        }

        SetDigging(ent, true);
        _popup.PopupEntity(Hint(level, PositionOf(ent)), ent, ent, PopupType.Medium);
    }

    private void SetDigging(Entity<ST14TunnelDiggerComponent> ent, bool digging)
    {
        ent.Comp.Digging = digging;
        ent.Comp.Done = 0;
        _actions.SetToggled(ent.Comp.ActionEntity, digging);
    }

    /// <summary>
    /// Which way the nearest cave lies that there is no tunnel to yet
    /// </summary>
    private string Hint(Entity<ST14TunnelsComponent> level, Vector2 at)
    {
        var ground = GroundOf(level);
        var own = ground.CaveNear(at);
        var others = level.Comp.Caves
            .Where(c => ground.CaveAt(ST14SectorLayout.Tile(c)) != own)
            .OrderBy(c => (c - at).Length())
            .ToList();

        return others.Count == 0
            ? Loc.GetString("st14-tunnel-start-all")
            : Loc.GetString("st14-tunnel-start", ("way", Loc.GetString($"st14-tunnel-way-{WayTo(at, others[0])}")), ("distance", (int) (others[0] - at).Length()));
    }

    private void UpdateDiggers()
    {
        // whoever is slower than this where he is going is held up by something, in tiles a second
        const float stuck = 0.8f;
        var now = _timing.CurTime;
        var diggers = EntityQueryEnumerator<ST14TunnelDiggerComponent, InputMoverComponent, PhysicsComponent>();
        while (diggers.MoveNext(out var uid, out var digger, out var mover, out var body))
        {
            if (!digger.Digging || now < digger.Next)
                continue;

            if (LevelOf(uid) is not { } level)
            {
                // up in the light there is nothing to dig
                SetDigging((uid, digger), false);
                continue;
            }

            if (!mover.CanMove || WayOf(mover) is not { } way)
                continue;

            var at = PositionOf(uid);
            var ground = GroundOf(level);
            if (ground.Aim(at, way, Vector2.Dot(body.LinearVelocity, way) < stuck) is not { } target)
                continue;

            digger.Next = now + digger.Swing;
            Strike(uid, level, way);
            if (++digger.Done < digger.Swings)
                continue;

            digger.Done = 0;
            if (!target.IsRock)
            {
                // a rock or a heap of stones is pushed aside, the wall behind it stays for now
                if (ground.ClearAway(at + way * Shoulders, target.At + way * Shoulders, Shoulders) is { } cleared)
                    GiveWay(level, cleared, at, target.At);

                continue;
            }

            if (Dig(level, at, target.At, Shoulders) is { } dug)
            {
                _hive.AddEvolutionPoints((uid, CompOrNull<ST14HiveMemberComponent>(uid)), digger.Points + (dug.Joined.Count > 1 ? digger.JoinPoints : 0f));
                continue;
            }

            digger.Next = now + Baulk;
            if (ground.Refusal is var refusal and not ST14DigRefusal.Open)
                _popup.PopupEntity(Loc.GetString(refusal == ST14DigRefusal.Edge ? "st14-tunnel-edge" : "st14-tunnel-hard"), uid, uid, PopupType.SmallCaution);
        }
    }

    /// <summary>
    /// Where a mob is trying to go, whether it gets there or not
    /// </summary>
    private Vector2? WayOf(InputMoverComponent mover)
    {
        var (walking, sprinting) = _mover.GetVelocityInput(mover);
        var way = _mover.GetParentGridAngle(mover).RotateVec(walking + sprinting);
        return way.LengthSquared() > 0.01f ? Vector2.Normalize(way) : null;
    }
}
