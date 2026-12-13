using System.Numerics;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// One end of a tunnel of the swarm. The end in the hive knows the other one and lets the bugs through
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class ST14HiveTunnelComponent : Component
{
    /// <summary>
    /// Where the tunnel comes up, only the end in the hive has it
    /// </summary>
    [ViewVariables]
    public EntityUid? Exit;

    [ViewVariables, AutoPausedField]
    public TimeSpan OpensAt;

    [ViewVariables, AutoPausedField]
    public TimeSpan ClosesAt;

    [ViewVariables]
    public TimeSpan PassTime = TimeSpan.FromSeconds(0.7);

    [ViewVariables, AutoPausedField]
    public TimeSpan NextPass;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextRumble;

    /// <summary>
    /// How close a bug has to come to go in
    /// </summary>
    [DataField]
    public float Range = 2.2f;

    /// <summary>
    /// Heard round the place the tunnel is about to open at
    /// </summary>
    [DataField]
    public SoundSpecifier? RumbleSound;

    [DataField]
    public SoundSpecifier? OpenSound;

    [DataField]
    public TimeSpan RumbleInterval = TimeSpan.FromSeconds(4);
}

/// <summary>
/// Tunnels the hive digs under the lines of the troopers. The ground over the exit shakes for a while before it opens,
/// the bugs come out one at a time, and both ends can be destroyed
/// </summary>
public sealed partial class ST14HiveTunnelSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private AppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ST14HiveTunnelComponent, ComponentShutdown>(OnShutdown);
    }

    /// <summary>
    /// Starts digging from one place of the sector to another
    /// </summary>
    /// <returns>The end in the hive</returns>
    public EntityUid Dig(ST14HiveArea area, Vector2 entrance, Vector2 exit, ST14HiveTunnelData data)
    {
        var now = _timing.CurTime;
        var from = Spawn(data.Entity, new EntityCoordinates(area.Grid, entrance));
        var to = Spawn(data.Entity, new EntityCoordinates(area.Grid, exit));

        foreach (var end in new[] { from, to })
        {
            var comp = EnsureComp<ST14HiveTunnelComponent>(end);
            comp.OpensAt = now + data.DigTime;
            comp.ClosesAt = comp.OpensAt + data.Lifetime;
            comp.PassTime = data.PassTime;
        }

        Comp<ST14HiveTunnelComponent>(from).Exit = to;
        return from;
    }

    private void OnShutdown(Entity<ST14HiveTunnelComponent> ent, ref ComponentShutdown args)
    {
        // a tunnel with one end fallen in is no tunnel
        if (ent.Comp.Exit is { } exit && !TerminatingOrDeleted(exit))
            QueueDel(exit);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ST14HiveTunnelComponent>();
        while (query.MoveNext(out var uid, out var tunnel))
        {
            if (now >= tunnel.ClosesAt || tunnel.Exit is { } other && TerminatingOrDeleted(other))
            {
                QueueDel(uid);
                continue;
            }

            if (now < tunnel.OpensAt)
            {
                if (now < tunnel.NextRumble)
                    continue;

                tunnel.NextRumble = now + tunnel.RumbleInterval;
                _audio.PlayPvs(tunnel.RumbleSound, uid);
                _popup.PopupEntity(Loc.GetString("st14-hive-tunnel-rumble"), uid, PopupType.MediumCaution);
                continue;
            }

            if (_appearance.TryGetData<bool>(uid, ST14HiveTunnelVisuals.Open, out var open) && open)
            {
                Pass((uid, tunnel), now);
                continue;
            }

            _appearance.SetData(uid, ST14HiveTunnelVisuals.Open, true);
            _audio.PlayPvs(tunnel.OpenSound, uid);
            _popup.PopupEntity(Loc.GetString("st14-hive-tunnel-open"), uid, PopupType.LargeCaution);
        }
    }

    private void Pass(Entity<ST14HiveTunnelComponent> tunnel, TimeSpan now)
    {
        if (tunnel.Comp.Exit is not { } exit || now < tunnel.Comp.NextPass)
            return;

        var here = _transform.GetMapCoordinates(tunnel);
        var bugs = EntityQueryEnumerator<ST14HiveBugMindComponent, TransformComponent>();
        while (bugs.MoveNext(out var uid, out var bug, out var xform))
        {
            if (!bug.Led || bug.Pack?.Operation.Tunnel != tunnel.Owner || bug.Tunnelled == tunnel.Owner || HasComp<ST14InBarricadeComponent>(uid))
                continue;

            var position = _transform.GetMapCoordinates(uid, xform);
            if (position.MapId != here.MapId || (position.Position - here.Position).Length() > tunnel.Comp.Range)
                continue;

            tunnel.Comp.NextPass = now + tunnel.Comp.PassTime;
            bug.Tunnelled = tunnel.Owner;
            _transform.SetCoordinates(uid, Transform(exit).Coordinates.Offset(_random.NextAngle().ToVec() * 0.3f));
            return;
        }
    }
}
