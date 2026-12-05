using System.Linq;
using System.Numerics;
using System.Text;
using Content.Shared._ST14.MainHub;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Galaxy;

public enum ST14GalaxyLevel : byte
{
    Galaxy,
    Sector,
    Dive,
    Surface,
}

/// <summary>
/// Galactic war map in the way of the war table of Helldivers 2: the Milky Way split into rings of sectors around Earth,
/// a sector opens with its planets, a click on the war planet dives into it, and there the planet turns under the mouse
/// with its surface split into hex sectors where troopers land
/// </summary>
public sealed partial class ST14GalaxyMapScreen : ST14WarScreenBase
{
    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private const float PanelInset = 0.28f;
    private const float DiveTime = 0.9f;
    private const float GlobeZoom = 0.8f;
    private static readonly Vector2 PanelSize = new(520, 800);
    private const float CommandButtonY = 136;
    private const float OrderLineHeight = 30;
    private const float PanelPad = 30;

    // action buttons of a panel sit on its bottom edge, counted up from it, so whatever is laid out above can grow without them moving
    private const float ButtonHeight = 62;
    private const float ButtonGap = 14;
    private const float BottomMargin = 26;

    private static float BottomButton(int row)
    {
        return PanelSize.Y - BottomMargin - ButtonHeight - row * (ButtonHeight + ButtonGap);
    }

    private readonly ST14GalaxyTextures _textures = new();
    private readonly Dictionary<string, ST14PlanetWar> _wars = new();
    private readonly Dictionary<string, int> _stagings = new();
    private readonly Dictionary<string, int> _targets = new();
    private readonly ST14GalaxyMapView _map;
    private readonly ST14PlanetGlobe _surface;
    private readonly PanelContainer _panelBack;
    private readonly ST14CanvasLayout _panel;
    private readonly Label _path;
    private readonly Label _stats;
    private readonly Label _hint;
    private readonly Dictionary<ST14GalaxyFaction, Label> _orderLines = new();
    private readonly ST14CommandTab _commandButton;
    private ST14CommandMenu? _menu;
    private ST14GalaxyFaction _turn = ST14GalaxyFaction.Federation;

    private ST14GalaxyLevel _level;
    private ST14GalaxySectorPrototype? _sector;
    private ST14GalaxyPlanetPrototype? _planet;
    private float _dive;
    private readonly HashSet<ST14GalaxyFaction> _commandSides = new();
    private bool _listening;

    /// <summary>
    /// A landing was ordered: into the lobby
    /// </summary>
    public event Action? OnLanding;

    public ST14GalaxyMapScreen() : base("ST14HubGalaxyMap")
    {
        IoCManager.InjectDependencies(this);

        _map = new ST14GalaxyMapView(_prototypes, ResCache, _textures);
        _map.OnSectorClicked += SectorClicked;
        _map.OnPlanetClicked += Dive;
        _map.OnEmptyClicked += () =>
        {
            if (_level != ST14GalaxyLevel.Galaxy)
                GoBack();
        };
        _map.OnBackClicked += GoBack;
        Canvas.AddFull(_map);

        _surface = new ST14PlanetGlobe(_textures)
        {
            Visible = false,
            Zoom = GlobeZoom,
            MinZoom = 0.6f,
            MaxZoom = 1.05f,
        };
        _surface.OnCellSelected += cell => BuildSurfacePanel(cell);
        _surface.OnRightClicked += GoBack;
        // clear of the header and of the bottom bar
        Canvas.AddAt(_surface, new Vector2(0.5f, 0.5f), new Vector2(-270, -45), new Vector2(860, 860));

        // header: title, where the map is, and the state of the war on the right
        var title = ST14HubStyle.Label(ResCache, Loc.GetString("st14-galaxy-title").ToUpperInvariant(), ST14HubFont.Black, 38,
            ST14HubStyle.GoldLight, shadow: true);
        Canvas.AddAt(title, Vector2.Zero, new Vector2(60, 36), new Vector2(1000, 56), Vector2.Zero);

        _path = ST14HubStyle.Label(ResCache, string.Empty, ST14HubFont.Regular, 19, ST14HubStyle.Gold, shadow: true);
        Canvas.AddAt(_path, Vector2.Zero, new Vector2(62, 96), new Vector2(1200, 32), Vector2.Zero);

        _stats = ST14HubStyle.Label(ResCache, string.Empty, ST14HubFont.Medium, 18, ST14HubStyle.GoldLight, shadow: true);
        _stats.Align = Label.AlignMode.Right;
        Canvas.AddAt(_stats, new Vector2(1, 0), new Vector2(-60, 44), new Vector2(800, 30), new Vector2(1, 0));

        var legend = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            Align = BoxContainer.AlignMode.End,
            SeparationOverride = 18,
        };
        foreach (var faction in new[] { ST14GalaxyFaction.Federation, ST14GalaxyFaction.Arachnid })
        {
            legend.AddChild(new PanelContainer
            {
                PanelOverride = ST14HubStyle.Flat(ST14GalaxyColors.Of(faction)),
                MinSize = new Vector2(12, 12),
                VerticalAlignment = VAlignment.Center,
            });
            var name = ST14HubStyle.Label(ResCache, FactionName(faction).ToUpperInvariant(), ST14HubFont.Regular, 15,
                new Color(0.85f, 0.88f, 0.92f), shadow: true);
            name.VAlign = Label.VAlignMode.Center;
            legend.AddChild(name);
        }
        Canvas.AddAt(legend, new Vector2(1, 0), new Vector2(-60, 82), new Vector2(800, 28), new Vector2(1, 0));

        // the standing orders of the commands, each side reads its own
        var orderY = 132f;
        foreach (var side in ST14GalaxyWarRules.Sides)
        {
            var line = ST14HubStyle.Label(ResCache, string.Empty, ST14HubFont.Medium, 18,
                side == ST14GalaxyFaction.Arachnid ? ST14GalaxyColors.Arachnid : ST14HubStyle.Orange, shadow: true);
            line.Visible = false;
            Canvas.AddAt(line, Vector2.Zero, new Vector2(62, orderY), new Vector2(1300, 30), Vector2.Zero);
            _orderLines[side] = line;
            orderY += OrderLineHeight;
        }

        // the planning table of the High Command, only for its members. It stands under the header, clear of the map and the side panel
        _commandButton = new ST14CommandTab(ResCache)
        {
            Text = Loc.GetString("st14-hq-open").ToUpperInvariant(),
            Visible = false,
        };
        _commandButton.OnPressed += _ => OpenCommandMenu();
        Canvas.AddAt(_commandButton, Vector2.Zero, new Vector2(60, CommandButtonY), new Vector2(360, 56), Vector2.Zero);

        // side panel, its content is rebuilt for every level
        _panelBack = new PanelContainer
        {
            PanelOverride = ST14HubStyle.Flat(new Color(0.02f, 0.035f, 0.06f, 0.86f), ST14HubStyle.Gold.WithAlpha(0.45f), 1.5f),
            // clicks on the panel must not reach the map below and count as a click into empty space
            MouseFilter = MouseFilterMode.Stop,
            Visible = false,
        };
        Canvas.AddAt(_panelBack, new Vector2(1, 0.5f), new Vector2(-40, -25), PanelSize, new Vector2(1, 0.5f));
        _panel = new ST14CanvasLayout { Visible = false };
        Canvas.AddAt(_panel, new Vector2(1, 0.5f), new Vector2(-40, -25), PanelSize, new Vector2(1, 0.5f));

        AddBottomBar();

        _hint = AddBarHint();

        UpdateStats();
        ShowGalaxy();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);

        // the map opens on the whole galaxy every time and asks the server for the war as it is now
        if (newVisible)
        {
            ShowGalaxy();
            StartListening();
        }
        else
        {
            StopListening();
            if (_menu is { Visible: true })
                _menu.Close();
        }
    }

    private void StartListening()
    {
        if (_listening || WarSystem is not { } system)
            return;

        system.StateReceived += OnWarState;
        system.OrdersReceived += OnOrders;
        _listening = true;

        foreach (var orders in system.Orders.Values)
        {
            OnOrders(orders);
        }

        system.Request();
    }

    /// <summary>
    /// Drops the subscriptions to the war system. Called when the map is hidden and also when it leaves the UI tree or is
    /// disposed, for example when the hub closes with the map open: orphaning a control does not change its visibility
    /// </summary>
    private void StopListening()
    {
        if (!_listening)
            return;

        _listening = false;
        if (WarSystem is { } system)
        {
            system.StateReceived -= OnWarState;
            system.OrdersReceived -= OnOrders;
        }
        _menu?.Close();
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        // a map put back on screen while already visible gets no VisibilityChanged
        if (Visible)
            StartListening();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        StopListening();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            StopListening();

        base.Dispose(disposing);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_level != ST14GalaxyLevel.Dive || _planet == null)
            return;

        _dive += args.DeltaSeconds;
        if (_dive >= DiveTime)
            ShowSurface(_planet);
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIRightClick || _level is ST14GalaxyLevel.Galaxy or ST14GalaxyLevel.Dive)
            return;

        GoBack();
        args.Handle();
    }

    protected override void GoBack()
    {
        // Esc over the table of the High Command steps back in the table first
        if (_menu is { Visible: true } menu)
        {
            menu.Back();
            return;
        }

        switch (_level)
        {
            case ST14GalaxyLevel.Dive:
                break;
            case ST14GalaxyLevel.Surface when _sector != null:
                ShowSector(_sector);
                break;
            case ST14GalaxyLevel.Surface:
            case ST14GalaxyLevel.Sector:
                ShowGalaxy();
                break;
            default:
                base.GoBack();
                break;
        }
    }

    /// <summary>
    /// Entity systems only live while the client is connected, the map draws the war made from the seed without them
    /// </summary>
    private ST14GalaxyWarClientSystem? WarSystem =>
        _entMan.EntitySysManager.TryGetEntitySystem<ST14GalaxyWarClientSystem>(out var system) ? system : null;

    private void OnWarState(ST14GalaxyWarStateEvent ev)
    {
        UpdateCommand();
        _targets[ev.Planet] = ev.Target;
        _stagings[ev.Planet] = ev.Staging;
        _turn = ev.Turn;
        if (_wars.TryGetValue(ev.Planet, out var war))
            war.ImportState(ev.Cells, ev.Turn, ev.ActiveRegion);
        _commandButton.OurTurn = _commandSides.Contains(_turn);

        if (_level != ST14GalaxyLevel.Surface || _planet?.ID != ev.Planet)
            return;

        _surface.TargetCell = TargetOf(_planet);
        _surface.StagingCell = StagingOf(_planet);
        BuildSurfacePanel(_surface.SelectedCell);
    }

    private void OnOrders(ST14GalaxyOrdersEvent ev)
    {
        if (ev.CanCommand)
            _commandSides.Add(ev.Side);
        else
            _commandSides.Remove(ev.Side);

        if (_orderLines.TryGetValue(ev.Side, out var line))
        {
            line.Text = ev.Order.Length == 0
                ? string.Empty
                : Loc.GetString($"st14-galaxy-order-line-{SideKey(ev.Side)}", ("order", ev.Order)).ToUpperInvariant();
            line.Visible = ev.Order.Length > 0;
        }

        // every plan this player may see goes on the map, each remembers its side and its index on the server
        var marks = new List<(ST14GalaxyFaction, int, ST14WarMark)>();
        if (WarSystem is { } system)
        {
            foreach (var (side, orders) in system.Orders)
            {
                for (var i = 0; i < orders.Marks.Length; i++)
                {
                    marks.Add((side, i, orders.Marks[i]));
                }
            }
        }

        _map.Marks = marks.Where(m => !m.Item3.Surface).ToList();
        _surface.Marks = marks.Where(m => m.Item3.Surface).ToList();
        UpdateCommand();
    }

    private static string SideKey(ST14GalaxyFaction side)
    {
        return side == ST14GalaxyFaction.Arachnid ? "bugs" : "federation";
    }

    #region High Command

    /// <summary>
    /// The button of the headquarters shows for the commands on every level of the map
    /// </summary>
    private void UpdateCommand()
    {
        _commandButton.Visible = _commandSides.Count > 0 && _level is ST14GalaxyLevel.Galaxy or ST14GalaxyLevel.Sector or ST14GalaxyLevel.Surface;
        _commandButton.OurTurn = _commandSides.Contains(_turn);
        // the standing orders are read first, they push the button down
        Canvas.MoveTo(_commandButton, new Vector2(60, CommandButtonY + OrderLineHeight * _orderLines.Values.Count(line => line.Visible)));
    }

    /// <summary>
    /// The headquarters cover the whole map. They are made when first opened: a client without graphics never needs them
    /// </summary>
    private void OpenCommandMenu()
    {
        var planet = _planet is { War: true } ? _planet : _prototypes.EnumeratePrototypes<ST14GalaxyPlanetPrototype>().FirstOrDefault(p => p.War);
        if (planet == null || WarOf(planet) is not { } war)
            return;

        if (_menu == null)
        {
            _menu = new ST14CommandMenu(_textures, () => WarSystem);
            _menu.OnClosed += () =>
            {
                // the map under the table was hidden so it would not be drawn for nothing
                Scene.Visible = true;
                ShowMap(_level != ST14GalaxyLevel.Surface);
            };
            Canvas.AddFull(_menu);
        }

        _menu.SetPositionLast();
        Scene.Visible = false;
        _map.Visible = false;
        _surface.Visible = false;
        _menu.Open(planet, war);
    }

    #endregion

    /// <summary>
    /// Sector the High Command sent the troopers to, null while the server has not said
    /// </summary>
    private int? StagingOf(ST14GalaxyPlanetPrototype planet)
    {
        return _stagings.TryGetValue(planet.ID, out var staging) && staging >= 0 ? staging : null;
    }

    private int? TargetOf(ST14GalaxyPlanetPrototype planet)
    {
        return _targets.TryGetValue(planet.ID, out var target) && target >= 0 ? target : null;
    }

    private void SectorClicked(ST14GalaxySectorPrototype sector)
    {
        if (_level == ST14GalaxyLevel.Sector && sector == _sector)
            return;

        ShowSector(sector);
    }

    #region Levels

    private void ShowGalaxy()
    {
        _level = ST14GalaxyLevel.Galaxy;
        _sector = null;
        _planet = null;
        _map.SelectedSector = null;
        _map.FocusGalaxy();
        _map.PanelInset = 0;
        ShowMap(true);
        ShowPanel(false);
        SetPath();
        _hint.Text = Loc.GetString("st14-galaxy-hint-galaxy").ToUpperInvariant();
        UpdateCommand();
    }

    private void ShowSector(ST14GalaxySectorPrototype sector)
    {
        _level = ST14GalaxyLevel.Sector;
        _sector = sector;
        _planet = null;
        _map.SelectedSector = sector;
        _map.FocusSector(sector);
        _map.PanelInset = PanelInset;
        ShowMap(true);
        SetPath(sector);
        _hint.Text = Loc.GetString("st14-galaxy-hint-sector").ToUpperInvariant();
        UpdateCommand();
        BuildSectorPanel(sector);
    }

    /// <summary>
    /// The camera falls onto the war planet, the planet itself takes over when the dive ends
    /// </summary>
    private void Dive(ST14GalaxyPlanetPrototype planet)
    {
        if (!planet.War || _level == ST14GalaxyLevel.Dive)
            return;

        _level = ST14GalaxyLevel.Dive;
        _planet = planet;
        _sector = _prototypes.TryIndex(planet.Sector, out var sector) ? sector : null;
        _dive = 0;
        _map.SelectedSector = null;
        _map.PanelInset = PanelInset;
        _map.Dive(planet);
        ShowMap(true);
        ShowPanel(false);
        SetPath(_sector, planet);
        _hint.Text = string.Empty;
        UpdateCommand();
    }

    private void ShowSurface(ST14GalaxyPlanetPrototype planet)
    {
        _level = ST14GalaxyLevel.Surface;
        _planet = planet;
        ShowMap(false);
        _surface.SetPlanet(planet, WarOf(planet));
        _surface.TargetCell = TargetOf(planet);
        _surface.StagingCell = StagingOf(planet);
        if (TargetOf(planet) is { } target)
            _surface.FaceCell(target);
        _surface.Intro(0.12f, GlobeZoom);
        SetPath(_sector, planet, true);
        _hint.Text = Loc.GetString("st14-galaxy-hint-surface").ToUpperInvariant();
        UpdateCommand();
        BuildSurfacePanel(null);
    }

    private void ShowMap(bool map)
    {
        _map.Visible = map;
        _surface.Visible = !map;
    }

    private void ShowPanel(bool visible)
    {
        _panelBack.Visible = visible;
        _panel.Visible = visible;
    }

    private void SetPath(ST14GalaxySectorPrototype? sector = null, ST14GalaxyPlanetPrototype? planet = null, bool surface = false)
    {
        var parts = new List<string> { Loc.GetString("st14-galaxy-milky-way") };
        if (sector != null)
            parts.Add(Loc.GetString(sector.Name));
        if (planet != null)
            parts.Add(Loc.GetString(planet.Name));
        if (surface)
            parts.Add(Loc.GetString("st14-galaxy-path-surface"));

        _path.Text = string.Join("  /  ", parts).ToUpperInvariant();
    }

    private void UpdateStats()
    {
        var sectors = _map.Sectors.ToList();
        var held = sectors.Count(s => s.Faction == ST14GalaxyFaction.Federation);
        _stats.Text = Loc.GetString("st14-galaxy-stats", ("held", held), ("total", sectors.Count)).ToUpperInvariant();
    }

    private ST14PlanetWar? WarOf(ST14GalaxyPlanetPrototype planet)
    {
        if (!planet.War)
            return null;

        if (_wars.TryGetValue(planet.ID, out var war))
            return war;

        var name = Loc.GetString(planet.Name);
        war = new ST14PlanetWar(planet, name.Length > 0 ? name[..1].ToUpperInvariant() : "X");
        if (WarSystem?.TryGetState(planet.ID, out var state) == true)
        {
            war.ImportState(state.Cells, state.Turn, state.ActiveRegion);
            _targets[planet.ID] = state.Target;
            _stagings[planet.ID] = state.Staging;
        }

        _wars[planet.ID] = war;
        return war;
    }

    private static string FactionName(ST14GalaxyFaction faction)
    {
        return Loc.GetString($"st14-galaxy-faction-{faction.ToString().ToLowerInvariant()}");
    }

    #endregion

    #region Panel

    private void ClearPanel()
    {
        _panel.RemoveAllChildren();
        ShowPanel(true);
    }

    private void FinishPanel()
    {
        // new labels take the font size of the current window right away
        ST14HubStyle.ScaleLabels(_panel, Canvas.CanvasScale);
    }

    private Label AddText(string text, ST14HubFont font, int size, Color color, float y, float height, bool center = false)
    {
        var label = ST14HubStyle.Label(ResCache, text, font, size, color, shadow: true);
        label.VAlign = Label.VAlignMode.Top;
        if (center)
            label.Align = Label.AlignMode.Center;

        // the character count of Wrap suits Cyrillic, wider Latin letters get broken again by the real width
        if (text.Contains('\n') && label is ST14ScaledLabel scaled)
            scaled.WrapSource = text.Replace('\n', ' ');

        _panel.AddAt(label, Vector2.Zero, new Vector2(PanelPad, y), new Vector2(PanelSize.X - PanelPad * 2, height), Vector2.Zero);
        return label;
    }

    private void AddDivider(float y)
    {
        _panel.AddAt(new PanelContainer { PanelOverride = ST14HubStyle.Flat(ST14HubStyle.Gold.WithAlpha(0.4f)) },
            Vector2.Zero, new Vector2(PanelPad, y), new Vector2(PanelSize.X - PanelPad * 2, 1.5f), Vector2.Zero);
    }

    private ST14HubButton AddButton(string text, float y, Color? tint = null, bool disabled = false)
    {
        var button = new ST14HubButton(ResCache, text, 19, tint, disabled ? null : Color.White)
        {
            Disabled = disabled,
        };
        _panel.AddAt(button, Vector2.Zero, new Vector2(PanelSize.X / 2, y), new Vector2(PanelSize.X - PanelPad * 2 - 40, ButtonHeight),
            new Vector2(0.5f, 0));
        return button;
    }

    private void AddBar(float liberation, float y)
    {
        var bar = new ST14GalaxyBar(ResCache)
        {
            Fraction = liberation / 100f,
            Text = Loc.GetString("st14-galaxy-liberation", ("percent", MathF.Round(liberation))).ToUpperInvariant(),
        };
        _panel.AddAt(bar, Vector2.Zero, new Vector2(PanelPad, y), new Vector2(PanelSize.X - PanelPad * 2, 32), Vector2.Zero);
    }

    /// <summary>
    /// Dead of the rounds fought there: bugs on the left, troopers on the right
    /// </summary>
    private void AddKills(int bugs, int troopers, float y)
    {
        var half = (PanelSize.X - PanelPad * 2) / 2;
        var bugLabel = ST14HubStyle.Label(ResCache, Loc.GetString("st14-galaxy-kills-bugs", ("count", bugs)).ToUpperInvariant(),
            ST14HubFont.Medium, 15, ST14GalaxyColors.Arachnid, shadow: true);
        _panel.AddAt(bugLabel, Vector2.Zero, new Vector2(PanelPad, y), new Vector2(half, 26), Vector2.Zero);

        var trooperLabel = ST14HubStyle.Label(ResCache, Loc.GetString("st14-galaxy-kills-troopers", ("count", troopers)).ToUpperInvariant(),
            ST14HubFont.Medium, 15, ST14GalaxyColors.Federation, shadow: true);
        trooperLabel.Align = Label.AlignMode.Right;
        _panel.AddAt(trooperLabel, Vector2.Zero, new Vector2(PanelPad + half, y), new Vector2(half, 26), Vector2.Zero);
    }

    private void AddFaction(ST14GalaxyFaction faction, float y)
    {
        AddText(Loc.GetString("st14-galaxy-control", ("faction", FactionName(faction))).ToUpperInvariant(), ST14HubFont.Medium, 17,
            ST14GalaxyColors.Of(faction), y, 28);
    }

    private void BuildSectorPanel(ST14GalaxySectorPrototype sector)
    {
        ClearPanel();

        AddText(Loc.GetString(sector.Name).ToUpperInvariant(), ST14HubFont.Black, 28, ST14HubStyle.GoldLight, PanelPad, 44);
        AddText(Loc.GetString("st14-galaxy-sector-label").ToUpperInvariant(), ST14HubFont.Regular, 16, ST14HubStyle.Gold, 78, 26);
        AddDivider(114);
        AddFaction(sector.Faction, 132);

        var planets = _map.Planets.Where(p => p.Sector == sector.ID).ToList();
        AddText(Loc.GetString("st14-galaxy-sector-planets", ("count", planets.Count)).ToUpperInvariant(), ST14HubFont.Regular, 16,
            new Color(0.85f, 0.88f, 0.92f), 172, 26);

        // only the war planet can be opened, the rest is listed as out of reach
        var y = 214f;
        foreach (var planet in planets.OrderByDescending(p => p.War).Take(7))
        {
            var target = planet;
            var button = AddButton(Loc.GetString(planet.Name), y, planet.War ? ST14HubStyle.Orange : null, disabled: !planet.War);
            if (planet.War)
                button.OnPressed += _ => Dive(target);
            else
                button.ToolTip = Loc.GetString("st14-galaxy-planet-locked");
            y += 76;
        }

        if (planets.Count == 0)
            AddText(Wrap(Loc.GetString("st14-galaxy-sector-empty"), 40), ST14HubFont.Regular, 15, new Color(0.7f, 0.74f, 0.8f), y, 120);
        else if (!planets.Any(p => p.War))
            AddText(Wrap(Loc.GetString("st14-galaxy-planet-locked"), 40), ST14HubFont.Regular, 15, new Color(0.7f, 0.74f, 0.8f), y, 120);

        FinishPanel();
    }

    private void BuildSurfacePanel(int? cellIndex)
    {
        if (_planet == null || WarOf(_planet) is not { } war)
            return;

        ClearPanel();

        if (cellIndex is not { } index)
        {
            AddText(Loc.GetString(_planet.Name).ToUpperInvariant(), ST14HubFont.Black, 30, ST14HubStyle.GoldLight, PanelPad, 46);
            AddText(Loc.GetString("st14-galaxy-surface-label", ("count", war.Cells.Length)).ToUpperInvariant(), ST14HubFont.Regular, 16,
                ST14HubStyle.Gold, 80, 26);
            AddDivider(114);
            AddBar(war.Liberation, 134);

            AddText(Loc.GetString("st14-galaxy-surface-bugs", ("count", war.CountOf(ST14GalaxyFaction.Arachnid))).ToUpperInvariant(),
                ST14HubFont.Medium, 17, ST14GalaxyColors.Arachnid, 190, 28);
            AddText(Loc.GetString("st14-galaxy-surface-available", ("count", war.Cells.Count(c => c.Front))).ToUpperInvariant(),
                ST14HubFont.Medium, 17, ST14HubStyle.GoldLight, 226, 28);
            AddText(Loc.GetString("st14-galaxy-turn", ("faction", FactionName(war.Turn))).ToUpperInvariant(),
                ST14HubFont.Medium, 16, ST14GalaxyColors.Of(war.Turn), 262, 26);
            AddKills(war.BugsKilled, war.TroopersKilled, 290);

            if (_planet.Description is { } description)
                AddText(Wrap(Loc.GetString(description), 44), ST14HubFont.Regular, 14, new Color(0.82f, 0.85f, 0.9f), 336, 80);

            AddText(Wrap(Loc.GetString("st14-galaxy-surface-help"), 44), ST14HubFont.Regular, 14, new Color(0.82f, 0.85f, 0.9f), 420, 160);

            if ((TargetOf(_planet) ?? war.FirstLanding) is { } landing)
            {
                AddText(Loc.GetString("st14-galaxy-target", ("code", war.Cells[landing].Code)).ToUpperInvariant(), ST14HubFont.Medium, 16,
                    ST14HubStyle.GoldLight, BottomButton(0) - ButtonHeight, 26);
                var go = AddButton(Loc.GetString("st14-galaxy-to-landing"), BottomButton(0), ST14HubStyle.Orange);
                go.OnPressed += _ =>
                {
                    _surface.FaceCell(landing);
                    _surface.SelectedCell = landing;
                    BuildSurfacePanel(landing);
                };
            }

            FinishPanel();
            return;
        }

        var cell = war.Cells[index];
        AddText(Loc.GetString("st14-galaxy-cell-name", ("code", cell.Code)).ToUpperInvariant(), ST14HubFont.Black, 28,
            ST14HubStyle.GoldLight, PanelPad, 44);
        AddText(Loc.GetString(_planet.Name).ToUpperInvariant(), ST14HubFont.Regular, 16, ST14HubStyle.Gold, 78, 26);
        AddDivider(114);
        AddText(Loc.GetString(cell.Front ? "st14-galaxy-cell-available" : "st14-galaxy-control",
                ("faction", FactionName(cell.Faction))).ToUpperInvariant(), ST14HubFont.Medium, 17,
            cell.Front ? ST14HubStyle.GoldLight : ST14GalaxyColors.Of(cell.Faction), 132, 28);
        AddText(Loc.GetString("st14-galaxy-control", ("faction", FactionName(cell.Faction))).ToUpperInvariant(), ST14HubFont.Regular, 16,
            ST14GalaxyColors.Of(cell.Faction), 170, 26);
        AddText(Loc.GetString("st14-galaxy-cell-region", ("code", war.Cells[war.RegionCenters[cell.Region]].Code)).ToUpperInvariant(), ST14HubFont.Regular, 16,
            new Color(0.85f, 0.88f, 0.92f), 196, 26);
        AddText(Loc.GetString("st14-galaxy-cell-terrain", ("terrain", Loc.GetString($"st14-galaxy-terrain-{cell.Terrain + 1}")))
            .ToUpperInvariant(), ST14HubFont.Regular, 16, new Color(0.85f, 0.88f, 0.92f), 222, 26);

        // the dead three ways: in this sector, then in its region and on the whole planet
        AddKills(cell.BugsKilled, cell.TroopersKilled, 252);
        var kills = war.RegionKills(index);
        AddText(Loc.GetString("st14-galaxy-kills-wider", ("regionBugs", kills.Bugs), ("regionTroopers", kills.Troopers),
            ("planetBugs", war.BugsKilled), ("planetTroopers", war.TroopersKilled)).ToUpperInvariant(), ST14HubFont.Regular, 14,
            new Color(0.85f, 0.88f, 0.92f), 278, 24);

        var y = 310f;
        if (cell.Hive)
        {
            AddText(Loc.GetString("st14-galaxy-cell-hive").ToUpperInvariant(), ST14HubFont.Medium, 16, new Color(1f, 0.45f, 0.3f), y, 26);
            y += 34;
        }

        if (cell.Base)
        {
            AddText(Loc.GetString("st14-galaxy-cell-base").ToUpperInvariant(), ST14HubFont.Medium, 16, ST14GalaxyColors.Federation, y, 26);
            y += 34;
        }

        var status = cell.Faction == ST14GalaxyFaction.Federation ? "st14-galaxy-cell-held"
            : cell.Front ? "st14-galaxy-cell-front"
            : "st14-galaxy-cell-deep";
        AddText(Wrap(Loc.GetString(status), 44), ST14HubFont.Regular, 14, new Color(0.82f, 0.85f, 0.9f), y + 10, 160);

        // the command whose turn it is picks the battle, and the attacker's sector next to it
        var target = TargetOf(_planet);
        var staging = StagingOf(_planet);
        if (staging == index)
        {
            AddText(Loc.GetString("st14-galaxy-cell-staging").ToUpperInvariant(), ST14HubFont.Medium, 16, ST14HubStyle.GoldLight,
                BottomButton(1) - 46, 26);
        }

        if (cell.Front && (target == null || target == index))
        {
            if (target == index)
                AddText(Loc.GetString("st14-galaxy-cell-target").ToUpperInvariant(), ST14HubFont.Medium, 16, ST14HubStyle.GoldLight,
                    BottomButton(1) - 46, 26);

            var land = AddButton(Loc.GetString("st14-galaxy-land"), BottomButton(0), ST14HubStyle.Orange);
            land.OnPressed += _ => OnLanding?.Invoke();
        }
        else if (cell.Front)
        {
            AddButton(Loc.GetString("st14-galaxy-land-not-target"), BottomButton(0), null, disabled: true);
        }
        else
        {
            AddButton(Loc.GetString(cell.Faction == ST14GalaxyFaction.Federation ? "st14-galaxy-land-held" : "st14-galaxy-land-no-path"),
                BottomButton(0), null, disabled: true);
        }

        var back = AddButton(Loc.GetString("st14-galaxy-cell-back"), BottomButton(1));
        back.OnPressed += _ =>
        {
            _surface.SelectedCell = null;
            BuildSurfacePanel(null);
        };

        FinishPanel();
    }

    /// <summary>
    /// Breaks the text into lines of at most the given length, labels do not wrap on their own
    /// </summary>
    private static string Wrap(string text, int width)
    {
        var result = new StringBuilder();
        var line = 0;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line > 0 && line + 1 + word.Length > width)
            {
                result.Append('\n');
                line = 0;
            }
            else if (line > 0)
            {
                result.Append(' ');
                line++;
            }

            result.Append(word);
            line += word.Length;
        }

        return result.ToString();
    }

    #endregion
}

/// <summary>
/// Liberation bar: the Federation part in blue from the left, the rest belongs to the bugs
/// </summary>
public sealed class ST14GalaxyBar : Control
{
    private readonly IResourceCache _cache;

    public float Fraction;
    public string Text = string.Empty;

    public ST14GalaxyBar(IResourceCache cache)
    {
        _cache = cache;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var size = PixelSize;
        var split = size.X * Math.Clamp(Fraction, 0, 1);
        handle.DrawRect(new UIBox2(0, 0, size.X, size.Y), ST14GalaxyColors.Arachnid.WithAlpha(0.55f));
        handle.DrawRect(new UIBox2(0, 0, split, size.Y), ST14GalaxyColors.Federation.WithAlpha(0.85f));
        handle.DrawRect(new UIBox2(0, 0, size.X, size.Y), ST14HubStyle.Gold.WithAlpha(0.6f), false);

        var font = ST14HubStyle.Font(_cache, ST14HubFont.Medium, Math.Max(8, (int) MathF.Round(size.Y * 0.5f)));
        ST14HubStyle.DrawRotatedText(handle, font, Text, size / 2, 0, Color.White, ST14HubStyle.TextShadow);
    }
}
