#nullable enable
using System.Numerics;
using Content.Client._ST14.Supporter;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._ST14.Supporter;
using Content.Shared._ST14.CCVar;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// A supporter can give their ghost any colour at all. A ghost is thin and a dark colour is lost on it, so a coloured one is
/// drawn with the shader that keeps it in sight
/// </summary>
[TestFixture]
[TestOf(typeof(ST14GhostColorSystem))]
public sealed class ST14GhostColorTest : GameTest
{
    [SidedDependency(Side.Server)] private readonly ST14SupporterSystem _supporters = null!;

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task AnyColorStaysInSightTest()
    {
        await OverrideCVar(Side.Client, ST14CVars.PerkGhostColor, string.Empty);
        NetEntity ghost = default;
        await Server.WaitPost(() =>
        {
            var map = SEntMan.System<SharedMapSystem>().CreateMap(out _);
            var body = SEntMan.SpawnEntity("MobObserver", new EntityCoordinates(map, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, body, true);
            ghost = SEntMan.GetNetEntity(body);
            _supporters.SetTier(ServerSession!, 2);
        });
        await RunTicksSync(10);

        foreach (var color in new[] { "#000000", "#000080", "#FF7AC6" })
        {
            await Pick(color);
            await Check(ghost, Color.FromHex(color), "ST14Ghost");
        }

        // back to the plain one, and nothing of it is left without the tier
        await Pick(string.Empty);
        await Check(ghost, Color.White, "unshaded");
        await Pick("#000000");
        await Server.WaitPost(() => _supporters.SetTier(ServerSession!, 0));
        await RunTicksSync(10);
        await Check(ghost, Color.White, "unshaded");
    }

    private async Task Pick(string color)
    {
        await Client.WaitPost(() =>
        {
            Client.CfgMan.SetCVar(ST14CVars.PerkGhostColor, color);
            CEntMan.System<ST14SupporterClientSystem>().SendChoices();
        });
        await RunTicksSync(10);
    }

    private async Task Check(NetEntity ghost, Color color, string shader)
    {
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<SpriteSystem>().TryGetLayer(CEntMan.GetEntity(ghost), 0, out var layer, true));
            Assert.That(layer!.Color, Is.EqualTo(color));
            Assert.That(layer.ShaderPrototype?.Id, Is.EqualTo(shader), $"The ghost in {color}.");
        });
    }
}
