using System.Linq;
using System.Numerics;
using Content.Client._ST14.Supporter;
using Content.Client.Lobby;
using Content.Shared._ST14.MainHub;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// "Support" screen of the main menu and the lobby, built of their parts: the band of news above, the bar with the pages
/// below, a drawn picture with a golden slogan behind the windows. It has two pages: the four sponsorships as posters side by
/// side, and all of their perks in one place, each set up beside a picture of what comes out of it. Supporters come in on
/// the second one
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

    // the pictures behind the two pages
    private static readonly ProtoId<ST14HubScenePrototype> LevelsScene = "ST14SupportCity";
    private static readonly ProtoId<ST14HubScenePrototype> PerksScene = "ST14SupportCorridor";

    private const int NewsCount = 3;

    // canvas units, all of it is measured from the middle of the screen: the band, the windows and the bar stay in line with
    // each other in a window of any shape. Half the width of everything, the lower edge of the band of news, and the middle
    // between it and the bar
    private const float Half = 930;
    private const float BandBottom = 85;
    private const float PageMiddle = (BandBottom - ST14HubStyle.HubBarClear) / 2;

    // the slogan stands over the windows, both together fill the page
    private const float SloganLine = PageMiddle - 366;
    private const float WindowsMiddle = PageMiddle + 57;
    private const float CardStep = 470;

    // what stands in the bar: the pages, the steps, the way to Boosty and the way out
    private static readonly (float Left, float Width) LevelsTab = (-Half, 190);
    private static readonly (float Left, float Width) PerksTab = (-Half + 205, 305);
    private static readonly (float Left, float Width) Steps = (-Half + 545, 785);
    private static readonly (float Left, float Width) Boosty = (Half - 480, 390);
    private static readonly (float Left, float Width) Exit = (Half - 60, 60);

    private readonly ST14SupporterClientSystem _supporter;
    private readonly ST14TierStatus _status;
    private readonly ST14HubCategoryButton _levelsTab;
    private readonly ST14HubCategoryButton _perksTab;
    private readonly ST14LabelFitGroup _tabFits = new();
    private readonly List<ST14TierCard> _cards = new();
    private readonly ST14Slogan _slogan;

    // seconds since the page came up
    private float _shown;

    public ST14SupportScreen() : base(LevelsScene)
    {
        _supporter = _entMan.System<ST14SupporterClientSystem>();
        // the pictures of the settings have their own lines
        Scene.ScanlineAlpha = 0;

        _status = new ST14TierStatus(ResCache, _protoMan);
        AddBand();

        _slogan = new ST14Slogan(ResCache, 54, -1.7f);
        Canvas.AddAt(_slogan, new Vector2(0.5f), new Vector2(0, SloganLine), new Vector2(1500, 90));

        // the four sponsorships
        for (var tier = 1; tier <= ST14SupporterTiers.Max; tier++)
        {
            var openTier = tier;
            var card = new ST14TierCard(ResCache, _protoMan, tier, Tiers[tier - 1].Price, PerksOf(tier));
            card.OnOpen += key => OpenPerkOf(openTier, key);
            card.OnSubscribe += OpenBoosty;
            Canvas.AddAt(card, new Vector2(0.5f), new Vector2((tier - 2.5f) * CardStep, WindowsMiddle), ST14TierCard.CardSize);
            _cards.Add(card);
        }

        // the bar of the main menu, what a sponsorship is not stands in the line over it like the state of the server there
        AddBar(Canvas, ResCache);
        Canvas.AddAt(new ST14SupportText(ResCache, ST14HubFont.Italic, 20, Loc.GetString("st14-support-fair")) { Color = Color.White, Align = ST14TextAlign.Center },
            new Vector2(0.5f, 1), new Vector2(0, -(ST14HubStyle.HubBarHeight - ST14HubStyle.HubBarTop / 2)), new Vector2(Half * 2, 32));

        _levelsTab = AddTab("levels", "tab_eagle", LevelsTab, false);
        _perksTab = AddTab("perks", "tab_medal", PerksTab, true);
        AddToBar(new ST14SupportSteps(ResCache, Loc.GetString("st14-support-step-1"), Loc.GetString("st14-support-step-2"), Loc.GetString("st14-support-step-3")),
            Steps, 60);

        var boosty = new ST14SupportButton(ResCache, Loc.GetString("st14-support-boosty").ToUpperInvariant())
        {
            Icon = "link",
            Tint = ST14HubStyle.Orange,
            ToolTip = BoostyUrl,
        };
        boosty.OnPressed += _ => OpenBoosty();
        AddToBar(boosty, Boosty, 64);

        var exit = new ST14HubIconButton(ST14HubStyle.Tex(ResCache, "exit.png"), ST14HubStyle.Gold)
        {
            PressSound = ST14HubSound.Back,
            ToolTip = Loc.GetString("st14-hub-war-back"),
        };
        exit.OnPressed += _ => GoBack();
        AddToBar(exit, Exit, 60);

        ShowPage(false);
        UpdateStatus();
        _supporter.TierChanged += UpdateStatus;
    }

    /// <summary>
    /// The band of news of the main menu with the seal of the Federation at its start and the level of the player at its end
    /// </summary>
    private void AddBand()
    {
        const float height = 50;
        const float middle = BandBottom - height / 2;

        // over the whole width of the screen
        void AddAcross(Control part, float y, float tall)
        {
            Canvas.Add(part, Vector2.Zero, new Vector2(1, 0), new Vector2(0, y), new Vector2(0, tall), new Vector2(0.5f, 0));
        }

        TextureRect Strip(string texture, Color color)
        {
            return new TextureRect
            {
                Texture = ST14HubStyle.Tex(ResCache, texture),
                Stretch = TextureRect.StretchMode.Scale,
                ModulateSelfOverride = color,
            };
        }

        // the band lets light through, over a day sky it needs the dark it has in the main menu
        AddAcross(Strip("mask_bottom.png", ST14HubStyle.NewsFade), 0, 230);
        AddAcross(new PanelContainer { PanelOverride = ST14HubStyle.Flat(Color.Black.WithAlpha(0.85f)) }, BandBottom - height, height);
        AddAcross(Strip("objectivebanner.png", ST14HubStyle.NewsBar), BandBottom - height, height);

        var line = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 25 };
        var title = ST14HubStyle.Label(ResCache, Loc.GetString("st14-support-title"), ST14HubFont.Regular, 27, ST14HubStyle.News);
        title.VAlign = Label.VAlignMode.Center;
        line.AddChild(title);
        line.AddChild(new ST14NewsTicker(ResCache, 27)
        {
            Color = ST14HubStyle.News,
            HorizontalExpand = true,
            Text = string.Join("     ///     ", Enumerable.Range(1, NewsCount).Select(i => Loc.GetString($"st14-support-news-{i}"))),
        });
        Canvas.AddAt(line, new Vector2(0.5f, 0), new Vector2(92 - Half, middle), new Vector2(Half * 2 - 92 - 640, height), new Vector2(0, 0.5f));

        Canvas.AddAt(new TextureRect { Texture = ST14SupportArt.Tex(ResCache, "seal"), Stretch = TextureRect.StretchMode.Scale },
            new Vector2(0.5f, 0), new Vector2(-Half, middle), new Vector2(76, 76), new Vector2(0, 0.5f));
        Canvas.AddAt(_status, new Vector2(0.5f, 0), new Vector2(Half, middle), new Vector2(620, 84), new Vector2(1, 0.5f));
    }

    /// <summary>
    /// Places a part in the middle of the grey band of the bar
    /// </summary>
    private void AddToBar(Control part, (float Left, float Width) place, float height)
    {
        Canvas.AddAt(part, new Vector2(0.5f, 1), new Vector2(place.Left, -ST14HubStyle.HubBarCenter), new Vector2(place.Width, height), new Vector2(0, 0.5f));
    }

    private ST14HubCategoryButton AddTab(string page, string icon, (float Left, float Width) place, bool perks)
    {
        var tab = new ST14HubCategoryButton(ResCache, Loc.GetString($"st14-support-page-{page}"), ST14SupportArt.Tex(ResCache, icon)) { FitGroup = _tabFits };
        tab.OnPressed += _ => ShowPage(perks);
        AddToBar(tab, place, 60);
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

        Scene.SetScene(perks ? PerksScene : LevelsScene);
        _slogan.Text = Loc.GetString(perks ? "st14-support-slogan-perks" : "st14-support-slogan-levels");
        _levelsTab.Selected = !perks;
        _perksTab.Selected = perks;
        foreach (var card in _cards)
        {
            card.Visible = !perks;
        }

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
            Canvas.MoveTo(_perksPage, new Vector2(36 * (1 - come), WindowsMiddle));
            return;
        }

        for (var i = 0; i < _cards.Count; i++)
        {
            var come = Eased((_shown - i * 0.05f) / 0.32f);
            _cards[i].Modulate = Color.White.WithAlpha(come);
            Canvas.MoveTo(_cards[i], new Vector2((i - 1.5f) * CardStep, WindowsMiddle + 30 * (1 - come)));
        }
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
