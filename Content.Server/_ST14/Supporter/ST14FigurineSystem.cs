using Content.Server._ST14.Localization;
using Content.Server.Popups;
using Content.Server.Preferences.Managers;
using Content.Shared._ST14.Supporter;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.Supporter;

/// <summary>
/// Hands out the figurines of the supporters of tier III and IV. A trooper comes in with it in the backpack, or it stands
/// at their feet when the backpack has no room. There is one figurine of a player at a time: who fell with it gets it
/// back with the next body, one that was put up somewhere or taken away stays there. Only the slot of the character
/// comes from the client, the tier and the character are the server's own
/// </summary>
public sealed partial class ST14FigurineSystem : SharedST14FigurineSystem
{
    [Dependency] private IServerPreferencesManager _prefs = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private ServerLanguageSystem _language = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ST14SupporterSystem _supporters = default!;

    private static readonly EntProtoId Figurine = "ST14Figurine";
    private const string BackSlot = "back";

    /// <summary>
    /// The character slot each player picked on the support screen
    /// </summary>
    private readonly Dictionary<NetUserId, int> _picks = new();

    /// <summary>
    /// The figurine each player got this round and the body it came with
    /// </summary>
    private readonly Dictionary<NetUserId, (EntityUid Figurine, EntityUid Body)> _given = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<ST14PerkChoicesEvent>(OnChoices);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawnComplete);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnCleanup);
    }

    private void OnCleanup(RoundRestartCleanupEvent ev)
    {
        _given.Clear();
    }

    private void OnSpawnComplete(PlayerSpawnCompleteEvent ev)
    {
        TryGive(ev.Player, ev.Mob, ev.Profile);
    }

    /// <summary>
    /// The client sends its choices after every change of the tier too, so who gets the tier in the middle of a round has
    /// the figurine at once and does not wait for the next one
    /// </summary>
    private void OnChoices(ST14PerkChoicesEvent ev, EntitySessionEventArgs args)
    {
        var player = args.SenderSession;
        _picks[player.UserId] = ev.Figurine;

        if (_given.ContainsKey(player.UserId) || player.AttachedEntity is not { } body || !_mobState.IsAlive(body))
            return;

        if (!TryGive(player, body, null))
            return;

        using (_language.Scope(player))
        {
            _popup.PopupEntity(Loc.GetString("st14-figurine-received"), body, player);
        }
    }

    private bool TryGive(ICommonSession player, EntityUid body, HumanoidCharacterProfile? cameAs)
    {
        // no pick yet means the client has not answered since it connected: it gets the figurine when it does
        if (_supporters.GetTier(player.UserId) < ST14SupporterSystem.FigurineTier ||
            !_picks.TryGetValue(player.UserId, out var pick) ||
            !HasComp<HumanoidProfileComponent>(body))
            return false;

        if (_given.TryGetValue(player.UserId, out var last) && !TerminatingOrDeleted(last.Figurine))
        {
            if (!ComesBack(last.Figurine, last.Body))
                return false;

            Del(last.Figurine);
        }

        if (GetCharacter(player, pick, cameAs) is not { } character)
            return false;

        var figurine = Spawn(Figurine, Transform(body).Coordinates);
        SetLook(figurine, GetLook(character, player));
        _given[player.UserId] = (figurine, body);

        if (!_inventory.TryGetSlotEntity(body, BackSlot, out var pack) ||
            !TryComp<StorageComponent>(pack, out var storage) ||
            !_storage.Insert(pack.Value, figurine, out _, storageComp: storage, playSound: false))
            _transform.DropNextTo(figurine, body);

        return true;
    }

    public void SetLook(Entity<ST14FigurineComponent?> ent, ST14FigurineLook look)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        ent.Comp.Look = look;
        Dirty(ent);
        _meta.SetEntityName(ent, Loc.GetString("st14-figurine-name", ("name", look.Name)));
    }

    /// <summary>
    /// The character the player picked for the figurine. The one they came in as when they picked none, or the picked
    /// one is gone or has joined the hive
    /// </summary>
    private HumanoidCharacterProfile? GetCharacter(ICommonSession player, int pick, HumanoidCharacterProfile? cameAs)
    {
        if (_prefs.GetPreferencesOrNull(player.UserId) is { } prefs)
        {
            if (prefs.Characters.TryGetValue(pick, out var picked) && CanShow(picked))
                return picked;

            cameAs ??= prefs.SelectedCharacter;
        }

        return cameAs != null && CanShow(cameAs) ? cameAs : null;
    }

    /// <summary>
    /// Whether the figurine goes over to the new body of its player: it is on the old one, or in a bag or a box nobody
    /// carries, the backpack of a body torn apart too. One that stands in the open or is on somebody else stays
    /// </summary>
    private bool ComesBack(EntityUid figurine, EntityUid body)
    {
        if (!_container.IsEntityInContainer(figurine))
            return false;

        var parent = Transform(figurine).ParentUid;
        while (parent.IsValid())
        {
            if (parent == body)
                return true;

            if (HasComp<MobStateComponent>(parent))
                return false;

            parent = Transform(parent).ParentUid;
        }

        return true;
    }
}
