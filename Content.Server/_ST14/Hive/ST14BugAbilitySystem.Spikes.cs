using System.Numerics;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Camera;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._ST14.Hive;

/// <summary>
/// The spikes of the shard: it strikes the ground and they break out of it one after another, away from the bug, along the way
/// its player has bent before
/// </summary>
public sealed partial class ST14BugAbilitySystem
{
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private ST14GroundReachSystem _reach = default!;

    /// <summary>
    /// How often it is looked who walked into standing spikes
    /// </summary>
    private static readonly TimeSpan SpikesTick = TimeSpan.FromSeconds(0.1);

    /// <summary>
    /// How long standing spikes hurt whoever walks into them, then they go back into the ground
    /// </summary>
    private static readonly TimeSpan SpikesHurt = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// How far the blow is felt, in tiles, and how hard it kicks the camera of those right beside it
    /// </summary>
    private const float ShakeRange = 7f;
    private const float ShakeKick = 0.6f;

    private readonly List<Entity<ST14SpikeWaveComponent>> _waves = new();
    private readonly List<Entity<ST14SpikesComponent>> _spikes = new();
    private TimeSpan _nextSpikes;

    private void InitializeSpikes()
    {
        SubscribeLocalEvent<ST14GroundSpikesComponent, MapInitEvent>(OnSpikesMapInit);
        SubscribeLocalEvent<ST14GroundSpikesComponent, ComponentShutdown>(OnSpikesShutdown);
        SubscribeLocalEvent<ST14GroundSpikesComponent, ST14GroundSpikesActionEvent>(OnSpikes);
        SubscribeNetworkEvent<ST14BendSpikesEvent>(OnBend);
    }

    private void OnSpikesMapInit(Entity<ST14GroundSpikesComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnSpikesShutdown(Entity<ST14GroundSpikesComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnSpikes(Entity<ST14GroundSpikesComponent> ent, ref ST14GroundSpikesActionEvent args)
    {
        if (args.Handled || HasComp<ST14SpikeWaveComponent>(ent) || Transform(ent).MapUid is not { } map)
            return;

        var bend = ent.Comp.Bend;
        ent.Comp.Bend = 0f;
        var from = _transform.GetWorldPosition(ent);
        var aim = _transform.ToMapCoordinates(args.Target).Position - from;
        var side = aim.LengthSquared() > 0.01f ? aim.ToWorldAngle() : _transform.GetWorldRotation(ent);
        // on top of a wall there is no ground to strike, and right before a rock no room for them
        if (GetHeight(ent) > 0.3f || _reach.StartSpikes(map, from, side, bend, ent.Comp) is not { } way)
        {
            _popup.PopupEntity(Loc.GetString("st14-bug-spikes-blocked"), ent, ent);
            return;
        }

        if (!_reserve.TrySpend(ent, ent.Comp.Cost))
            return;

        args.Handled = true;
        _transform.SetWorldRotation(ent, way.First);

        var wave = EnsureComp<ST14SpikeWaveComponent>(ent);
        wave.Way = way;
        wave.Map = map;
        _audio.PlayPvs(ent.Comp.Sound, ent);
        Shake(ent, way);
        BreakOut((ent, wave), ent.Comp);
    }

    private void OnBend(ST14BendSpikesEvent args, EntitySessionEventArgs session)
    {
        if (session.SenderSession.AttachedEntity is { } bug && TryComp<ST14GroundSpikesComponent>(bug, out var spikes) && float.IsFinite(args.Bend))
            spikes.Bend = args.Bend;
    }

    private void UpdateSpikes(TimeSpan now, float frameTime)
    {
        _waves.Clear();
        var waves = EntityQueryEnumerator<ST14SpikeWaveComponent>();
        while (waves.MoveNext(out var uid, out var comp))
        {
            _waves.Add((uid, comp));
        }

        foreach (var ent in _waves)
        {
            // they are in the ground already: the death of the bug does not stop them
            if (!TryComp<ST14GroundSpikesComponent>(ent, out var spikes) || !Run(ent, spikes, frameTime))
                RemComp(ent, ent.Comp);
        }

        if (now < _nextSpikes)
            return;

        _nextSpikes = now + SpikesTick;
        _spikes.Clear();
        var standing = EntityQueryEnumerator<ST14SpikesComponent>();
        while (standing.MoveNext(out var uid, out var comp))
        {
            if (now < comp.Until)
                _spikes.Add((uid, comp));
        }

        foreach (var ent in _spikes)
        {
            if (ent.Comp.Ability is { } ability)
                Impale(ent, ability);
        }
    }

    /// <summary>
    /// The spikes go on for one tick. False when their way is over
    /// </summary>
    private bool Run(Entity<ST14SpikeWaveComponent> ent, ST14GroundSpikesComponent spikes, float frameTime)
    {
        var wave = ent.Comp;
        if (TerminatingOrDeleted(wave.Map))
            return false;

        var before = wave.Way.Head;
        wave.Way = _reach.RunSpikes(wave.Map, wave.Way, spikes.Speed * frameTime);
        wave.ToNext -= Vector2.Distance(before, wave.Way.Head);
        if (wave.ToNext <= 0f)
            BreakOut(ent, spikes);

        return wave.Way.Left > 0.001f;
    }

    /// <summary>
    /// Spikes come out of the ground where the foremost ones are now
    /// </summary>
    private void BreakOut(Entity<ST14SpikeWaveComponent> ent, ST14GroundSpikesComponent ability)
    {
        var wave = ent.Comp;
        wave.ToNext += ability.Spacing;
        wave.Count++;

        var spikes = Spawn(ability.Spikes, new MapCoordinates(wave.Way.Head, Transform(wave.Map).MapID));
        if (wave.Count % 3 == 1)
            _audio.PlayPvs(ability.RunSound, spikes);

        if (!TryComp<ST14SpikesComponent>(spikes, out var comp))
            return;

        comp.Until = _timing.CurTime + SpikesHurt;
        comp.Bug = ent;
        comp.Ability = ability;
        comp.Hit = wave.Hit;
        Impale((spikes, comp), ability);
    }

    /// <summary>
    /// Whoever stands there is hurt and goes down, but only once for one strike
    /// </summary>
    private void Impale(Entity<ST14SpikesComponent> ent, ST14GroundSpikesComponent ability)
    {
        if (Transform(ent).MapUid is not { } map)
            return;

        foreach (var victim in FindVictims(map, 0f, _transform.GetWorldPosition(ent), ability.HitRadius).ToArray())
        {
            if (!ent.Comp.Hit.Add(victim))
                continue;

            Hurt(victim, ability.Damage, ent.Comp.Bug);
            _stun.TryKnockdown(victim, ability.Knockdown, force: true);
            _popup.PopupEntity(Loc.GetString("st14-bug-spikes-hit"), victim, victim, PopupType.LargeCaution);
        }
    }

    /// <summary>
    /// Everybody near feels the blow, the nearer the harder
    /// </summary>
    private void Shake(EntityUid bug, ST14SpikesWay way)
    {
        foreach (var session in Filter.Pvs(bug).Recipients)
        {
            if (session.AttachedEntity is not { } feels || Transform(feels).MapUid != Transform(bug).MapUid)
                continue;

            var near = 1f - Vector2.Distance(_transform.GetWorldPosition(feels), way.From) / ShakeRange;
            if (near > 0f)
                _recoil.KickCamera(feels, way.First.ToWorldVec() * ShakeKick * near);
        }
    }
}
