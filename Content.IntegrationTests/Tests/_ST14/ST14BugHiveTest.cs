using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ST14;

[TestFixture]
[TestOf(typeof(ST14HiveMemberComponent))]
public sealed class ST14BugHiveTest : GameTest
{
    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";

    /// <summary>
    /// Every bug a player can evolve into keeps its voice: emote, pain and death sounds come from several parents,
    /// and a lost field makes the bug silent only after it evolves
    /// </summary>
    [Test]
    public async Task CastesHaveVoicesTest()
    {
        var pair = Pair;
        var protoManager = pair.Server.ResolveDependency<IPrototypeManager>();

        await pair.Server.WaitAssertion(() =>
        {
            foreach (var caste in protoManager.EnumeratePrototypes<ST14HiveCastePrototype>())
            {
                if (caste.Entity is not { } entity)
                    continue;

                var proto = protoManager.Index(entity);
                Assert.That(proto.Components.TryGetComponent("ST14HiveMember", out var comp),
                    $"{entity} of caste {caste.ID} is not a hive member.");

                var member = (ST14HiveMemberComponent) comp!;
                Assert.Multiple(() =>
                {
                    Assert.That(member.Caste?.Id, Is.EqualTo(caste.ID), $"{entity} has the wrong caste.");
                    Assert.That(member.EmoteSounds, Is.Not.Null, $"{entity} has no emote sounds.");
                    Assert.That(member.PainSound, Is.Not.Null, $"{entity} has no pain sound.");
                    Assert.That(member.DeathSound, Is.Not.Null, $"{entity} has no death sound.");
                    // without it the emote wheel does nothing: ghost roles add it, evolution and jobs do not
                    Assert.That(proto.Components.ContainsKey("Emoting"), $"{entity} cannot emote.");
                    Assert.That(proto.Components.ContainsKey("Stamina"), Is.False, $"{entity} has stamina, bugs fight until they drop.");
                });
            }
        });
    }

    /// <summary>
    /// Whoever hurts a bug hears it cry, the queen too, and once more when it dies. A dead one is silent however often it is hit
    /// </summary>
    [Test]
    public async Task TheDeadAreSilentTest()
    {
        var server = Pair.Server;
        var entMan = server.EntMan;
        var damageable = server.System<DamageableSystem>();
        var testMap = await Pair.CreateTestMap();
        var bugs = new List<EntityUid>();

        await server.WaitAssertion(() =>
        {
            foreach (var id in new[] { "ST14MobBugQueen", "ST14MobBugWarrior", "ST14MobBugWorker", "ST14MobBugLarva", "ST14MobBrainBug" })
            {
                var bug = entMan.SpawnEntity(id, testMap.GridCoords);
                bugs.Add(bug);
                Hit(bug, 5);
                Assert.That(Cries(bug), Is.EqualTo(1), $"{id} does not cry when it is hurt.");
                Hit(bug, 5);
                Assert.That(Cries(bug), Is.EqualTo(1), $"{id} cries without a pause.");
                Hit(bug, 5000);
                Assert.That(server.System<MobStateSystem>().IsDead(bug), $"{id} survived.");
                Assert.That(Cries(bug), Is.EqualTo(2), $"{id} does not die with one cry.");
            }
        });

        // the last cries end, and so does the pause between two
        await Pair.RunSeconds(6);
        await server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var bug in bugs)
                {
                    Assert.That(Cries(bug), Is.Zero);
                    Hit(bug, 20);
                    Assert.That(Cries(bug), Is.Zero, $"The dead {entMan.ToPrettyString(bug)} cries.");
                }
            });
        });
        return;

        void Hit(EntityUid bug, int damage)
        {
            damageable.TryChangeDamage(bug, new DamageSpecifier(server.ProtoMan.Index(Slash), damage), true);
        }

        int Cries(EntityUid bug)
        {
            var count = 0;
            var query = entMan.EntityQueryEnumerator<AudioComponent, TransformComponent>();
            while (query.MoveNext(out _, out var sound, out var xform))
            {
                // not the thud of a body that falls
                var file = sound.FileName;
                if (xform.ParentUid == bug && file.StartsWith("/Audio/_ST14/Mobs/Bugs/"))
                    count++;
            }

            return count;
        }
    }
}
