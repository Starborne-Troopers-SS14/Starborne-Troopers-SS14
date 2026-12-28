using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// A line on the card of a tier. The page is the key of its settings, null when it has none
/// </summary>
public readonly record struct ST14CardPerk(string Icon, string Text, string? Page);

/// <summary>
/// A sponsorship on a tall card: its emblem in the light of its colour, the price, what it gives and one button. A click on
/// a perk leads to its settings, on the card to the first of them, and the button to Boosty while the player has not got
/// the tier
/// </summary>
public sealed class ST14TierCard : ContainerButton
{
    public static readonly Vector2 CardSize = new(430, 700);

    private const float Cut = 28;
    private const float Middle = 215;
    private const float FirstPerk = 430;
    private const float PerkStep = 48;
    private const float PerkText = 83;

    private readonly IResourceCache _cache;
    private readonly int _tier;
    private readonly string _price;
    private readonly ST14CardPerk[] _perks;
    private readonly List<string>?[] _wrapped;
    private int _wrappedAt;

    private readonly StyleBoxTexture _glass;
    private readonly StyleBoxTexture _line;
    private readonly StyleBoxTexture _ownLine;
    private readonly StyleBoxTexture _tile;
    private readonly ShaderInstance _glow;
    private readonly ST14Emblem _emblem;
    private readonly ST14SupportButton _button;
    private float _lit;
    private int _current;

    private readonly string _month = Loc.GetString("st14-support-month");
    private readonly string _ownText = Loc.GetString("st14-support-badge-own").ToUpperInvariant();
    private readonly string _openText = Loc.GetString("st14-support-badge-open").ToUpperInvariant();

    // the perk with settings under the mouse, -1 is none
    private int _over = -1;

    /// <summary>
    /// The key of the perk that was clicked, null for the whole tier
    /// </summary>
    public event Action<string?>? OnOpen;
    public event Action? OnSubscribe;

    public ST14TierCard(IResourceCache cache, IPrototypeManager protoMan, int tier, string price, ST14CardPerk[] perks)
    {
        _cache = cache;
        _tier = tier;
        _price = price;
        _perks = perks;
        _wrapped = new List<string>?[perks.Length];

        MuteSounds = true;
        StyleBoxOverride = new StyleBoxEmpty();
        DefaultCursorShape = CursorShape.Hand;
        RectClipContent = true;

        _glass = ST14SupportArt.Sheet(cache, "glass", Cut);
        _line = ST14SupportArt.Sheet(cache, "line", Cut);
        _ownLine = ST14SupportArt.Sheet(cache, "line_bold", Cut);
        _tile = ST14SupportArt.TileBox(cache);
        _glow = ST14SupportArt.Glow(protoMan);

        var canvas = new ST14CanvasLayout();
        AddChild(canvas);
        _emblem = new ST14Emblem(cache, protoMan, tier);
        canvas.AddAt(_emblem, Vector2.Zero, new Vector2(Middle, 146), new Vector2(400, 260));
        _button = new ST14SupportButton(cache, string.Empty, true);
        _button.OnPressed += _ => Press();
        canvas.AddAt(_button, Vector2.Zero, new Vector2(Middle, 645), new Vector2(358, 58));

        OnPressed += args =>
        {
            UserInterfaceManager.GetUIController<ST14HubSoundController>().Play(ST14HubSound.Click);
            var perk = PerkAt(args.Event.RelativePosition);
            OnOpen?.Invoke(perk < 0 ? null : _perks[perk].Page);
        };
        SetCurrent(0);
    }

    private Color Accent => ST14SupporterTiers.Colors[_tier];

    private bool Open => _tier <= _current;

    private void Press()
    {
        if (Open)
            OnOpen?.Invoke(null);
        else
            OnSubscribe?.Invoke();
    }

    /// <summary>
    /// The tier the player has
    /// </summary>
    public void SetCurrent(int tier)
    {
        _current = tier;
        _button.Text = Loc.GetString(Open ? "st14-support-set-up" : "st14-support-subscribe").ToUpperInvariant();
        _button.Tint = Open ? ST14SupportArt.Quiet : ST14SupportArt.Orange;
        _button.TextColor = Open ? Color.White : ST14SupportArt.OnOrange;
    }

    protected override void MouseEntered()
    {
        base.MouseEntered();
        UserInterfaceManager.GetUIController<ST14HubSoundController>().Play(ST14HubSound.Hover);
        _emblem.Shine();
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _over = -1;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        _over = PerkAt(args.RelativePosition);
    }

    private int PerkAt(Vector2 position)
    {
        var at = position * UIScale / ST14SupportArt.ScaleOf(this);
        var index = (int) MathF.Floor((at.Y - FirstPerk) / PerkStep + 0.5f);
        return at.X is > 20 and < 410 && index >= 0 && index < _perks.Length && _perks[index].Page != null ? index : -1;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        // the button belongs to the card, it stays lit over it
        _lit = ST14SupportArt.Approach(_lit, IsHovered || _button.IsHovered ? 1 : 0, args.DeltaSeconds, 10);
        _emblem.Lit = _lit;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        // glass, lit from behind the emblem in the colour of the tier
        _glass.Draw(handle, PixelSizeBox, scale);
        handle.DrawGlow(_glow, ST14SupportArt.Box(scale, Middle - 320, 146 - 250, 640, 500), Accent.WithAlpha(0.17f + 0.14f * _lit));

        var own = _tier == _current;
        var line = own ? _ownLine : _line;
        line.Modulate = Accent.WithAlpha(own ? 1f : 0.42f + 0.5f * _lit);
        line.Draw(handle, PixelSizeBox, scale);

        DrawBadge(handle, scale);

        handle.DrawLine(this, _cache, ST14HubFont.Bold, 23, ST14SupporterTiers.NameOf(_tier), new Vector2(Middle, 298), Accent, ST14TextAlign.Center);
        DrawPrice(handle);
        handle.DrawTextureRect(ST14SupportArt.Tex(_cache, "fade"), ST14SupportArt.Box(scale, 36, 390, CardSize.X - 72, 1.5f), Accent.WithAlpha(0.8f));
        DrawPerks(handle, scale);
    }

    private void DrawBadge(DrawingHandleScreen handle, float scale)
    {
        if (!Open)
            return;

        if (_tier < _current)
        {
            var width = handle.DrawLine(this, _cache, ST14HubFont.TextBold, 15, _openText, new Vector2(412, 21), ST14SupportArt.Good, ST14TextAlign.Right);
            handle.DrawIcon(this, _cache, "tick", new Vector2(412 - width - 15, 21), 16, ST14SupportArt.Good);
            return;
        }

        var room = ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextBold, 15, _ownText) + 34;
        handle.DrawRect(ST14SupportArt.Box(scale, CardSize.X - room, 0, room, 33), Accent);
        handle.DrawLine(this, _cache, ST14HubFont.TextBold, 15, _ownText, new Vector2(CardSize.X - room / 2, 17), ST14SupportArt.OnOrange, ST14TextAlign.Center);
    }

    private void DrawPrice(DrawingHandleScreen handle)
    {
        // the number, the ruble sign and the month stand on one line and are centred together
        const float baseline = 363;
        var number = ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.Black, 46, _price);
        var ruble = ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextBlack, 39, "₽");
        var all = number + 14 + ruble + 12 + ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextMedium, 19, _month);

        var x = Middle - all / 2;
        handle.DrawLine(this, _cache, ST14HubFont.Black, 46, _price, new Vector2(x, baseline), Color.White, onBaseline: true);
        x += number + 14;
        handle.DrawLine(this, _cache, ST14HubFont.TextBlack, 39, "₽", new Vector2(x, baseline), Color.White, onBaseline: true);
        x += ruble + 12;
        handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 19, _month, new Vector2(x, baseline), ST14SupportArt.Dim, onBaseline: true);
    }

    private void DrawPerks(DrawingHandleScreen handle, float scale)
    {
        const float textSize = 19;
        const float smaller = 18;
        var room = CardSize.X - PerkText - 24;
        if (_wrappedAt != PixelSize.X)
        {
            // what does not fit takes two lines, a little smaller
            _wrappedAt = PixelSize.X;
            for (var i = 0; i < _perks.Length; i++)
            {
                var fits = ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextMedium, textSize, _perks[i].Text) <= room;
                _wrapped[i] = fits ? null : ST14SupportArt.Wrap(this, _cache, ST14HubFont.TextMedium, smaller, _perks[i].Text, room);
            }
        }

        for (var i = 0; i < _perks.Length; i++)
        {
            var (icon, text, _) = _perks[i];
            var over = i == _over;
            var y = FirstPerk + PerkStep * i;
            // the tier below stands out from what is new here
            var below = icon == ST14SupportScreen.EverythingIcon;

            _tile.Modulate = Color.InterpolateBetween(ST14SupportArt.Tile, Accent, over ? 0.55f : below ? 0.30f : 0.18f);
            _tile.Draw(handle, ST14SupportArt.Box(scale, 30, y - 19, 38, 38), scale);
            handle.DrawIcon(this, _cache, icon, new Vector2(49, y), 26, Color.White);

            var font = below ? ST14HubFont.TextSemiBold : ST14HubFont.TextMedium;
            var color = below ? Accent : over ? Color.White : ST14SupportArt.Text;
            if (over)
                handle.DrawIcon(this, _cache, "go", new Vector2(404, y), 18, Accent);

            if (_wrapped[i] is not { } lines)
            {
                handle.DrawLine(this, _cache, font, textSize, text, new Vector2(PerkText, y), color);
                continue;
            }

            for (var l = 0; l < lines.Count; l++)
            {
                handle.DrawLine(this, _cache, font, smaller, lines[l], new Vector2(PerkText, y + (l - (lines.Count - 1) / 2f) * 21), color);
            }
        }
    }
}
