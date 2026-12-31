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
/// A sponsorship as a window of the main menu in its own metal: a poster with its emblem and the price, what it gives, and a
/// plate that hangs over the lower edge like those of the mode selection. A click on a perk leads to its settings, on the
/// card to the first of them, and the plate to Boosty while the player has not got the tier
/// </summary>
public sealed class ST14TierCard : ContainerButton
{
    /// <summary>
    /// The window with the part of the plate that hangs out of it
    /// </summary>
    public static readonly Vector2 CardSize = new(450, 722);

    private const float WindowHeight = 692;
    private const float Middle = 225;
    private const float FirstPerk = 423;
    private const float PerkStep = 62;
    private const float PerkText = 86;
    private const float TileLeft = 24;
    private const float Tile = 46;

    private readonly IResourceCache _cache;
    private readonly int _tier;
    private readonly ST14CardPerk[] _perks;
    private readonly List<string>?[] _wrapped;
    private int _wrappedAt;

    private readonly StyleBoxTexture _window;
    private readonly StyleBoxTexture _frame;
    private readonly StyleBoxTexture _tile;
    private readonly StyleBoxTexture _hotTile;
    private readonly ST14TierPoster _poster;
    private readonly ST14SupportButton _button;
    private float _lit;
    private int _current;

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
        _perks = perks;
        _wrapped = new List<string>?[perks.Length];

        MuteSounds = true;
        StyleBoxOverride = new StyleBoxEmpty();
        DefaultCursorShape = CursorShape.Hand;

        _window = ST14SupportArt.Window(cache, tier);
        _frame = ST14SupportArt.PictureFrame(cache);
        _tile = ST14SupportArt.Leather(cache, size: 0.4f);
        _hotTile = ST14SupportArt.Leather(cache, true, 0.4f);

        var canvas = new ST14CanvasLayout();
        AddChild(canvas);
        _poster = new ST14TierPoster(cache, protoMan, tier, price);
        canvas.AddAt(_poster, Vector2.Zero, new Vector2(Middle, 44 + ST14TierPoster.PosterSize.Y / 2), ST14TierPoster.PosterSize);
        _button = new ST14SupportButton(cache, string.Empty);
        _button.OnPressed += _ => Press();
        canvas.AddAt(_button, Vector2.Zero, new Vector2(Middle, CardSize.Y - 31), new Vector2(300, 62));

        OnPressed += args =>
        {
            UserInterfaceManager.GetUIController<ST14HubSoundController>().Play(ST14HubSound.Click);
            var perk = PerkAt(args.Event.RelativePosition);
            OnOpen?.Invoke(perk < 0 ? null : _perks[perk].Page);
        };
        SetCurrent(0);
    }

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
        _button.Tint = Open ? Color.White : ST14HubStyle.Orange;
        _poster.Note = !Open ? null : Loc.GetString(_tier == tier ? "st14-support-badge-own" : "st14-support-badge-open").ToUpperInvariant();
    }

    protected override void MouseEntered()
    {
        base.MouseEntered();
        UserInterfaceManager.GetUIController<ST14HubSoundController>().Play(ST14HubSound.Hover);
        _poster.Emblem.Shine();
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
        return at.X > 14 && at.X < CardSize.X - 14 && index >= 0 && index < _perks.Length && _perks[index].Page != null ? index : -1;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        // the plate belongs to the card, it stays lit over it
        _lit = ST14SupportArt.Approach(_lit, IsHovered || _button.IsHovered ? 1 : 0, args.DeltaSeconds, 10);
        _poster.Lit = _lit;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        _window.Modulate = ST14SupportArt.Brighter(Color.White, 0.88f + 0.12f * _lit);
        _window.Draw(handle, ST14SupportArt.Box(scale, 0, 0, CardSize.X, WindowHeight), scale);
        ST14SupportWindow.DrawTitle(handle, this, _cache, ST14HubFont.SemiBold, ST14SupporterTiers.NameOf(_tier), CardSize.X, Color.White, true);

        var poster = ST14TierPoster.PosterSize;
        _frame.Draw(handle, ST14SupportArt.Box(scale, Middle - poster.X / 2 - 3, 41, poster.X + 6, poster.Y + 6), scale);
        DrawPerks(handle, scale);
    }

    private void DrawPerks(DrawingHandleScreen handle, float scale)
    {
        const float textSize = 20;
        const float smaller = 18.5f;
        var room = CardSize.X - PerkText - 20;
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

        var accent = ST14SupporterTiers.Colors[_tier];
        for (var i = 0; i < _perks.Length; i++)
        {
            var (icon, text, _) = _perks[i];
            var over = i == _over;
            var y = FirstPerk + PerkStep * i;
            // the tier below stands out from what is new here
            var below = icon == ST14SupportScreen.EverythingIcon;

            (over ? _hotTile : _tile).Draw(handle, ST14SupportArt.Box(scale, TileLeft, y - Tile / 2, Tile, Tile), scale);
            handle.DrawIcon(this, _cache, icon, new Vector2(TileLeft + Tile / 2, y), 28, below ? accent : ST14SupportArt.Gold);

            var font = below ? ST14HubFont.TextSemiBold : ST14HubFont.TextMedium;
            var color = below ? accent : over ? Color.White : ST14SupportArt.Text;
            if (over)
                handle.DrawIcon(this, _cache, "go", new Vector2(CardSize.X - 22, y), 18, ST14SupportArt.Gold);

            if (_wrapped[i] is not { } lines)
            {
                handle.DrawLine(this, _cache, font, textSize, text, new Vector2(PerkText, y), color);
                continue;
            }

            for (var l = 0; l < lines.Count; l++)
            {
                handle.DrawLine(this, _cache, font, smaller, lines[l], new Vector2(PerkText, y + (l - (lines.Count - 1) / 2f) * 22), color);
            }
        }
    }
}

/// <summary>
/// The recruiting poster of a tier: its emblem in slowly turning rays, the price on a slanted band like the captions of the
/// mode selection, and a note on another one for who has the tier
/// </summary>
public sealed class ST14TierPoster : Control
{
    public static readonly Vector2 PosterSize = new(424, 328);

    private const float EmblemLine = 133;
    private const float RaysSize = 700;

    private readonly IResourceCache _cache;
    private readonly int _tier;
    private readonly ST14PosterBand _note;
    private float _turn;

    public readonly ST14Emblem Emblem;

    /// <summary>
    /// 0 to 1, how much the mouse is on it
    /// </summary>
    public float Lit
    {
        set => Emblem.Lit = value;
    }

    /// <summary>
    /// What the band in the upper corner says, none without it
    /// </summary>
    public string? Note
    {
        set
        {
            _note.Visible = value != null;
            _note.Say(value ?? string.Empty);
        }
    }

    public ST14TierPoster(IResourceCache cache, IPrototypeManager protoMan, int tier, string price)
    {
        _cache = cache;
        _tier = tier;
        // the posters of a row do not turn together
        _turn = tier * 0.13f;
        RectClipContent = true;

        var canvas = new ST14CanvasLayout();
        AddChild(canvas);
        _note = new ST14PosterBand(cache, Color.FromHex("#3B7A35"), 36, 21, 5.5f) { Visible = false };
        canvas.AddAt(_note, Vector2.Zero, new Vector2(PosterSize.X / 2, 22), new Vector2(PosterSize.X, 40));
        Emblem = new ST14Emblem(cache, protoMan, tier);
        canvas.AddAt(Emblem, Vector2.Zero, new Vector2(PosterSize.X / 2, EmblemLine), new Vector2(372, 372 / ST14SupportArt.EmblemRatio));
        var band = new ST14PosterBand(cache, ST14SupporterTiers.Posters[tier].Band, 62, 40, -5f);
        band.Say($"{price} ₽", Loc.GetString("st14-support-month").ToUpperInvariant());
        canvas.AddAt(band, Vector2.Zero, new Vector2(PosterSize.X / 2, 281), new Vector2(PosterSize.X, 62));
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _turn = (_turn + args.DeltaSeconds * (0.018f + 0.07f * Emblem.Lit)) % MathF.Tau;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var (paper, rays, _) = ST14SupporterTiers.Posters[_tier];
        handle.DrawRect(PixelSizeBox, paper);

        var reach = RaysSize / 2 * scale;
        var transform = handle.GetTransform();
        handle.SetTransform(Matrix3x2.CreateRotation(_turn) * Matrix3x2.CreateTranslation(new Vector2(PosterSize.X / 2, EmblemLine) * scale) * transform);
        handle.DrawTextureRect(ST14SupportArt.Tex(_cache, "rays"), new UIBox2(-reach, -reach, reach, reach), ST14SupportArt.Brighter(rays, 1 + 0.15f * Emblem.Lit));
        handle.SetTransform(transform);
        handle.DrawTextureRect(ST14SupportArt.Tex(_cache, "print"), PixelSizeBox);
    }
}
