using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Utility;
using Content.Shared._ST14.Hellwalls;
using Content.Shared._ST14.Medicine;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Damageable;

/// <summary>
/// Major part of why we need this test is to check that entities marked as 'Injurable' have 'Damageable' sister component,
/// because they work in pairs within current damage system. Please be careful when modifying test for special cases
/// of having 'Damageable' without proper 'Injurable'. In future updates, when there will be entities that
/// have damage model not relying on our simple 'Injurable' implementation, test must be improved to validate
/// that there at least one way of handling damage attached to entity.
/// </summary>
[TestFixture]
[TestOf(typeof(InjurableComponent))]
[TestOf(typeof(DamageableComponent))]
[TestOf(typeof(DamageableSystem))]
public sealed class DamageAllPrototypesTest : GameTest
{
    [SidedDependency(Side.Server)] private readonly DamageableSystem _damageableSystem = default!;

    [Test]
    [TestOf(typeof(DamageableSystem))]
    [Description("Ensures all Entity Prototypes with damageable can be damaged.")]
    public async Task TestInjurableComponentOwnersCanTakeDamage()
    {
        await CreateTestMap();
        var bug = await Spawn("ST14MobBugWarrior"); // ST14

        try
        {
            foreach (var injurable in GameDataScrounger.EntitiesWithComponent("Injurable"))
            {
                var entity = await SpawnAtPosition(injurable, TestMap.GridCoords);

                try
                {
                    // Intentionally cannot take damage, ignore it.
                    if (SEntMan.HasComponent<GodmodeComponent>(entity))
                        continue;

                    // ST14: troopers take hits as wounds and trauma, their station damage always stays zero
                    if (SEntMan.HasComponent<ST14WoundsComponent>(entity))
                        continue;

                    // ST14: the walls of the engineers take damage from the hive alone
                    EntityUid? origin = SEntMan.HasComponent<ST14BreakableWallComponent>(entity) ? bug : null;

                    var canBeDamaged = false;

                    foreach (var type in SProtoMan.EnumeratePrototypes<DamageTypePrototype>())
                    {
                        if (!_damageableSystem.CanBeDamagedBy(entity, type))
                            continue;

                        canBeDamaged = true;

                        await Server.WaitAssertion(() =>
                        {
                            var damage = new DamageSpecifier(type, FixedPoint2.Epsilon);
                            var previousDamage = _damageableSystem.GetTotalDamage(entity);
                            _damageableSystem.ChangeDamage(entity, damage, ignoreResistances: true, origin: origin);
                            Assert.That(
                                _damageableSystem.GetTotalDamage(entity),
                                Is.EqualTo(FixedPoint2.Epsilon + previousDamage),
                                $"{injurable} should take {type.ID} damage.");

                            _damageableSystem.ClearAllDamage(entity);
                        });
                    }

                    // Ensure that this entity can actually be damaged.
                    Assert.That(canBeDamaged, Is.True, $"{injurable} cannot be damaged by any damage type.");
                }
                finally
                {
                    await Server.WaitPost(() => SEntMan.DeleteEntity(entity));
                }
            }
        }
        finally
        {
            await Server.WaitPost(() => SEntMan.DeleteEntity(TestMap.MapUid));
        }
    }
}
