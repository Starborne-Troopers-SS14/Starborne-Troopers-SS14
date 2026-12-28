using Content.Shared._ST14.Hive;
using Content.Shared.Doors;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Popups;
using Content.Shared.Prying.Components;
using Robust.Shared.Network;

namespace Content.Shared._ST14.Hellwalls;

/// <summary>
/// The gate opens to whoever walks into it, but not to the hive: the bugs have to break it down or catch it open
/// </summary>
public sealed partial class ST14HellGateOpeningSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedST14HiveSystem _hive = default!;
    [Dependency] private EntityQuery<PullableComponent> _pullableQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14HellGateComponent, BeforeDoorOpenedEvent>(OnBeforeOpened);
        SubscribeLocalEvent<ST14HellGateComponent, BeforePryEvent>(OnBeforePry);
    }

    private void OnBeforeOpened(Entity<ST14HellGateComponent> ent, ref BeforeDoorOpenedEvent args)
    {
        if (args.User is { } user && !OpensTo(user))
            args.Cancel();
    }

    /// <summary>
    /// A door opens to any body that touches it, so a bug could drag a trooper up to it for a key
    /// </summary>
    private bool OpensTo(EntityUid user)
    {
        if (_hive.IsHive(user) || _mobState.IsIncapacitated(user))
            return false;

        return !_pullableQuery.TryComp(user, out var pullable) || pullable.Puller is not { } puller || !_hive.IsHive(puller);
    }

    /// <summary>
    /// The bugs pry other doors open
    /// </summary>
    private void OnBeforePry(Entity<ST14HellGateComponent> ent, ref BeforePryEvent args)
    {
        if (!_hive.IsHive(args.User))
            return;

        args.Cancelled = true;

        // the client of the bug always gets here by itself. The server would show it a second time, over the first one, to
        // a player whose language is not that of the server
        if (_net.IsClient)
            _popup.PopupEntity(Loc.GetString("st14-hellgate-cannot-pry"), ent, args.User);
    }
}
