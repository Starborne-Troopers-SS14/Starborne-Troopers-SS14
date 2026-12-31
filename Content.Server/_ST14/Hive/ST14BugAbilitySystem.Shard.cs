using System.Numerics;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Robust.Shared.Map;
using Robust.Shared.Spawners;

namespace Content.Server._ST14.Hive;

/// <summary>
/// The shard: a rain of shards on a place its player points at, and shards flying off its back to all sides. Its plain shot
/// is a gun of its own body, see <see cref="ST14BugShotSystem"/>
/// </summary>
public sealed partial class ST14BugAbilitySystem
{
    /// <summary>
    /// The shards of one volley do not come down all at once, one may be this much later than another
    /// </summary>
    private const float VolleyDrift = 0.15f;

    private readonly List<Entity<ST14RainingShardsComponent>> _raining = new();
    private readonly List<Entity<ST14BurstingShardsComponent>> _bursting = new();
    private readonly List<EntityUid> _over = new();

    private void InitializeShard()
    {
        SubscribeLocalEvent<ST14ShardRainComponent, MapInitEvent>(OnRainMapInit);
        SubscribeLocalEvent<ST14ShardRainComponent, ComponentShutdown>(OnRainShutdown);
        SubscribeLocalEvent<ST14ShardRainComponent, ST14ShardRainActionEvent>(OnRain);

        SubscribeLocalEvent<ST14ShardBurstComponent, MapInitEvent>(OnBurstMapInit);
        SubscribeLocalEvent<ST14ShardBurstComponent, ComponentShutdown>(OnBurstShutdown);
        SubscribeLocalEvent<ST14ShardBurstComponent, ST14ShardBurstActionEvent>(OnBurst);
    }

    private void UpdateShard(TimeSpan now)
    {
        _raining.Clear();
        var raining = EntityQueryEnumerator<ST14RainingShardsComponent>();
        while (raining.MoveNext(out var uid, out var comp))
        {
            if (now >= comp.Next)
                _raining.Add((uid, comp));
        }

        foreach (var ent in _raining)
        {
            if (ent.Comp.Left <= 0 || _mobState.IsDead(ent) || !TryComp<ST14ShardRainComponent>(ent, out var rain) || !Volley(ent, rain))
            {
                RemComp(ent, ent.Comp);
                continue;
            }

            ent.Comp.Left--;
            ent.Comp.Next += rain.VolleyInterval;
        }

        _bursting.Clear();
        var bursting = EntityQueryEnumerator<ST14BurstingShardsComponent>();
        while (bursting.MoveNext(out var uid, out var comp))
        {
            if (now >= comp.Next)
                _bursting.Add((uid, comp));
        }

        foreach (var ent in _bursting)
        {
            if (now >= ent.Comp.End || _mobState.IsDead(ent) || !TryComp<ST14ShardBurstComponent>(ent, out var burst))
            {
                RemComp(ent, ent.Comp);
                continue;
            }

            Scatter(ent, burst);
            ent.Comp.Turn++;
            ent.Comp.Next += burst.Interval;
        }
    }

    #region Rain

    private void OnRainMapInit(Entity<ST14ShardRainComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnRainShutdown(Entity<ST14ShardRainComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnRain(Entity<ST14ShardRainComponent> ent, ref ST14ShardRainActionEvent args)
    {
        if (args.Handled)
            return;

        var aim = _arcs.Aim(ent, _transform.ToMapCoordinates(args.Target).Position, ent.Comp.Range);
        if (!aim.Lands)
        {
            _popup.PopupEntity(Loc.GetString("st14-bug-arc-rock"), ent, ent);
            return;
        }

        if (!_reserve.TrySpend(ent, ent.Comp.Cost))
            return;

        args.Handled = true;
        var raining = EnsureComp<ST14RainingShardsComponent>(ent);
        raining.Throw = aim;
        raining.Left = ent.Comp.Volleys;
        raining.Next = _timing.CurTime;
    }

    /// <summary>
    /// Throws one volley. False when the bug has left the level it began on
    /// </summary>
    private bool Volley(Entity<ST14RainingShardsComponent> ent, ST14ShardRainComponent rain)
    {
        if (Transform(ent).MapUid != ent.Comp.Throw.Map)
            return false;

        // it walks on while it throws, the place stays the same
        var from = ent.Comp.Throw with { Start = _transform.GetWorldPosition(ent), Height = GetHeight(ent) };
        var turn = _random.NextAngle();
        var shots = new List<ST14ArcShot>(rain.Shards);
        for (var i = 0; i < rain.Shards; i++)
        {
            var off = i == 0
                ? _random.NextVector2(rain.Spread * 0.2f)
                : (turn + Angle.FromDegrees(360f * (i - 1) / Math.Max(1, rain.Shards - 1))).ToVec() * rain.Spread * _random.NextFloat(0.55f, 1f);
            var end = _arcs.Reach(from, from.End + off);
            if (!_zLevels.TryGetLanding(from.Map, from.Open, end, out var landing))
                continue;

            var distance = Vector2.Distance(from.Start, end);
            var delay = TimeSpan.FromSeconds(_random.NextFloat(VolleyDrift));
            var time = rain.Flight.GetTime(distance);
            shots.Add(new ST14ArcShot(GetNetEntity(landing.Map), end, landing.Height, rain.Flight.GetRise(distance), delay, time));

            var bug = ent.Owner;
            _flights.Add((_timing.CurTime + delay + time, () => Stab(bug, rain, from, end)));
        }

        ShowFlights(ST14ArcLook.Shard, from, shots);
        _audio.PlayPvs(rain.Sound, ent);
        if (rain.LandSound != null)
        {
            var level = ent.Comp.Throw.Landing.Map;
            var at = from.End;
            var land = _timing.CurTime + rain.Flight.GetTime(Vector2.Distance(from.Start, at));
            _flights.Add((land, () =>
            {
                if (!TerminatingOrDeleted(level))
                    _audio.PlayPvs(rain.LandSound, new EntityCoordinates(level, at));
            }));
        }

        return true;
    }

    private void Stab(EntityUid bug, ST14ShardRainComponent rain, ST14Throw from, Vector2 point)
    {
        if (TerminatingOrDeleted(from.Map) || !_zLevels.TryGetLanding(from.Map, from.Open, point, out var landing))
            return;

        foreach (var victim in FindVictims(landing.Map, landing.Height, point, rain.HitRadius))
        {
            Hurt(victim, rain.Damage, bug);
        }
    }

    #endregion

    #region Burst

    private void OnBurstMapInit(Entity<ST14ShardBurstComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnBurstShutdown(Entity<ST14ShardBurstComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnBurst(Entity<ST14ShardBurstComponent> ent, ref ST14ShardBurstActionEvent args)
    {
        if (args.Handled || !_reserve.TrySpend(ent, ent.Comp.Cost))
            return;

        args.Handled = true;
        var bursting = EnsureComp<ST14BurstingShardsComponent>(ent);
        bursting.Next = _timing.CurTime;
        bursting.End = _timing.CurTime + ent.Comp.Duration;
        bursting.Turn = 0;
    }

    /// <summary>
    /// One round of shards to all sides. For somebody on top of a wall beside the bug the one that flies their way goes up
    /// </summary>
    private void Scatter(Entity<ST14BurstingShardsComponent> ent, ST14ShardBurstComponent burst)
    {
        var at = _transform.GetMapCoordinates(ent);
        var step = MathF.Tau / burst.Shards;
        var first = ent.Comp.Turn % 2 * step / 2f;

        var aimed = new Dictionary<int, EntityUid>();
        foreach (var offset in new[] { 1, -1 })
        {
            if (Transform(ent).MapUid is not { } map || !_zLevels.TryMapOffset(map, offset, out var level))
                continue;

            foreach (var victim in FindVictims(level, null, at.Position, burst.Range))
            {
                var way = _transform.GetWorldPosition(victim) - at.Position;
                var index = (int) MathF.Round((MathF.Atan2(way.Y, way.X) - first) / step);
                aimed.TryAdd((index % burst.Shards + burst.Shards) % burst.Shards, victim);
            }
        }

        for (var i = 0; i < burst.Shards; i++)
        {
            var angle = first + i * step;
            var way = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            EntityUid? target = aimed.TryGetValue(i, out var victim) ? victim : null;
            var to = target is { } up ? _transform.GetWorldPosition(up) : at.Position + way * burst.Range;

            var shot = Spawn(burst.Shot, at);
            EnsureComp<TimedDespawnComponent>(shot).Lifetime = burst.Range / burst.Speed;
            _guns.ShootAt(ent.Owner, shot, _transform.ToCoordinates(new MapCoordinates(to, at.MapId)), target, burst.Speed);
        }

        _audio.PlayPvs(burst.Sound, ent);
    }

    #endregion
}
