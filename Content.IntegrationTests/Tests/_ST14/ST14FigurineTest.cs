#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.Lobby;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._ST14.Supporter;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Supporter;
using Content.Shared.CCVar;
using Content.Shared.Clothing.Components;
using Content.Shared.GameTicking;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Storage.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using ClientFigurineSystem = Content.Client._ST14.Supporter.ST14FigurineSystem;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The figurine of Sponsorship III and IV, all the way from the choice of the player to the thing in the backpack
/// </summary>
[TestFixture]
[TestOf(typeof(ST14FigurineSystem))]
public sealed class ST14FigurineTest : GameTest
{
    private static readonly ProtoId<JobPrototype> Trooper = "ST14Trooper";
    private static readonly ProtoId<JobPrototype> Medic = "ST14Medic";
    private static readonly ProtoId<JobPrototype> Bug = "ST14Bug";
    private static readonly ProtoId<MarkingPrototype> ShortHair = "HumanHairAfro";
    private static readonly ProtoId<MarkingPrototype> LongHair = "HumanHairBob";
    private static readonly EntProtoId Pen = "Pen";
    private const string BackSlot = "back";
    private const string Map = "ST14FigurineTestMap";

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: gameMap
  id: {Map}
  mapName: {Map}
  mapPath: /Maps/Test/empty.yml
  minPlayers: 0
  stations:
    Empty:
      stationProto: StandardNanotrasenStation
      components:
        - type: StationNameSetup
          mapNameTemplate: ""Empty""
        - type: StationJobs
          availableJobs:
            {Trooper}: [ -1, -1 ]
            {Medic}: [ -1, -1 ]
            {Bug}: [ -1, -1 ]
";

    [SidedDependency(Side.Server)] private readonly ServerGameTicker _ticker = null!;
    [SidedDependency(Side.Server)] private readonly ST14SupporterSystem _supporters = null!;
    [SidedDependency(Side.Server)] private readonly IServerPreferencesManager _prefs = null!;
    [SidedDependency(Side.Server)] private readonly InventorySystem _inventory = null!;
    [SidedDependency(Side.Server)] private readonly SharedContainerSystem _containers = null!;
    [SidedDependency(Side.Server)] private readonly SharedHandsSystem _hands = null!;
    [SidedDependency(Side.Server)] private readonly SharedStorageSystem _storage = null!;
    [SidedDependency(Side.Server)] private readonly SharedTransformSystem _transform = null!;

    public override PoolSettings PoolSettings => new()
    {
        DummyTicker = false,
        Connected = true,
        InLobby = true,
    };

    /// <summary>
    /// Tier III and IV come in with their own character in the backpack: the body, the name and the clothes they wear.
    /// The client has the same, and can put that person together to draw them. Lower tiers have nothing
    /// </summary>
    [TestCase(0, false)]
    [TestCase(2, false)]
    [TestCase(3, true)]
    [TestCase(4, true)]
    public async Task TierGetsFigurineTest(int tier, bool gets)
    {
        await SetCharacters(Character("Джонни Рико", Sex.Male, ShortHair, Color.DarkRed, Trooper));
        await SetTier(tier);
        var body = await StartRound();

        ST14FigurineLook? look = null;
        await Server.WaitAssertion(() =>
        {
            var figurines = Figurines();
            Assert.That(figurines, Has.Count.EqualTo(gets ? 1 : 0), $"Wrong number of figurines for tier {tier}.");
            if (!gets)
                return;

            AssertInBackpack(figurines[0], body);
            AssertShows(figurines[0], 0, Trooper);
            look = figurines[0].Comp.Look;

            // nothing of the kit is lost or added on the way from the job to the figurine
            var worn = new Dictionary<string, EntProtoId>();
            var slots = _inventory.GetSlotEnumerator(body);
            while (slots.NextItem(out var item, out var slot))
            {
                if (SEntMan.HasComponent<ClothingComponent>(item))
                    worn[slot.Name] = SEntMan.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID;
            }

            Assert.That(look!.Gear, Is.EquivalentTo(worn), "The figurine is not dressed as its trooper.");
        });

        if (look != null)
            await AssertClientSees(look);

        await EndRound();
    }

    /// <summary>
    /// The player picks which of their characters the figurine shows, whoever they play. The selected one stands in for a
    /// slot that is empty or holds a bug
    /// </summary>
    [TestCase(ST14PerkChoicesEvent.SelectedCharacter, 0)]
    [TestCase(1, 1)]
    [TestCase(2, 0)]
    [TestCase(9, 0)]
    public async Task PickedCharacterTest(int pick, int shown)
    {
        await SetCharacters(
            Character("Джонни Рико", Sex.Male, ShortHair, Color.DarkRed, Trooper),
            Character("Дизи Флорес", Sex.Female, LongHair, Color.Orange, Medic),
            new HumanoidCharacterProfile().WithSpecies(ST14CharacterSide.BugSpecies).WithJobPriorities(Wants(Bug)));
        await OverrideCVar(Side.Client, ST14CVars.PerkFigurine, pick);
        await SetTier(3);
        var body = await StartRound();

        await Server.WaitAssertion(() =>
        {
            var characters = _prefs.GetPreferences(ServerSession!.UserId).Characters;
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(body).EntityName, Is.EqualTo(characters[0].Name), "The player came in as somebody else.");
            Assert.That(ST14CharacterSide.IsBug(characters[2].Species), "The third character is no bug.");

            var figurine = Figurines().Single();
            AssertInBackpack(figurine, body);
            AssertShows(figurine, shown, shown == 1 ? Medic : Trooper);
        });

        await EndRound();
    }

    /// <summary>
    /// The tier is granted in the middle of a round and the backpack is full: the figurine stands at the feet at once.
    /// Granting it again changes nothing
    /// </summary>
    [Test]
    public async Task GrantedInTheRoundTest()
    {
        await SetCharacters(Character("Джонни Рико", Sex.Male, ShortHair, Color.DarkRed, Trooper));
        var body = await StartRound();

        await Server.WaitAssertion(() =>
        {
            Assert.That(Figurines(), Is.Empty, "A figurine came without a tier.");
            var pack = Backpack(body);
            var room = true;
            for (var i = 0; room && i < 200; i++)
            {
                var pen = SEntMan.SpawnEntity(Pen, SEntMan.GetComponent<TransformComponent>(body).Coordinates);
                room = _storage.Insert(pack, pen, out _, playSound: false);
            }

            Assert.That(room, Is.False, "The backpack does not get full.");
        });

        await SetTier(3);
        EntityUid figurine = default;
        await Server.WaitAssertion(() =>
        {
            figurine = Figurines().Single().Owner;
            Assert.That(_containers.IsEntityInContainer(figurine), Is.False, "The figurine is in the full backpack.");
            Assert.That(_transform.InRange(SEntMan.GetComponent<TransformComponent>(figurine).Coordinates, SEntMan.GetComponent<TransformComponent>(body).Coordinates, 0.5f),
                "The figurine does not stand at the feet of its owner.");
        });

        await SetTier(4);
        await Server.WaitAssertion(() => Assert.That(Figurines().Single().Owner, Is.EqualTo(figurine), "The second grant brought another figurine."));
        await EndRound();
    }

    /// <summary>
    /// A new body has the figurine of the old one in its backpack, never a second one. One the player put up stays where
    /// it is and the next body comes without
    /// </summary>
    [Test]
    public async Task NewBodyTest()
    {
        await SetCharacters(Character("Джонни Рико", Sex.Male, ShortHair, Color.DarkRed, Trooper));
        await SetTier(3);
        var first = await StartRound();

        var second = await Respawn();
        EntityUid figurine = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(second, Is.Not.EqualTo(first), "The player did not get a new body.");
            figurine = Figurines().Single().Owner;
            AssertInBackpack(figurine, second);
            _transform.DropNextTo(figurine, second);
            Assert.That(_containers.IsEntityInContainer(figurine), Is.False);
        });

        var third = await Respawn();
        await Server.WaitAssertion(() =>
        {
            Assert.That(third, Is.Not.EqualTo(second), "The player did not get a new body.");
            Assert.That(Figurines().Single().Owner, Is.EqualTo(figurine), "The figurine did not stay where it was put up.");
            Assert.That(_containers.IsEntityInContainer(figurine), Is.False, "The figurine was taken from where it was put up.");
        });

        await EndRound();
    }

    /// <summary>
    /// In a hand the item adds a map of where the hand is to the person, seen from four sides, and the picture of the
    /// figurine is put there. The map itself is never seen, not even before there is a picture, as on this client that
    /// draws nothing
    /// </summary>
    [Test]
    public async Task InHandTest()
    {
        await SetCharacters(Character("Джонни Рико", Sex.Male, ShortHair, Color.DarkRed, Trooper));
        await SetTier(3);
        var body = await StartRound();

        await Server.WaitAssertion(() => Assert.That(_hands.TryPickupAnyHand(body, Figurines().Single().Owner, checkActionBlocker: false), "The figurine cannot be taken into a hand."));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var holder = ToClientUid(body);
            var sprite = Client.EntMan.GetComponent<SpriteComponent>(holder);
            var sprites = Client.System<SpriteSystem>();
            var maps = Client.EntMan.GetComponent<HandsComponent>(holder).RevealedLayers.Values
                .SelectMany(keys => keys)
                .Select(key => sprites.TryGetLayer((holder, sprite), sprites.LayerMapGet((holder, sprite), key), out var layer, true) ? layer : null)
                .Where(layer => layer?.ActualRsi?.Path.ToString().EndsWith("figurine_inhand.rsi") == true)
                .ToList();

            Assert.That(maps, Has.Count.EqualTo(1), "The figurine is not seen in the hand.");
            Assert.That(maps[0]!.Visible, Is.False, "The map is seen in the hand instead of the figurine.");
        });

        await EndRound();
    }

    /// <summary>
    /// The hive has no use for figurines, neither on coming in nor when the tier is granted later
    /// </summary>
    [Test]
    public async Task BugGetsNoneTest()
    {
        await SetCharacters(
            new HumanoidCharacterProfile().WithSpecies(ST14CharacterSide.BugSpecies).WithJobPriorities(Wants(Bug)),
            Character("Джонни Рико", Sex.Male, ShortHair, Color.DarkRed, Trooper));
        await OverrideCVar(Side.Client, ST14CVars.PerkFigurine, 1);
        await SetTier(3);
        var body = await StartRound();
        await SetTier(4);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<HumanoidProfileComponent>(body), Is.False, "The player came in as a trooper.");
            Assert.That(Figurines(), Is.Empty, "A bug got a figurine.");
        });

        await EndRound();
    }

    /// <summary>
    /// Who joins after the figurine was made sees whom it shows too
    /// </summary>
    [Test]
    public async Task JoinedLaterTest()
    {
        await SetCharacters(Character("Джонни Рико", Sex.Male, ShortHair, Color.DarkRed, Trooper));
        await SetTier(3);
        await StartRound();
        var look = Figurines().Single().Comp.Look!;

        var net = Client.ResolveDependency<IClientNetManager>();
        var name = ServerSession!.Name;
        await Client.WaitPost(() => net.ClientDisconnect("For testing"));
        await Pair.RunTicksSync(20);
        Assert.That(Server.PlayerMan.PlayerCount, Is.Zero, "The player did not leave.");

        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => net.ClientConnect(null!, 0, name));
        await Pair.RunTicksSync(20);

        await AssertClientSees(look);
        Assert.That(Figurines(), Has.Count.EqualTo(1), "Joining again brought another figurine.");
        await EndRound();
    }

    #region Steps

    private static HumanoidCharacterProfile Character(string name, Sex sex, ProtoId<MarkingPrototype> hair, Color color, ProtoId<JobPrototype> job)
    {
        var appearance = new HumanoidCharacterAppearance(color, Color.FromHex("#A67358"), new()
        {
            ["Head"] = new() { [HumanoidVisualLayers.Hair] = new() { new Marking(hair, new[] { color }) } },
        });

        return new HumanoidCharacterProfile()
            .WithName(name)
            .WithSex(sex)
            .WithCharacterAppearance(appearance)
            .WithJobPriorities(Wants(job));
    }

    private static Dictionary<ProtoId<JobPrototype>, JobPriority> Wants(ProtoId<JobPrototype> job)
    {
        return new() { [job] = JobPriority.High };
    }

    /// <summary>
    /// The characters of the player from slot 0 on, saved from the client as the editor does. The first one is selected
    /// </summary>
    private async Task SetCharacters(params HumanoidCharacterProfile[] characters)
    {
        Server.CfgMan.SetCVar(CCVars.GameMap, Map);
        await Client.WaitPost(() =>
        {
            var prefs = Client.ResolveDependency<IClientPreferencesManager>();
            for (var slot = 0; slot < characters.Length; slot++)
            {
                prefs.UpdateCharacter(characters[slot], slot);
            }

            prefs.SelectCharacter(0);
        });
        await Pair.RunTicksSync(10);
    }

    private async Task SetTier(int tier)
    {
        await Server.WaitPost(() => _supporters.SetTier(ServerSession!, tier));
        await Pair.RunTicksSync(10);
    }

    private async Task<EntityUid> StartRound()
    {
        await Server.WaitPost(() =>
        {
            _ticker.ToggleReadyAll(true);
            _ticker.StartRound();
        });
        await Pair.RunTicksSync(10);
        Assert.That(_ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        return Body();
    }

    private async Task<EntityUid> Respawn()
    {
        await Server.WaitPost(() =>
        {
            _ticker.Respawn(ServerSession!);
            _ticker.MakeJoinGame(ServerSession!, EntityUid.Invalid, Trooper);
        });
        await Pair.RunTicksSync(10);
        return Body();
    }

    private EntityUid Body()
    {
        Assert.That(ServerSession?.AttachedEntity, Is.Not.Null, "The player did not spawn.");
        return ServerSession!.AttachedEntity!.Value;
    }

    /// <summary>
    /// The server goes back to the pool, the next test must find no supporter on it
    /// </summary>
    private async Task EndRound()
    {
        await SetTier(0);
        await Server.WaitPost(() => _ticker.RestartRound());
        await Pair.RunTicksSync(5);
        Assert.That(Figurines(), Is.Empty, "A figurine outlived the round.");
    }

    #endregion

    #region Checks

    private List<Entity<ST14FigurineComponent>> Figurines()
    {
        var found = new List<Entity<ST14FigurineComponent>>();
        var query = SEntMan.AllEntityQueryEnumerator<ST14FigurineComponent>();
        while (query.MoveNext(out var uid, out var figurine))
        {
            found.Add((uid, figurine));
        }

        return found;
    }

    private EntityUid Backpack(EntityUid body)
    {
        Assert.That(_inventory.TryGetSlotEntity(body, BackSlot, out var pack), "The trooper has no backpack.");
        return pack!.Value;
    }

    private void AssertInBackpack(EntityUid figurine, EntityUid body)
    {
        Assert.That(_containers.TryGetContainingContainer(figurine, out var container), "The figurine is not in the backpack.");
        Assert.That(container!.Owner, Is.EqualTo(Backpack(body)), "The figurine is somewhere else than in the backpack.");
    }

    /// <summary>
    /// The figurine shows the character of this slot as the server knows it, in the kit of the job it wants
    /// </summary>
    private void AssertShows(Entity<ST14FigurineComponent> figurine, int slot, ProtoId<JobPrototype> job)
    {
        var character = _prefs.GetPreferences(ServerSession!.UserId).Characters[slot];
        var kit = SProtoMan.Index(SProtoMan.Index(job).StartingGear!.Value).Equipment
            .Where(worn => SProtoMan.Index(worn.Value).HasComp<ClothingComponent>(SEntMan.ComponentFactory))
            .ToDictionary(worn => worn.Key, worn => worn.Value);

        Assert.That(character.Appearance.Markings, Is.Not.Empty, "The character lost its hair, there is nothing to compare.");
        Assert.That(kit, Is.Not.Empty, "The job has no clothes, there is nothing to compare.");

        var look = figurine.Comp.Look;
        Assert.That(look, Is.Not.Null, "The figurine shows nobody.");
        Assert.Multiple(() =>
        {
            Assert.That(look!.Name, Is.EqualTo(character.Name));
            Assert.That(look.Species, Is.EqualTo(character.Species));
            Assert.That(look.Sex, Is.EqualTo(character.Sex));
            Assert.That(look.Appearance, Is.EqualTo(character.Appearance));
            Assert.That(look.Gear, Is.EquivalentTo(kit));
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(figurine).EntityName, Does.Contain(character.Name));
        });
    }

    /// <summary>
    /// The client has the same figurine and puts together the very person it shows: their body in all of their clothes
    /// </summary>
    private async Task AssertClientSees(ST14FigurineLook look)
    {
        await Client.WaitAssertion(() =>
        {
            var query = Client.EntMan.AllEntityQueryEnumerator<ST14FigurineComponent>();
            Assert.That(query.MoveNext(out _, out var figurine), "The client has no figurine.");
            Assert.That(figurine!.Look, Is.EqualTo(look), "The client sees the figurine of another person.");

            var person = Client.System<ClientFigurineSystem>().SpawnPerson(look);
            var profile = Client.EntMan.GetComponent<HumanoidProfileComponent>(person);
            var worn = new Dictionary<string, EntProtoId>();
            var slots = Client.System<InventorySystem>().GetSlotEnumerator(person);
            while (slots.NextItem(out var item, out var slot))
            {
                worn[slot.Name] = Client.EntMan.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID;
            }

            Assert.Multiple(() =>
            {
                Assert.That(profile.Species, Is.EqualTo(look.Species));
                Assert.That(profile.Sex, Is.EqualTo(look.Sex));
                Assert.That(worn, Is.EquivalentTo(look.Gear), "Some of the clothes do not fit the person of the figurine.");
            });

            Client.EntMan.DeleteEntity(person);
        });
    }

    #endregion
}
