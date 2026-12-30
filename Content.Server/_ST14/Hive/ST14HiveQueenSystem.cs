using Content.Shared._ST14.Hive.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Hive;

/// <summary>
/// Queens lay larvae for ghosts to take every few minutes, as long as the previous ones have found players. Whoever hurts
/// one hears it
/// </summary>
public sealed partial class ST14HiveQueenSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private AppearanceSystem _appearance = default!;
    [Dependency] private ST14HiveSystem _hive = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14HiveQueenComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ST14HiveQueenComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<ST14HiveQueenComponent, DamageChangedEvent>(OnDamageChanged, after: new[] { typeof(MobThresholdSystem) });
    }

    private void OnMapInit(Entity<ST14HiveQueenComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextLay = _timing.CurTime + ent.Comp.LayInterval;
    }

    private void OnMobStateChanged(Entity<ST14HiveQueenComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            _audio.PlayPvs(ent.Comp.DeathSound, ent);
    }

    private void OnDamageChanged(Entity<ST14HiveQueenComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased)
            _hive.CryOut(ent, ent.Comp.PainSound, ent.Comp.PainCooldown, ref ent.Comp.NextPain);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ST14HiveQueenComponent>();
        while (query.MoveNext(out var uid, out var queen))
        {
            if (queen.LayingUntil is { } until)
            {
                if (queen.NextLaySound is { } sound && _timing.CurTime >= sound)
                {
                    queen.NextLaySound = null;
                    if (queen.LaySound != null && !_mobState.IsDead(uid))
                        _audio.PlayPvs(queen.LaySound, uid);
                }

                if (_timing.CurTime >= until)
                    FinishLaying((uid, queen));

                continue;
            }

            if (_timing.CurTime < queen.NextLay)
                continue;

            queen.NextLay = _timing.CurTime + queen.LayInterval;

            if (_mobState.IsDead(uid))
                continue;

            queen.Laid.RemoveAll(larva => TerminatingOrDeleted(larva) ||
                                          TryComp<MindContainerComponent>(larva, out var mind) && mind.HasMind);

            if (queen.Laid.Count >= queen.MaxWaitingLarvae)
                continue;

            // The birth plays on the sprite first; the larva is spawned where it lies at its end
            queen.LayingUntil = _timing.CurTime + queen.LayDuration;
            queen.NextLaySound = _timing.CurTime + queen.LaySoundDelay;
            _appearance.SetData(uid, ST14HiveQueenVisuals.Laying, true);
        }
    }

    private void FinishLaying(Entity<ST14HiveQueenComponent> queen)
    {
        queen.Comp.LayingUntil = null;
        _appearance.SetData(queen, ST14HiveQueenVisuals.Laying, false);

        // killed while giving birth: the larva dies with her
        if (_mobState.IsDead(queen))
            return;

        var coords = _transform.GetMapCoordinates(queen).Offset(queen.Comp.LarvaOffset);
        var larva = Spawn(queen.Comp.Larva, coords);
        // it crawls out side-on, head to the east, as drawn
        _transform.SetWorldRotation(larva, Direction.East.ToAngle());
        queen.Comp.Laid.Add(larva);
    }
}
