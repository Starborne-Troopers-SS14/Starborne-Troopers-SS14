using System.Numerics;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Hive;

/// <summary>
/// The acid the spitters breathe out, see <see cref="ST14BreathSystem"/>: whoever is in the stream burns, and toxins settle on
/// their skin. Those go on doing harm for some time after they are out of it
/// </summary>
public sealed partial class ST14AcidStreamSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14ArcSystem _arcs = default!;
    [Dependency] private ST14BreathSystem _breath = default!;
    [Dependency] private ST14GroundReachSystem _reach = default!;
    [Dependency] private ST14HiveSystem _hivePoints = default!;

    /// <summary>
    /// How often it is looked who is in a stream
    /// </summary>
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(0.2);

    /// <summary>
    /// The acid and the toxins hurt once in this time, by what they do in a second
    /// </summary>
    private static readonly TimeSpan HurtInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The first burn comes so soon after somebody gets into it, the toxins begin after the first second
    /// </summary>
    private static readonly TimeSpan FirstBurn = TimeSpan.FromSeconds(0.2);

    /// <summary>
    /// A stream touches somebody a little before it gets to the middle of their body, in tiles
    /// </summary>
    private const float Body = 0.2f;

    private readonly Dictionary<EntityUid, (ST14AcidStream Stream, ST14AcidBreathComponent Breath)> _streams = new();
    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();
    private readonly Dictionary<EntityUid, (ST14AcidBreathComponent Breath, EntityUid Bug)> _hit = new();
    private readonly List<Entity<ST14ToxicSkinComponent>> _toxic = new();

    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _streams.Clear());
    }

    /// <summary>
    /// A bug goes on breathing
    /// </summary>
    public void Breathe(EntityUid bug, ST14AcidBreathComponent breath, TimeSpan start, TimeSpan now)
    {
        if (_breath.GetSpurt(bug, now) is not { } spurt)
            return;

        if (!_streams.TryGetValue(bug, out var known) || now - known.Stream.Spurts[^1].Time > HurtInterval)
            _streams[bug] = known = (new ST14AcidStream { Start = start }, breath);

        _breath.Breathe(known.Stream, breath, spurt);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _next)
            return;

        // from the last time and not from now, or every round would be a tick of the game longer
        _next = now - _next > HurtInterval ? now + Tick : _next + Tick;
        FindHit(now);
        foreach (var (uid, (breath, bug)) in _hit)
        {
            Burn(uid, breath, bug, now);
        }

        UpdateToxins(now);
    }

    private void FindHit(TimeSpan now)
    {
        _hit.Clear();
        Span<Vector2> middle = stackalloc Vector2[ST14BreathSystem.Pieces + 1];
        foreach (var (bug, (stream, breath)) in _streams)
        {
            // what left the mouth last, and with it the whole stream, has got to the end
            var last = stream.Spurts[^1];
            if (now - last.Time > ST14BreathSystem.GetFlight(breath) || TerminatingOrDeleted(last.Map))
            {
                _streams.Remove(bug);
                continue;
            }

            _breath.GetMiddle(stream, breath, now, middle);
            var front = MathF.Min((float) (now - stream.Start).TotalSeconds * ST14BreathSystem.Speed, ST14BreathSystem.GetLength(breath) + Body);
            var back = (float) (now - last.Time).TotalSeconds * ST14BreathSystem.Speed;
            _mobs.Clear();
            _lookup.GetEntitiesInRange(new MapCoordinates(middle[middle.Length / 2], Transform(last.Map).MapID), breath.Range, _mobs);
            foreach (var mob in _mobs)
            {
                if (_hit.ContainsKey(mob) || _hive.IsHive(mob) || _mobState.IsDead(mob) || !_arcs.IsAt(mob, last.Height))
                    continue;

                var place = _transform.GetWorldPosition(mob);
                var (along, side) = ST14BreathSystem.Find(middle, breath, place);
                var width = ST14BreathSystem.Narrowest + ST14BreathSystem.GetSlope(breath) * along;
                if (along > front || along < back - Body || side * width > width + Body)
                    continue;

                // it flew there straight from where the mouth was then
                if (_reach.IsOpen(last.Map, stream.Get(now - TimeSpan.FromSeconds(along / ST14BreathSystem.Speed)).From, place))
                    _hit.Add(mob, (breath, bug));
            }
        }
    }

    private void Burn(EntityUid uid, ST14AcidBreathComponent breath, EntityUid bug, TimeSpan now)
    {
        var first = !TryComp<ST14ToxicSkinComponent>(uid, out var skin);
        if (skin == null)
        {
            skin = AddComp<ST14ToxicSkinComponent>(uid);
            skin.NextToxins = now + HurtInterval;
        }

        // for the first time, or back in it after a while in the clear
        if (first || now - skin.LastIn > HurtInterval)
        {
            skin.NextBurn = now + FirstBurn;
            _popup.PopupEntity(Loc.GetString("st14-bug-breath-in"), uid, uid, PopupType.LargeCaution);
        }

        skin.LastIn = now;
        skin.Spitter = bug;
        skin.Toxins = breath.Toxins;
        skin.Left += breath.ToxinsPerSecond * Tick.TotalSeconds;
        if (skin.Left > breath.MostToxins)
            skin.Left = breath.MostToxins;

        if (now < skin.NextBurn)
            return;

        skin.NextBurn += HurtInterval;
        Hurt(uid, breath.Damage, bug);
    }

    private void UpdateToxins(TimeSpan now)
    {
        _toxic.Clear();
        var query = EntityQueryEnumerator<ST14ToxicSkinComponent>();
        while (query.MoveNext(out var uid, out var skin))
        {
            _toxic.Add((uid, skin));
        }

        foreach (var ent in _toxic)
        {
            // in the stream more of them settles than goes
            if (ent.Comp.LastIn != now)
                ent.Comp.Left -= Tick;

            if (now >= ent.Comp.NextToxins)
            {
                ent.Comp.NextToxins += HurtInterval;
                if (!_mobState.IsDead(ent))
                    Hurt(ent, ent.Comp.Toxins, ent.Comp.Spitter);
            }

            if (ent.Comp.Left <= TimeSpan.Zero || _mobState.IsDead(ent))
                RemComp(ent, ent.Comp);
        }
    }

    private void Hurt(EntityUid victim, DamageSpecifier damage, EntityUid? bug)
    {
        var origin = bug is { } alive && !TerminatingOrDeleted(alive) ? bug : null;
        if (_damage.TryChangeDamage(victim, damage, out var dealt, origin: origin) && origin is { } spitter)
            _hivePoints.AddDamagePoints(spitter, dealt);
    }
}
