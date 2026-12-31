#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ST14.MainHub;
using Content.Client._ST14.MainHub.Support;
using Content.Client.Lobby;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._ST14.Supporter;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Supporter;
using Content.Shared.Preferences;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// The support menu: what a player picks in it is kept and gets to the server, and all of it fits into any window
/// </summary>
[TestFixture]
[TestOf(typeof(ST14SupportScreen))]
public sealed class ST14SupportScreenTest : GameTest
{
    private const int Perks = 6;

    [SidedDependency(Side.Server)] private readonly ST14SupporterSystem _supporters = null!;

    private ST14SupportScreen _screen = default!;

    public override PoolSettings PoolSettings => new()
    {
        DummyTicker = false,
        Connected = true,
        InLobby = true,
    };

    /// <summary>
    /// Who has a tier comes in on the settings, everybody else on the four cards. A perk on a card leads to its settings
    /// </summary>
    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(4, true)]
    public async Task OpensWhereItIsNeededTest(int tier, bool settings)
    {
        await Open(tier);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Shown<ST14TierCard>(), Has.Count.EqualTo(settings ? 0 : ST14SupporterTiers.Max));
            Assert.That(Shown<ST14PerkRow>(), Has.Count.EqualTo(settings ? Perks : 0));
            if (settings)
                Assert.That(Shown<ST14PerkRow>().Count(r => r.Locked), Is.EqualTo(new[] { 6, 5, 3, 1, 0 }[tier]), "Perks out of reach.");
        });

        if (!settings)
        {
            // the third card, its perk "figurine": the third line under the poster
            var card = Shown<ST14TierCard>()[2];
            await Click(card, card.Size * new Vector2(0.4f, 547 / ST14TierCard.CardSize.Y));
            await Client.WaitAssertion(() =>
            {
                Assert.That(Shown<ST14TierCard>(), Is.Empty, "The card did not lead anywhere.");
                Assert.That(Shown<ST14PerkRow>().FindIndex(r => r.Selected), Is.EqualTo(3), "The figurine did not open.");
            });
        }

        await Close();
    }

    /// <summary>
    /// Every tool of the settings changes what it should, and the server knows of it soon after
    /// </summary>
    [Test]
    public async Task ChoicesReachTheServerTest()
    {
        var colors = new[] { ST14CVars.PerkOocColor, ST14CVars.PerkGhostColor };
        foreach (var cvar in colors.Append(ST14CVars.PerkWeapon).Append(ST14CVars.PerkNickname))
        {
            await OverrideCVar(Side.Client, cvar, string.Empty);
        }

        await OverrideCVar(Side.Client, ST14CVars.PerkFigurine, ST14PerkChoicesEvent.SelectedCharacter);
        await SetCharacters("Джонни Рико", "Диззи Флорес");
        await Open(4);
        var reset = string.Empty;
        await Client.WaitPost(() => reset = Client.ResolveDependency<ILocalizationManager>().GetString("st14-support-reset"));

        // the colours: a ready one, one from the field, a number, and back to the plain one
        for (var i = 0; i < colors.Length; i++)
        {
            await Click(Shown<ST14PerkRow>()[i]);
            var ready = Shown<ST14ReadyColors>().Single();
            await Click(ready, ready.Size * new Vector2(0.18f, 0.2f));
            var first = ClientValue(colors[i]);
            Assert.That(Color.TryFromHex(first, out _), $"No colour was picked: {first}");

            var field = Shown<ST14ColorField>()[0];
            await Click(field, field.Size * new Vector2(0.9f, 0.1f));
            Assert.That(ClientValue(colors[i]), Is.Not.EqualTo(first), "The field does not change the colour.");

            await Client.WaitPost(() => Shown<LineEdit>().Single().SetText("#12ab34", true));
            Assert.That(ClientValue(colors[i]), Is.EqualTo("#12AB34FF"));

            // the ghost in the picture is painted like the one in the game
            if (i > 0)
            {
                await Pair.RunTicksSync(2);
                await Client.WaitAssertion(() =>
                {
                    var ghost = Shown<EntityPrototypeView>().Single().Entity;
                    Assert.That(CEntMan.System<SpriteSystem>().TryGetLayer(ghost!.Value.Owner, 0, out var layer, true));
                    Assert.That(layer!.Color, Is.EqualTo(Color.FromHex("#12AB34")));
                });
            }

            if (i > 0)
                await Click(Shown<ST14SupportButton>().Single(b => b.Text == reset));
        }

        Assert.That(ClientValue(ST14CVars.PerkGhostColor), Is.Empty, "The ghost did not get its plain colour back.");

        // a name for the third gun
        await Click(Shown<ST14PerkRow>()[2]);
        var tile = Shown<ST14PickTile>()[2];
        await Click(tile);
        await Client.WaitPost(() => Shown<LineEdit>().Single().SetText(" Громобой ", true));
        Assert.That(tile.Selected);
        Assert.That(ClientValue(ST14CVars.PerkNickname), Is.EqualTo("Громобой"));
        Assert.That(CProtoMan.Index<Robust.Shared.Prototypes.EntityPrototype>(ClientValue(ST14CVars.PerkWeapon)).Name, Is.EqualTo(tile.Title));

        // the figurine of the second character: after the one who follows the selection and the first
        await Click(Shown<ST14PerkRow>()[3]);
        Assert.That(Shown<ST14PickTile>(), Has.Count.EqualTo(3));
        await Click(Shown<ST14PickTile>()[2]);
        Assert.That(Client.CfgMan.GetCVar(ST14CVars.PerkFigurine), Is.EqualTo(1));

        // what is left has nothing to set, it only has to open
        for (var i = 4; i < Perks; i++)
        {
            await Click(Shown<ST14PerkRow>()[i]);
            Assert.That(Shown<ST14PerkRow>().FindIndex(r => r.Selected), Is.EqualTo(i));
        }

        // leaving the menu sends what was changed a moment ago
        await Client.WaitPost(() => _screen.Visible = false);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(_supporters.GetOocColor(ServerSession!.UserId), Is.EqualTo(Color.FromHex("#12AB34"))));
        await Close();
    }

    /// <summary>
    /// Everything one can click lies inside of the window and beside each other, whatever the window
    /// </summary>
    [TestCase(1280, 720)]
    [TestCase(1024, 768)]
    [TestCase(1920, 1017)]
    [TestCase(2560, 1080)]
    [TestCase(3840, 2160)]
    public async Task FitsTheWindowTest(int width, int height)
    {
        var size = new Vector2(width, height);
        await SetTier(2);
        await Client.WaitAssertion(() =>
        {
            _screen = new ST14SupportScreen();
            _screen.Visible = true;
            LayOut(size);
            Assert.That(Shown<ST14PerkRow>(), Has.Count.EqualTo(Perks));
        });

        foreach (var row in Shown<ST14PerkRow>())
        {
            await Press(row, row.Size / 2);
            await Client.WaitAssertion(() =>
            {
                LayOut(size);
                CheckPlaces(size, $"settings {row.Value}");
            });
        }

        var levels = Shown<ST14HubCategoryButton>()[0];
        await Press(levels, levels.Size / 2);
        await Client.WaitAssertion(() =>
        {
            LayOut(size);
            Assert.That(Shown<ST14TierCard>(), Has.Count.EqualTo(ST14SupporterTiers.Max));
            CheckPlaces(size, "tiers");
        });
        await SetTier(0);
    }

    private void LayOut(Vector2 size)
    {
        // the screen hangs in no window here, nobody else tells its parts that something has changed
        foreach (var part in All(_screen).Append(_screen))
        {
            part.InvalidateMeasure();
            part.InvalidateArrange();
        }

        _screen.Measure(size);
        _screen.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
    }

    private void CheckPlaces(Vector2 size, string where)
    {
        var parts = Shown<BaseButton>().Cast<Control>().Concat(Shown<ST14ColorField>()).Concat(Shown<ST14ReadyColors>()).Concat(Shown<ST14SupportInput>()).ToList();
        Assert.That(parts, Is.Not.Empty);
        var boxes = parts.ToDictionary(p => p, p => UIBox2.FromDimensions(p.GlobalPosition, p.Size));
        Assert.Multiple(() =>
        {
            foreach (var (part, box) in boxes)
            {
                var name = $"{where}: {part.GetType().Name} at {box}";
                Assert.That(box.Width > 8 && box.Height > 8, $"{name} is too small to hit.");
                Assert.That(box.Left > -1 && box.Top > -1 && box.Right < size.X + 1 && box.Bottom < size.Y + 1, $"{name} is out of the window {size}.");
            }

            foreach (var a in parts)
            {
                foreach (var b in parts.Where(b => a != b && !IsInside(a, b) && !IsInside(b, a)))
                {
                    var over = Vector2.Min(boxes[a].BottomRight, boxes[b].BottomRight) - Vector2.Max(boxes[a].TopLeft, boxes[b].TopLeft);
                    Assert.That(over.X > 1 && over.Y > 1, Is.False, $"{where}: {a.GetType().Name} at {boxes[a]} lies over {b.GetType().Name} at {boxes[b]}.");
                }
            }
        });
    }

    private static bool IsInside(Control child, Control parent)
    {
        for (var at = child.Parent; at != null; at = at.Parent)
        {
            if (at == parent)
                return true;
        }

        return false;
    }

    #region Steps

    private async Task Open(int tier)
    {
        await SetTier(tier);
        await Client.WaitPost(() =>
        {
            _screen = new ST14SupportScreen();
            Client.ResolveDependency<IUserInterfaceManager>().RootControl.AddChild(_screen);
            _screen.Visible = true;
        });
        await Pair.RunTicksSync(5);
    }

    /// <summary>
    /// Both sides go back to the pool, the next test must find no supporter there
    /// </summary>
    private async Task Close()
    {
        await Client.WaitPost(() => _screen.Orphan());
        await SetTier(0);
    }

    private async Task SetTier(int tier)
    {
        await Server.WaitPost(() => _supporters.SetTier(ServerSession!, tier));
        await Pair.RunTicksSync(5);
    }

    private async Task SetCharacters(params string[] names)
    {
        await Client.WaitPost(() =>
        {
            var prefs = Client.ResolveDependency<IClientPreferencesManager>();
            for (var slot = 0; slot < names.Length; slot++)
            {
                prefs.UpdateCharacter(new HumanoidCharacterProfile().WithName(names[slot]), slot);
            }

            prefs.SelectCharacter(0);
        });
        await Pair.RunTicksSync(10);
    }

    private string ClientValue(Robust.Shared.Configuration.CVarDef<string> cvar)
    {
        return Client.CfgMan.GetCVar(cvar);
    }

    private List<T> Shown<T>() where T : Control
    {
        return All(_screen).OfType<T>().Where(IsShown).ToList();
    }

    private bool IsShown(Control control)
    {
        for (var at = control; at != null && at != _screen; at = at.Parent)
        {
            if (!at.Visible)
                return false;
        }

        return true;
    }

    private static IEnumerable<Control> All(Control root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            foreach (var below in All(child))
            {
                yield return below;
            }
        }
    }

    private async Task Click(Control control, Vector2? at = null)
    {
        await Press(control, at ?? control.Size / 2);
        await Pair.RunTicksSync(2);
    }

    private async Task Press(Control control, Vector2 at)
    {
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var pointer = new ScreenCoordinates(control.GlobalPixelPosition + at * control.UIScale, default);
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, pointer, default, at, at * control.UIScale);
            await Client.DoGuiEvent(control, args);
        }
    }

    #endregion
}
