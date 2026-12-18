#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._ST14.Medicine;
using Content.Shared._ST14.Medicine;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry;
using Robust.Client.GameObjects;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ST14;

[TestFixture]
[TestOf(typeof(ST14WoundSystem))]
public sealed class ST14MedicineTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";

    private async Task SetTrauma(ST14BodyZone zone, float amount)
    {
        await Server.WaitPost(() => SEntMan.System<ST14WoundSystem>().SetTrauma(STarget!.Value, zone, amount));
        await RunTicks(3);
    }

    private MobState State => Comp<MobStateComponent>().CurrentState;

    /// <summary>
    /// A trooper never has any station damage: a hit becomes trauma of a part
    /// </summary>
    [Test]
    public async Task NoStationDamageTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");

        await Server.WaitPost(() => SEntMan.System<DamageableSystem>()
            .TryChangeDamage(STarget!.Value, new DamageSpecifier(ProtoMan.Index(Slash), FixedPoint2.New(50)), ignoreResistances: true));
        await RunTicks(3);

        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.System<DamageableSystem>().GetTotalDamage(STarget!.Value), Is.EqualTo(FixedPoint2.Zero), "The trooper got station damage.");
            Assert.That(ST14Vitals.Total(Comp<ST14WoundsComponent>()), Is.EqualTo(50f).Within(0.5f), "The hit did not become trauma.");
            Assert.That(State, Is.EqualTo(MobState.Alive), "Half of what puts a body down put it down.");
        });
    }

    /// <summary>
    /// A person in crit runs out of air by themselves, and the heart stops being tracked once they get back up
    /// </summary>
    [Test]
    public async Task DyingInCritTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");

        await SetTrauma(ST14BodyZone.Torso, 110);
        Assert.That(State, Is.EqualTo(MobState.Critical), "Trauma past the crit did not put the body down.");
        Assert.That(SEntMan.HasComponent<ST14DyingComponent>(STarget), "Crit did not start the heart.");

        await RunSeconds(5);
        Assert.That(Comp<ST14WoundsComponent>().Hypoxia, Is.GreaterThan(0f), "A dying person did not run out of air.");

        await SetTrauma(ST14BodyZone.Torso, 0);
        Assert.That(State, Is.EqualTo(MobState.Alive), "A healed person did not get up.");
        Assert.That(SEntMan.HasComponent<ST14DyingComponent>(STarget), Is.False, "A healed person still has a dying heart.");
    }

    /// <summary>
    /// A bruise without a wound fades by itself, the trauma of an open wound stays until the wound heals
    /// </summary>
    [Test]
    public async Task TraumaFollowsWoundsTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");

        await SetTrauma(ST14BodyZone.ArmLeft, 10);
        await RunSeconds(10);
        Assert.That(ST14Vitals.Total(Comp<ST14WoundsComponent>()), Is.LessThan(1f), "A bruise without a wound did not fade.");

        await Server.WaitPost(() =>
        {
            var uid = STarget!.Value;
            var wounds = SEntMan.GetComponent<ST14WoundsComponent>(uid);
            SEntMan.System<ST14WoundSystem>().AddWound((uid, wounds), ST14WoundKind.Puncture, ST14BodyZone.Torso, 0.5f, 0f, false);
            SEntMan.System<ST14WoundSystem>().SetTrauma(uid, ST14BodyZone.Torso, 20);
        });
        await RunSeconds(10);
        Assert.That(ST14Vitals.Total(Comp<ST14WoundsComponent>()), Is.GreaterThan(15f), "The trauma of an open wound faded.");
    }

    /// <summary>
    /// The head takes less than the body: a head wound kills on its own
    /// </summary>
    [Test]
    public async Task HeadWoundKillsTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");

        await SetTrauma(ST14BodyZone.Head, 100);
        Assert.Multiple(() =>
        {
            Assert.That(State, Is.EqualTo(MobState.Dead), "A lethal head wound did not kill.");
            Assert.That(Comp<ST14WoundsComponent>().Cause, Is.EqualTo(ST14DeathCause.Head));
        });
    }

    /// <summary>
    /// The blood decides too: a body going white goes down, a bled out one dies
    /// </summary>
    [Test]
    public async Task BloodLossTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var uid = STarget!.Value;

        await Server.WaitPost(() =>
        {
            var blood = SEntMan.GetComponent<BloodstreamComponent>(uid);
            SEntMan.System<BloodstreamSystem>().TryModifyBloodLevel((uid, blood), -blood.BloodReferenceSolution.Volume * 0.5f);
        });
        await RunSeconds(2);
        Assert.That(State, Is.EqualTo(MobState.Critical), "Half of the blood gone did not put the body down.");

        await Server.WaitPost(() =>
        {
            var blood = SEntMan.GetComponent<BloodstreamComponent>(uid);
            SEntMan.System<BloodstreamSystem>().TryModifyBloodLevel((uid, blood), -blood.BloodReferenceSolution.Volume);
        });
        await RunSeconds(2);
        Assert.Multiple(() =>
        {
            Assert.That(State, Is.EqualTo(MobState.Dead), "A bled out body did not die.");
            Assert.That(Comp<ST14WoundsComponent>().Cause, Is.EqualTo(ST14DeathCause.Blood));
        });
    }

    /// <summary>
    /// A stopped heart nobody restarts starves the brain to death
    /// </summary>
    [Test]
    public async Task StoppedHeartKillsTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var uid = STarget!.Value;
        var system = SEntMan.System<ST14WoundSystem>();

        // the heart is stopped by hand: the sleep of a real stop is not what this test is about
        await Server.WaitPost(() =>
        {
            SEntMan.GetComponent<ST14WoundsComponent>(uid).Heart = ST14HeartState.Arrest;
            system.AddHypoxia(uid, 95f);
        });
        await RunTicks(3);
        Assert.That(State, Is.EqualTo(MobState.Critical), "A brain long without oxygen did not put the body down.");

        await RunSeconds(12);
        Assert.Multiple(() =>
        {
            Assert.That(State, Is.EqualTo(MobState.Dead), "The stopped heart did not kill.");
            Assert.That(Comp<ST14WoundsComponent>().Cause, Is.EqualTo(ST14DeathCause.Heart));
        });
    }

    /// <summary>
    /// Only a medic can read the field scanner
    /// </summary>
    [Test]
    public async Task ScannerOnlyForMedicsTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var scanner = await PlaceInHands("ST14MedScanner");
        var ui = SEntMan.System<Robust.Server.GameObjects.UserInterfaceSystem>();
        var item = SEntMan.GetEntity(scanner);

        await Interact();
        Assert.That(ui.IsUiOpen(item, ST14MedScannerUiKey.Key, SPlayer), Is.False, "A trooper who is no medic read the scanner.");

        await Server.WaitPost(() => SEntMan.AddComponent<ST14MedicHudComponent>(SPlayer));
        await Interact();
        Assert.That(ui.IsUiOpen(item, ST14MedScannerUiKey.Key, SPlayer), "A medic could not read the scanner.");
    }

    /// <summary>
    /// A full autoinjector shows the colour of its drug, not the spent one
    /// </summary>
    [Test]
    public async Task AutoinjectorColourTest()
    {
        var pen = await PlaceInHands("ST14MorphinePen");
        await RunTicks(5);

        await Client.WaitAssertion(() =>
        {
            var uid = CEntMan.GetEntity(pen);
            var sprite = CEntMan.GetComponent<SpriteComponent>(uid);
            var system = CEntMan.System<SpriteSystem>();
            Assert.That(system.LayerMapTryGet((uid, sprite), SolutionContainerLayers.Fill, out var layer, false));
            Assert.That(sprite[layer].RsiState.Name, Is.EqualTo("indigo"), "A full morphine pen does not show its colour.");
        });
    }

    /// <summary>
    /// A dressing, gauze, splint or tube of antiseptic is one item for one use: no stack of them, and the used one is gone
    /// </summary>
    [Test]
    public async Task SingleUseToolTest()
    {
        await Server.WaitPost(() =>
        {
            foreach (var id in new[] { "ST14Bandage", "ST14HemostaticGauze", "ST14Splint", "ST14Antiseptic" })
            {
                var proto = SProtoMan.Index<EntityPrototype>(id);
                Assert.Multiple(() =>
                {
                    Assert.That(proto.Components.ContainsKey("Stack"), Is.False, $"{id} still comes in a stack.");
                    Assert.That(proto.TryGetComponent<ST14TreatmentComponent>(out var tool, SEntMan.ComponentFactory), $"{id} treats nothing.");
                    Assert.That(tool!.Uses, Is.EqualTo(1), $"{id} is not single-use.");
                    Assert.That(tool.KeepEmpty || tool.Reusable, Is.False, $"{id} stays after its use.");
                });
            }
        });

        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var uid = STarget!.Value;
        await Server.WaitPost(() =>
            SEntMan.System<ST14WoundSystem>().AddWound((uid, SEntMan.GetComponent<ST14WoundsComponent>(uid)), ST14WoundKind.Cut, ST14BodyZone.ArmLeft, 0.3f, 0.3f, false));
        await RunTicks(3);

        var bandage = await PlaceInHands("ST14Bandage");
        await Interact();
        await RunSeconds(4);

        Assert.Multiple(() =>
        {
            Assert.That(Comp<ST14WoundsComponent>().Wounds.Any(w => w.Zone == ST14BodyZone.ArmLeft && w.Bandaged), "The dressing did not go on the wound.");
            Assert.That(SEntMan.EntityExists(SEntMan.GetEntity(bandage)), Is.False, "The used dressing stayed in the hand.");
        });
    }

    /// <summary>
    /// A bag of blood goes a portion at a time, and the empty bag stays in the hand
    /// </summary>
    [Test]
    public async Task BloodBagPortionsTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        var uid = STarget!.Value;

        await Server.WaitPost(() =>
        {
            var blood = SEntMan.GetComponent<BloodstreamComponent>(uid);
            SEntMan.System<BloodstreamSystem>().TryModifyBloodLevel((uid, blood), -blood.BloodReferenceSolution.Volume * 0.4f);
        });
        await RunSeconds(2);

        var bag = await PlaceInHands("ST14BloodBag");
        var comp = Comp<ST14TreatmentComponent>(bag);
        Assert.That(comp.Uses, Is.EqualTo(4));

        var before = 0f;
        await Server.WaitPost(() => before = SEntMan.System<BloodstreamSystem>().GetBloodLevel(uid));
        await Interact();
        await RunSeconds(5);

        var after = 0f;
        await Server.WaitPost(() => after = SEntMan.System<BloodstreamSystem>().GetBloodLevel(uid));
        Assert.Multiple(() =>
        {
            Assert.That(comp.Uses, Is.EqualTo(3), "One transfusion did not take one portion.");
            Assert.That(after, Is.GreaterThan(before), "A portion of blood gave no blood.");
        });

        for (var i = 0; i < 3; i++)
        {
            await Interact();
            await RunSeconds(5);
        }

        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.EntityExists(SEntMan.GetEntity(bag)), "The empty bag was thrown away.");
            Assert.That(comp.Uses, Is.EqualTo(0), "The bag was not emptied by four transfusions.");
        });
    }

    /// <summary>
    /// A press on the beat is a hit, a press far from it is a miss, and only the first press of a beat counts
    /// </summary>
    [Test]
    public async Task HeartbeatPressTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await SetTrauma(ST14BodyZone.Torso, 110);

        var system = SEntMan.System<ST14DyingSystem>();
        var uid = STarget!.Value;
        var dying = Comp<ST14DyingComponent>();

        await Server.WaitAssertion(() =>
        {
            dying.Result = ST14BeatResult.None;
            dying.NextBeat = STiming.CurTime;
            system.Press((uid, dying));
            Assert.That(dying.Result, Is.EqualTo(ST14BeatResult.Hit), "A press on the beat was not a hit.");

            dying.NextBeat = STiming.CurTime + TimeSpan.FromSeconds(1);
            system.Press((uid, dying));
            Assert.That(dying.Result, Is.EqualTo(ST14BeatResult.Hit), "A second press changed the result of the beat.");

            dying.Result = ST14BeatResult.None;
            system.Press((uid, dying));
            Assert.That(dying.Result, Is.EqualTo(ST14BeatResult.Miss), "A press far from the beat was not a miss.");
        });
    }

    /// <summary>
    /// The dead can be brought back only for a while
    /// </summary>
    [Test]
    public async Task ReviveWindowTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await SetTrauma(ST14BodyZone.Torso, 210);

        var revivable = Comp<ST14RevivableComponent>();
        Assert.That(SEntMan.HasComponent<UnrevivableComponent>(STarget), Is.False, "The body was lost at once.");

        await Server.WaitPost(() => revivable.LostAt = STiming.CurTime);
        await RunTicks(3);
        Assert.That(SEntMan.HasComponent<UnrevivableComponent>(STarget), "The body can still be revived after the window.");
    }

    /// <summary>
    /// Fired in the green zone the shock brings back a dead person, and the player then gets the big beat
    /// </summary>
    [Test]
    public async Task GreenZoneRevivesTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await SetTrauma(ST14BodyZone.Torso, 210);

        var defib = await PlaceInHands("ST14FieldDefibrillator");
        var comp = Comp<ST14FieldDefibComponent>(defib);

        await Interact();
        Assert.That(comp.Target, Is.EqualTo(STarget), "The first click did not start the charge.");

        await Server.WaitPost(() => comp.ChargeStart = STiming.CurTime - TimeSpan.FromSeconds(comp.ChargeTime * 0.7f));
        await RunTicks(1);
        await Client.WaitPost(() => CEntMan.GetComponent<ST14FieldDefibComponent>(CEntMan.GetEntity(defib)).ChargeStart = CTiming.CurTime - TimeSpan.FromSeconds(comp.ChargeTime * 0.7f));
        await Interact();

        Assert.Multiple(() =>
        {
            Assert.That(comp.Target, Is.Null, "The second click did not fire the charge.");
            Assert.That(State, Is.EqualTo(MobState.Critical), "The shock in the green zone did not bring the person back.");
            Assert.That(Comp<ST14DyingComponent>().ReviveBeat, "There is no big beat after the shock.");
        });
    }

    /// <summary>
    /// A charge left alone overloads and brings nobody back
    /// </summary>
    [Test]
    public async Task OverloadTest()
    {
        await AddAtmosphere();
        await SpawnTarget("MobHuman");
        await SetTrauma(ST14BodyZone.Torso, 210);

        var defib = await PlaceInHands("ST14FieldDefibrillator");
        var comp = Comp<ST14FieldDefibComponent>(defib);

        await Interact();
        await RunSeconds(comp.ChargeTime + 0.5f);

        Assert.Multiple(() =>
        {
            Assert.That(comp.Target, Is.Null, "The charge did not end.");
            Assert.That(State, Is.EqualTo(MobState.Dead), "An overload brought the person back.");
        });
    }
}
