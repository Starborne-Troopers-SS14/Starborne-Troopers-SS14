using System.Linq;
using System.Numerics;
using Content.Client._ST14.Supporter;
using Content.Client.Clickable;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Supporter;
using Content.Shared.Preferences;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.MainHub.Support;

public sealed partial class ST14SupportScreen
{
    [Dependency] private IClickMapManager _clickMaps = default!;

    // the page in canvas units: the list, the stage and the tools side by side
    private const float ListWidth = 440;
    private const float ToolsWidth = 484;
    private const float PanelGap = 24;
    private const float PanelHeight = 770;
    private const float ToolsSide = 34;
    private const float ToolsTop = 162;
    private const float StateHeight = 92;

    // what is changed goes to the disk and to the server once the player lets go of it
    private const float SaveAfter = 0.6f;
    private const float KeptFor = 2.6f;

    private ST14CanvasLayout? _perksPage;
    private readonly List<PerkPage> _perkPages = new();
    private PerkPage? _openPerk;
    private ST14SupportText _toolsTitle = default!;
    private ST14SupportText _toolsText = default!;
    private ST14SupportText _stageTitle = default!;
    private ST14PerkState _perkState = default!;
    private float _saveIn = -1;
    private float _kept;

    private ST14ChatStage _chat = default!;
    private ST14GhostStage _ghost = default!;
    private ST14WeaponStage _weaponStage = default!;
    private ST14CreditsStage _credits = default!;
    private ST14CosmeticsStage _cosmetics = default!;
    private ST14FigurineView _figurine = default!;
    private ST14SupportText _figurineName = default!;
    private ST14TileGrid _characterGrid = default!;
    private readonly List<(EntityPrototype Prototype, ST14PixelPicture Picture, ST14PickTile Tile)> _weapons = new();
    private int _weapon;
    private ST14SupportInput _nickname = default!;
    private ST14SupportText _nicknameLeft = default!;

    /// <summary>
    /// A perk: its row in the list, the picture of what comes out of it and the tools to set it up. The texts are in the
    /// locale under its key
    /// </summary>
    private sealed record PerkPage(string Key, int Tier, ST14PerkRow Row, Control Stage, Control Tools, bool Soon);

    /// <summary>
    /// The page is made when it is opened for the first time, most players never come here
    /// </summary>
    private void BuildPerks()
    {
        _perksPage = new ST14CanvasLayout();
        Canvas.AddAt(_perksPage, new Vector2(0.5f), new Vector2(0, PageMiddle),
            new Vector2(ListWidth + ToolsWidth + PanelGap * 2 + ST14PerkStage.StageSize.X, PanelHeight));

        // the list of perks, and what waits for a supporter outside of the game
        var list = AddPanel(0, ListWidth);
        Put(list, Caption("st14-support-choose"), 36, 26, 370, 30);
        var discord = new ST14SupportButton(ResCache, Loc.GetString("st14-support-discord"), false, 14)
        {
            Icon = "link",
            FontSize = 17,
            ToolTip = ST14HubScreen.DiscordUrl,
        };
        discord.OnPressed += _ => _uriOpener.OpenUri(ST14HubScreen.DiscordUrl);
        Put(list, discord, 16, PanelHeight - 76, ListWidth - 32, 60);

        // the stage
        var stage = AddPanel(ListWidth + PanelGap, ST14PerkStage.StageSize.X);
        Put(stage, new ST14StageLight(_protoMan), 60, 60, 700, 650);
        _stageTitle = new ST14SupportText(ResCache, ST14HubFont.TextSemiBold, 16) { Color = ST14SupportArt.Dim, Align = ST14TextAlign.Center };

        // the tools
        var tools = AddPanel(ListWidth + PanelGap * 2 + ST14PerkStage.StageSize.X, ToolsWidth);
        _toolsTitle = new ST14SupportText(ResCache, ST14HubFont.TextBlack, 29) { Color = ST14SupportArt.Gold };
        _toolsText = new ST14SupportText(ResCache, ST14HubFont.TextMedium, 17) { Color = ST14SupportArt.Body, Paragraph = true };
        Put(tools, _toolsTitle, ToolsSide, 24, ToolsWidth - ToolsSide * 2, 44);
        Put(tools, _toolsText, ToolsSide, 74, ToolsWidth - ToolsSide * 2, 78);
        _perkState = new ST14PerkState(ResCache);
        _perkState.OnSubscribe += OpenBoosty;
        Put(tools, _perkState, 0, PanelHeight - StateHeight, ToolsWidth, StateHeight);

        // the perks themselves
        _chat = new ST14ChatStage(ResCache, _player.LocalSession?.Name ?? "?");
        _ghost = new ST14GhostStage(_protoMan);
        AddPerk(list, stage, tools, "ooc", "chat", 1, _chat, ColorTools(ST14CVars.PerkOocColor, ST14ChatStage.Channel, ShowOocColor));
        AddPerk(list, stage, tools, "ghost", "ghost", 2, _ghost, ColorTools(ST14CVars.PerkGhostColor, Color.White, ShowGhostColor));
        _weaponStage = new ST14WeaponStage(ResCache, _protoMan);
        AddPerk(list, stage, tools, "weapon", "tag", 2, _weaponStage, WeaponTools());
        AddPerk(list, stage, tools, "figurine", "figurine", 3, FigurineStage(), FigurineTools());
        _cosmetics = new ST14CosmeticsStage(ResCache, _protoMan);
        AddPerk(list, stage, tools, "cosmetics", "cosmetics", 3, _cosmetics, new ST14PerkFacts(ResCache, 128,
            (string.Empty, 3, Loc.GetString("st14-support-tier-3-perk-3")),
            (string.Empty, 4, Loc.GetString("st14-support-tier-4-perk-2"))), true);
        _credits = new ST14CreditsStage(ResCache);
        AddPerk(list, stage, tools, "mention", "mention", 4, _credits, new ST14PerkFacts(ResCache, 84,
            ("mention", 0, Loc.GetString("st14-support-mention-first")),
            ("tag", 0, Loc.GetString("st14-support-mention-large")),
            ("tick", 0, Loc.GetString("st14-support-mention-self"))));
        Put(stage, _stageTitle, 40, 26, ST14PerkStage.StageSize.X - 80, 30);

        ShowOocColor(Saved(ST14CVars.PerkOocColor));
        ShowGhostColor(Saved(ST14CVars.PerkGhostColor));
        SelectWeapon(Math.Max(0, _weapons.FindIndex(w => w.Prototype.ID == _cfg.GetCVar(ST14CVars.PerkWeapon))));
        OpenPerk(_perkPages[0]);
        UpdatePerks();
    }

    private ST14CanvasLayout AddPanel(float x, float width)
    {
        var panel = new ST14CanvasLayout();
        panel.AddFull(new ST14Sheet(ST14SupportArt.Sheet(ResCache, "glass", 24), ST14SupportArt.Sheet(ResCache, "line", 24, ST14SupportArt.Faint(Color.White, 0.22f))));
        Put(_perksPage!, panel, x, 0, width, PanelHeight);
        return panel;
    }

    /// <summary>
    /// A small grey heading
    /// </summary>
    private ST14SupportText Caption(string loc)
    {
        return new ST14SupportText(ResCache, ST14HubFont.TextSemiBold, 16, Loc.GetString(loc).ToUpperInvariant()) { Color = ST14SupportArt.Dim };
    }

    private static T Put<T>(ST14CanvasLayout canvas, T control, float x, float y, float width, float height) where T : Control
    {
        return canvas.AddAt(control, Vector2.Zero, new Vector2(x, y), new Vector2(width, height), Vector2.Zero);
    }

    private void AddPerk(ST14CanvasLayout list, ST14CanvasLayout stage, ST14CanvasLayout tools, string key, string icon, int tier, Control picture, Control tool,
        bool soon = false)
    {
        var row = new ST14PerkRow(ResCache, _protoMan, icon, Loc.GetString($"st14-support-{key}"), tier);
        var page = new PerkPage(key, tier, row, picture, tool, soon);
        row.OnPressed += _ => OpenPerk(page);
        Put(list, row, 16, 70 + _perkPages.Count * 98, ListWidth - 32, 88);
        stage.AddFull(picture);
        Put(tools, tool, ToolsSide, ToolsTop, ToolsWidth - ToolsSide * 2, PanelHeight - StateHeight - ToolsTop - 14);
        _perkPages.Add(page);
    }

    private void OpenPerk(PerkPage page)
    {
        _openPerk = page;
        _kept = 0;
        foreach (var other in _perkPages)
        {
            other.Row.Selected = other == page;
            other.Stage.Visible = other.Tools.Visible = other == page;
        }

        _toolsTitle.Text = Loc.GetString($"st14-support-{page.Key}");
        _toolsText.Text = Loc.GetString($"st14-support-{page.Key}-text");
        _stageTitle.Text = Loc.GetString($"st14-support-{page.Key}-stage").ToUpperInvariant();
        UpdatePerkState();
    }

    #region Keeping what is picked

    /// <summary>
    /// Keeps a choice in the client cvars. It goes to the server a moment later, which uses it if the tier allows
    /// </summary>
    private void Keep<T>(CVarDef<T> cvar, T value) where T : notnull
    {
        _cfg.SetCVar(cvar, value);
        _saveIn = SaveAfter;
        UpdatePerks();
    }

    private void SaveNow()
    {
        if (_saveIn < 0)
            return;

        _saveIn = -1;
        _cfg.SaveToFile();
        _supporter.SendChoices();
    }

    private void UpdateSaving(float seconds)
    {
        if (_kept > 0)
        {
            _kept -= seconds;
            if (_kept <= 0)
                UpdatePerkState();
        }

        if (_saveIn < 0)
            return;

        _saveIn -= seconds;
        if (_saveIn > 0)
            return;

        _saveIn = 0;
        SaveNow();
        _kept = KeptFor;
        UpdatePerkState();
        _perkState.Flash();
    }

    #endregion

    /// <summary>
    /// What is set for every perk, in the list
    /// </summary>
    private void UpdatePerks()
    {
        if (_perksPage == null)
            return;

        foreach (var page in _perkPages)
        {
            page.Row.Locked = page.Tier > _supporter.Tier;
            page.Row.Chip = null;
            if (page.Soon)
            {
                page.Row.Value = Loc.GetString("st14-support-soon");
                continue;
            }

            if (page.Row.Locked)
            {
                page.Row.Value = Loc.GetString("st14-support-opens", ("tier", ST14SupporterTiers.Numerals[page.Tier]));
                continue;
            }

            switch (page.Key)
            {
                case "ooc":
                case "ghost":
                    var color = Saved(page.Key == "ooc" ? ST14CVars.PerkOocColor : ST14CVars.PerkGhostColor);
                    page.Row.Chip = color;
                    page.Row.Value = color is { } picked ? ST14ColorPicker.Number(picked) : Loc.GetString("st14-support-value-plain");
                    break;
                case "weapon":
                    page.Row.Value = Nickname() is { Length: > 0 } name ? $"«{name}»" : Loc.GetString("st14-support-value-none");
                    break;
                case "figurine":
                    page.Row.Value = FigurineCharacter()?.Name ?? Loc.GetString("st14-support-value-none");
                    break;
                case "mention":
                    page.Row.Value = Loc.GetString("st14-support-value-on");
                    break;
            }
        }

        UpdatePerkState();
    }

    private void UpdatePerkState()
    {
        if (_openPerk is not { } page)
            return;

        if (page.Soon)
        {
            _perkState.Show("soon", ST14SupportArt.Gold, Loc.GetString("st14-support-soon"), Loc.GetString("st14-support-soon-text"), false);
            return;
        }

        if (page.Tier > _supporter.Tier)
        {
            _perkState.Show("lock", ST14SupporterTiers.Colors[page.Tier], Loc.GetString("st14-support-opens", ("tier", ST14SupporterTiers.Numerals[page.Tier])),
                Loc.GetString(_kept > 0 ? "st14-support-kept-locked" : "st14-support-try"), true);
            return;
        }

        _perkState.Show("tick", ST14SupportArt.Good, Loc.GetString(_kept > 0 ? "st14-support-kept" : "st14-support-works"),
            Loc.GetString($"st14-support-{page.Key}-works"), false);
    }

    #region Colours

    private Color? Saved(CVarDef<string> cvar)
    {
        return Color.TryFromHex(_cfg.GetCVar(cvar), out var color) ? color : null;
    }

    private Control ColorTools(CVarDef<string> cvar, Color plain, Action<Color?> show)
    {
        var tools = new ST14CanvasLayout();
        var picker = new ST14ColorPicker(ResCache, _protoMan, Saved(cvar), plain);
        picker.OnPicked += color =>
        {
            show(color);
            Keep(cvar, color?.ToHex() ?? string.Empty);
        };
        Put(tools, picker, 0, 0, ST14ColorPicker.PickerSize.X, ST14ColorPicker.PickerSize.Y);
        return tools;
    }

    private void ShowOocColor(Color? color)
    {
        _chat.NameColor = color;
    }

    private void ShowGhostColor(Color? color)
    {
        _ghost.Color = color ?? Color.White;
    }

    #endregion

    #region The name of a weapon

    private Control WeaponTools()
    {
        var tools = new ST14CanvasLayout();
        var grid = new ST14TileGrid(2, 84);
        var sprites = _entMan.System<SpriteSystem>();

        // the guns of the troopers, the tool pistol of the engineer is not a weapon to name
        foreach (var prototype in _protoMan.EnumeratePrototypes<EntityPrototype>()
                     .Where(p => !p.Abstract && p.ID.StartsWith("ST14Weapon") && !p.ID.Contains("Engineer") && p.Components.ContainsKey("Gun"))
                     .OrderBy(p => p.Name))
        {
            var index = _weapons.Count;
            var picture = new ST14PixelPicture(sprites, _clickMaps, prototype);
            var tile = new ST14PickTile(ResCache, false) { Title = prototype.Name, OnPicture = (handle, room) => picture.Draw(handle, room) };
            tile.OnPressed += _ =>
            {
                SelectWeapon(index);
                Keep(ST14CVars.PerkWeapon, prototype.ID);
            };
            grid.AddChild(tile);
            _weapons.Add((prototype, picture, tile));
        }

        var scroll = new ScrollContainer { HScrollEnabled = false };
        scroll.AddChild(grid);
        Put(tools, scroll, 0, 0, 416, 366);

        Put(tools, Caption("st14-support-weapon-name"), 0, 386, 300, 26);
        _nicknameLeft = new ST14SupportText(ResCache, ST14HubFont.TextMedium, 16) { Color = ST14SupportArt.Dim, Align = ST14TextAlign.Right };
        Put(tools, _nicknameLeft, 316, 386, 100, 26);

        _nickname = new ST14SupportInput(ResCache, ST14HubFont.TextSemiBold, 21,
            text => text.Length <= ST14PerkChoicesEvent.MaxNickname && !text.Any(c => ST14PerkChoicesEvent.NotInNickname.Contains(c)));
        _nickname.Edit.PlaceHolder = Loc.GetString("st14-support-weapon-hint");
        // one kept before these signs were turned down may still have them
        _nickname.Edit.Text = new string(_cfg.GetCVar(ST14CVars.PerkNickname)
            .Where(c => !ST14PerkChoicesEvent.NotInNickname.Contains(c))
            .Take(ST14PerkChoicesEvent.MaxNickname)
            .ToArray());
        _nickname.Edit.OnTextChanged += _ =>
        {
            // the gun in the picture is the one that gets the name
            if (_weapons.Count > 0)
                _cfg.SetCVar(ST14CVars.PerkWeapon, _weapons[_weapon].Prototype.ID);
            ShowWeapon();
            Keep(ST14CVars.PerkNickname, Nickname());
        };
        // no need to wait for who says that they are done
        _nickname.Edit.OnTextEntered += _ => _saveIn = MathF.Min(_saveIn, 0);
        Put(tools, _nickname, 0, 418, 416, 56);
        return tools;
    }

    private string Nickname()
    {
        return _nickname.Edit.Text.Trim();
    }

    private void SelectWeapon(int index)
    {
        if (_weapons.Count == 0)
            return;

        _weapon = Math.Clamp(index, 0, _weapons.Count - 1);
        for (var i = 0; i < _weapons.Count; i++)
        {
            _weapons[i].Tile.Selected = i == _weapon;
        }

        ShowWeapon();
    }

    private void ShowWeapon()
    {
        _nicknameLeft.Text = $"{_nickname.Edit.Text.Length} / {ST14PerkChoicesEvent.MaxNickname}";
        if (_weapons.Count == 0)
            return;

        var (prototype, picture, _) = _weapons[_weapon];
        var name = Nickname();
        _weaponStage.Gun = picture;
        _weaponStage.Plate = name.Length == 0 ? prototype.Name : Loc.GetString("st14-weapon-nickname", ("weapon", prototype.Name), ("nickname", name));
    }

    #endregion

    #region The figurine

    private Control FigurineStage()
    {
        var stage = new ST14CanvasLayout();
        _figurine = new ST14FigurineView(ResCache, _entMan, _protoMan);
        Put(stage, _figurine, 60, 80, ST14PerkStage.StageSize.X - 120, 560);
        _figurineName = new ST14SupportText(ResCache, ST14HubFont.TextBold, 26) { Color = ST14SupportArt.Gold, Align = ST14TextAlign.Center };
        Put(stage, _figurineName, 60, 668, ST14PerkStage.StageSize.X - 120, 44);
        return stage;
    }

    private Control FigurineTools()
    {
        var tools = new ST14CanvasLayout();
        _characterGrid = new ST14TileGrid(1, 86);
        var scroll = new ScrollContainer { HScrollEnabled = false };
        scroll.AddChild(_characterGrid);
        tools.AddFull(scroll);
        return tools;
    }

    /// <summary>
    /// The one who follows the selection first, then every trooper of the player. The hive has no figurines
    /// </summary>
    private void LoadCharacters()
    {
        if (_perksPage == null)
            return;

        _characterGrid.RemoveAllChildren();
        AddCharacter(ST14PerkChoicesEvent.SelectedCharacter, Selected(), true);
        if (_prefs.Preferences is { } preferences)
        {
            foreach (var (slot, character) in preferences.Characters.OrderBy(c => c.Key))
            {
                if (SharedST14FigurineSystem.CanShow(character))
                    AddCharacter(slot, character, false);
            }
        }

        ShowFigurine();
        _credits.SetPlayer(JobOf(Selected()), Selected()?.Name ?? "Johnny Rico", _player.LocalSession?.Name ?? "?");
        _cosmetics.Trooper = FigurineCharacter() is { } trooper ? PictureOf(trooper) : null;
    }

    private void AddCharacter(int slot, HumanoidCharacterProfile? character, bool follows)
    {
        var picture = character != null && SharedST14FigurineSystem.CanShow(character) ? PictureOf(character) : null;
        var shader = _protoMan.Index(ST14FigurineSystem.PictureShader).Instance();
        var tile = new ST14PickTile(ResCache, true)
        {
            Title = follows ? Loc.GetString("st14-support-figurine-follows") : character!.Name,
            Text = follows ? character?.Name ?? string.Empty : string.Empty,
            Selected = slot == PickedSlot(),
            OnPicture = (handle, room) => ST14FigurineView.DrawPortrait(handle, shader, picture, room),
        };
        tile.OnPressed += _ =>
        {
            Keep(ST14CVars.PerkFigurine, slot);
            foreach (var other in _characterGrid.Children.OfType<ST14PickTile>())
            {
                other.Selected = other == tile;
            }

            ShowFigurine();
        };
        _characterGrid.AddChild(tile);
    }

    /// <summary>
    /// The job the character wants most, the credits put it before the name
    /// </summary>
    private string JobOf(HumanoidCharacterProfile? character)
    {
        var wanted = character?.JobPriorities.Where(p => p.Value != JobPriority.Never).OrderByDescending(p => p.Value).Select(p => p.Key).ToList();
        return wanted is { Count: > 0 } && _protoMan.TryIndex(wanted[0], out var job) ? job.LocalizedName : string.Empty;
    }

    private ST14FigurinePicture PictureOf(HumanoidCharacterProfile character)
    {
        var figurines = _entMan.System<ST14FigurineSystem>();
        return figurines.GetPicture(figurines.GetLook(character, _player.LocalSession));
    }

    private HumanoidCharacterProfile? Selected()
    {
        return _prefs.ServerDataLoaded ? _prefs.Preferences?.SelectedCharacter : null;
    }

    /// <summary>
    /// The slot the player picked, or the selection when that one is gone or has joined the hive
    /// </summary>
    private int PickedSlot()
    {
        var slot = _cfg.GetCVar(ST14CVars.PerkFigurine);
        return _prefs.Preferences is { } preferences && preferences.Characters.TryGetValue(slot, out var character) && SharedST14FigurineSystem.CanShow(character)
            ? slot
            : ST14PerkChoicesEvent.SelectedCharacter;
    }

    /// <summary>
    /// The character the server would make the figurine of, none while a bug is selected
    /// </summary>
    private HumanoidCharacterProfile? FigurineCharacter()
    {
        var slot = PickedSlot();
        var character = slot == ST14PerkChoicesEvent.SelectedCharacter ? Selected() : _prefs.Preferences!.Characters[slot];
        return character != null && SharedST14FigurineSystem.CanShow(character) ? character : null;
    }

    private void ShowFigurine()
    {
        var character = FigurineCharacter();
        _figurine.SetLook(character == null ? null : _entMan.System<ST14FigurineSystem>().GetLook(character, _player.LocalSession));
        _figurineName.Text = character?.Name ?? Loc.GetString("st14-support-figurine-bug");
        UpdatePerks();
    }

    #endregion
}
