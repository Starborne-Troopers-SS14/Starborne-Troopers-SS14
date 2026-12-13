using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Server._ST14.Hive;

/// <summary>
/// Queens lay larvae. When depends on the mind of the hive (ST14HiveMindSystem); with the mind off a queen lays on her
/// own every few minutes, as long as the previous larvae are gone
/// </summary>
public sealed partial class ST14HiveQueenSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private AppearanceSystem _appearance = default!;

    private bool _led;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, ST14CVars.HiveAi, value => _led = value, true);

        SubscribeLocalEvent<ST14HiveQueenComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<ST14HiveQueenComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextLay = _timing.CurTime + ent.Comp.LayInterval;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ST14HiveQueenComponent>();
        while (query.MoveNext(out var uid, out var queen))
        {
            if (queen.LayingUntil is { } until)
            {
                if (_timing.CurTime >= until)
                    FinishLaying((uid, queen));

                continue;
            }

            if (_led || _timing.CurTime < queen.NextLay)
                continue;

            queen.NextLay = _timing.CurTime + queen.LayInterval;

            if (_mobState.IsDead(uid))
                continue;

            queen.Laid.RemoveAll(larva => TerminatingOrDeleted(larva) ||
                                          TryComp<MindContainerComponent>(larva, out var mind) && mind.HasMind);

            if (queen.Laid.Count < queen.MaxWaitingLarvae)
                TryLay((uid, queen));
        }
    }

    /// <summary>
    /// Makes the queen lay a larva now. False when she is dead or at it already
    /// </summary>
    public bool TryLay(Entity<ST14HiveQueenComponent?> queen)
    {
        if (!Resolve(queen, ref queen.Comp, false) || queen.Comp.LayingUntil != null || _mobState.IsDead(queen))
            return false;

        // The birth plays on the sprite first; the larva is spawned where it lies in its last frame
        queen.Comp.LayingUntil = _timing.CurTime + queen.Comp.LayDuration;
        _appearance.SetData(queen, ST14HiveQueenVisuals.Laying, true);

        if (queen.Comp.LaySound != null)
            _audio.PlayPvs(queen.Comp.LaySound, queen);

        return true;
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
        if (!_led)
            queen.Comp.Laid.Add(larva);
    }
}
