using System.Numerics;
using Content.Client._ST14.Supporter;
using Content.Client.Lobby;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// "Support" screen of the main menu and the lobby. It has two pages: the four sponsorships side by side, and all of
/// their perks in one place, each set up beside a picture of what comes out of it. Supporters come in on the second one
/// </summary>
public sealed partial class ST14SupportScreen : ST14WarScreenBase
{
    [Dependency] private IUriOpener _uriOpener = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _protoMan = default!;
    [Dependency] private IClientPreferencesManager _prefs = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEntityManager _entMan = default!;

    public const string BoostyUrl = "https://boosty.to/corvaxcolonialmarines";

    /// <summary>
    /// Icon of the line "all of the tier below"
    /// </summary>
    public const string EverythingIcon = "everything";

    // the price of every tier, the icons of its perks and the keys of their settings. The texts are in the locale under the
    // same numbers
    private static readonly (string Price, (string Icon, string? Page)[] Perks)[] Tiers =
    {
        ("300", new (string, string?)[] { ("chat", "ooc"), ("role", null), ("channel", null) }),
        ("600", new (string, string?)[] { ("tag", "weapon"), ("ghost", "ghost") }),
        ("1 300", new (string, string?)[] { ("early", null), ("figurine", "figurine"), ("cosmetics", "cosmetics") }),
        ("4 200", new (string, string?)[] { ("mention", "mention"), ("cosmetics", "cosmetics") }),
    };

    // canvas units: half the width of everything, the header, the footer. All of it is measured from the middle of the
    // screen, so the header and the footer stay in line with the page in a window of any shape
    private const float Half = 896;
    private const float HeaderHeight = 140;
    private const float FooterHeight = 112;

    // the middle between the header and the footer, from the middle of the screen
    private const float PageMiddle = (HeaderHeight - FooterHeight) / 2;

    private const float CardStep = 454;
    private const float CardMiddle = PageMiddle - 19;
    private const float FairLine = PageMiddle + 359;

    private readonly ST14SupporterClientSystem _supporter;
    private readonly ST14TierStatus _status;
    private readonly ST14SupportTab _levelsTab;
    private readonly ST14SupportTab _perksTab;
    private readonly List<ST14TierCard> _cards = new();
    private readonly ST14SupportText _fairUnderCards;
    private readonly ST14SupportText _fairInFooter;
    private readonly ST14SupportSteps _steps;

    // seconds since the page came up
    private float _shown;

    public ST14SupportScreen() : base("ST14SupportBackground")
    {
        _supporter = _entMan.System<ST14SupporterClientSystem>();
        Scene.ScanlineAlpha = 0.12f;

        // cold light from above and warm light from below, over the stars
        Canvas.AddAt(new ST14StageLight(_protoMan) { Color = Color.FromHex("#3A4C78").WithAlpha(0.42f) }, new Vector2(0.5f, 0), new Vector2(0, -60),
            new Vector2(3000, 1500));
        Canvas.AddAt(new ST14StageLight(_protoMan) { Color = Color.FromHex("#7A4E17").WithAlpha(0.22f) }, new Vector2(0.5f, 1), new Vector2(0, 40),
            new Vector2(3200, 1000));

        // the header: the name of the screen, the pages in the middle, the level of the player
        Canvas.Add(new TextureRect
        {
            Texture = ST14HubStyle.Tex(ResCache, "mask_bottom.png"),
            Stretch = TextureRect.StretchMode.Scale,
            ModulateSelfOverride = Color.Black.WithAlpha(0.8f),
        }, Vector2.Zero, new Vector2(1, 0), Vector2.Zero, new Vector2(0, HeaderHeight + 40), new Vector2(0.5f, 0));
        Canvas.Add(new ST14FadingLine(ResCache) { Color = ST14HubStyle.NewsBar }, Vector2.Zero, new Vector2(1, 0), new Vector2(0, HeaderHeight - 2),
            new Vector2(0, 2), new Vector2(0.5f, 0));
        Canvas.AddAt(new ST14SupportText(ResCache, ST14HubFont.TextBlack, 41, Loc.GetString("st14-support-title").ToUpperInvariant()) { Color = ST14SupportArt.Gold },
            new Vector2(0.5f, 0), new Vector2(-Half, 62), new Vector2(600, 50), new Vector2(0, 0.5f));
        Canvas.AddAt(new ST14SupportText(ResCache, ST14HubFont.Italic, 18, Loc.GetString("st14-support-subtitle")) { Color = ST14SupportArt.Dim },
            new Vector2(0.5f, 0), new Vector2(1 - Half, 101), new Vector2(600, 30), new Vector2(0, 0.5f));

        _levelsTab = AddTab("st14-support-page-levels", -130, false);
        _perksTab = AddTab("st14-support-page-perks", 130, true);

        _status = new ST14TierStatus(ResCache, _protoMan);
        Canvas.AddAt(_status, new Vector2(0.5f, 0), new Vector2(Half, 74), new Vector2(560, 100), new Vector2(1, 0.5f));

        // the four sponsorships
        for (var tier = 1; tier <= ST14SupporterTiers.Max; tier++)
        {
            var openTier = tier;
            var card = new ST14TierCard(ResCache, _protoMan, tier, Tiers[tier - 1].Price, PerksOf(tier));
            card.OnOpen += key => OpenPerkOf(openTier, key);
            card.OnSubscribe += OpenBoosty;
            Canvas.AddAt(card, new Vector2(0.5f), new Vector2((tier - 2.5f) * CardStep, CardMiddle), ST14TierCard.CardSize);
            _cards.Add(card);
        }

        var fair = Loc.GetString("st14-support-fair");
        _fairUnderCards = new ST14SupportText(ResCache, ST14HubFont.Italic, 18, fair) { Color = ST14SupportArt.Dim, Align = ST14TextAlign.Center };
        Canvas.AddAt(_fairUnderCards, new Vector2(0.5f), new Vector2(0, FairLine), new Vector2(1700, 30));

        // the footer: the way back, how to get a sponsorship and the way to Boosty
        Canvas.Add(new PanelContainer { PanelOverride = ST14HubStyle.Flat(Color.FromHex("#090A0EF4")) }, new Vector2(0, 1), Vector2.One, Vector2.Zero,
            new Vector2(0, FooterHeight), new Vector2(0.5f, 1));
        Canvas.Add(new PanelContainer { PanelOverride = ST14HubStyle.Flat(ST14SupportArt.Faint(Color.White, 0.22f)) }, new Vector2(0, 1), Vector2.One,
            new Vector2(0, -FooterHeight), new Vector2(0, 1.5f), new Vector2(0.5f, 0));

        var back = new ST14SupportButton(ResCache, Loc.GetString("st14-support-back").ToUpperInvariant(), false)
        {
            Icon = "back",
            IconFirst = true,
            FontSize = 18,
            PressSound = ST14HubSound.Back,
        };
        back.OnPressed += _ => GoBack();
        Canvas.AddAt(back, new Vector2(0.5f, 1), new Vector2(-Half, -FooterHeight / 2), new Vector2(170, 60), new Vector2(0, 0.5f));

        _steps = new ST14SupportSteps(ResCache, Loc.GetString("st14-support-step-1"), Loc.GetString("st14-support-step-2"), Loc.GetString("st14-support-step-3"));
        _fairInFooter = new ST14SupportText(ResCache, ST14HubFont.Italic, 18, fair) { Color = ST14SupportArt.Dim };
        foreach (var line in new Control[] { _steps, _fairInFooter })
        {
            Canvas.AddAt(line, new Vector2(0.5f, 1), new Vector2(212 - Half, -FooterHeight / 2), new Vector2(1160, 50), new Vector2(0, 0.5f));
        }

        var boosty = new ST14SupportButton(ResCache, Loc.GetString("st14-support-boosty").ToUpperInvariant(), true, 18)
        {
            Icon = "link",
            FontSize = 22,
            ToolTip = BoostyUrl,
        };
        boosty.OnPressed += _ => OpenBoosty();
        Canvas.AddAt(boosty, new Vector2(0.5f, 1), new Vector2(Half, -FooterHeight / 2), new Vector2(390, 66), new Vector2(1, 0.5f));

        ShowPage(false);
        UpdateStatus();
        _supporter.TierChanged += UpdateStatus;
    }

    private ST14SupportTab AddTab(string loc, float x, bool perks)
    {
        var tab = new ST14SupportTab(ResCache, Loc.GetString(loc).ToUpperInvariant());
        tab.OnPressed += _ => ShowPage(perks);
        Canvas.AddAt(tab, new Vector2(0.5f, 0), new Vector2(x, 74), new Vector2(250, 60));
        return tab;
    }

    /// <summary>
    /// The lines on the card of a tier: all of the one below, then its own perks
    /// </summary>
    private static ST14CardPerk[] PerksOf(int tier)
    {
        var perks = new List<ST14CardPerk>();
        if (tier > 1)
            perks.Add(new ST14CardPerk(EverythingIcon, Loc.GetString("st14-support-everything", ("tier", ST14SupporterTiers.NameOf(tier - 1))), null));

        var own = Tiers[tier - 1].Perks;
        for (var i = 0; i < own.Length; i++)
        {
            perks.Add(new ST14CardPerk(own[i].Icon, Loc.GetString($"st14-support-tier-{tier}-perk-{i + 1}"), own[i].Page));
        }

        return perks.ToArray();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _supporter.TierChanged -= UpdateStatus;
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);

        if (newVisible)
            ShowPage(_supporter.Tier > 0);
        else
            SaveNow(); // what was changed right before leaving is kept too
    }

    private void OpenBoosty()
    {
        _uriOpener.OpenUri(BoostyUrl);
    }

    /// <summary>
    /// Opens the settings at a perk, or at the first one of a tier
    /// </summary>
    private void OpenPerkOf(int tier, string? key)
    {
        ShowPage(true);
        if (_perkPages.Find(p => key == null ? p.Tier == tier : p.Key == key) is { } page)
            OpenPerk(page);
    }

    private void ShowPage(bool perks)
    {
        if (perks && _perksPage == null)
            BuildPerks();

        _shown = 0;
        if (_perksPage != null)
            _perksPage.Visible = perks;
        if (perks)
            LoadCharacters();

        _levelsTab.Selected = !perks;
        _perksTab.Selected = perks;
        foreach (var card in _cards)
        {
            card.Visible = !perks;
        }

        _fairUnderCards.Visible = _steps.Visible = !perks;
        _fairInFooter.Visible = perks;
        Place();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        UpdateSaving(args.DeltaSeconds);

        if (_shown > 1)
            return;

        // a long frame while things load must not swallow the movement
        _shown += MathF.Min(args.DeltaSeconds, 0.04f);
        Place();
    }

    /// <summary>
    /// The cards come up one after another, the settings come in from the right
    /// </summary>
    private void Place()
    {
        if (_perksPage is { Visible: true })
        {
            var come = Eased(_shown / 0.3f);
            _perksPage.Modulate = Color.White.WithAlpha(come);
            Canvas.MoveTo(_perksPage, new Vector2(36 * (1 - come), PageMiddle));
            return;
        }

        for (var i = 0; i < _cards.Count; i++)
        {
            var come = Eased((_shown - i * 0.05f) / 0.32f);
            _cards[i].Modulate = Color.White.WithAlpha(come);
            Canvas.MoveTo(_cards[i], new Vector2((i - 1.5f) * CardStep, CardMiddle + 30 * (1 - come)));
        }

        _fairUnderCards.Modulate = Color.White.WithAlpha(Eased((_shown - 0.2f) / 0.3f));
    }

    private static float Eased(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return 1 - (1 - t) * (1 - t) * (1 - t);
    }

    private void UpdateStatus()
    {
        var tier = _supporter.Tier;
        _status.SetTier(tier);
        foreach (var card in _cards)
        {
            card.SetCurrent(tier);
        }

        UpdatePerks();
    }
}
