using System.Numerics;
using Content.Client.Clickable;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// A perk in the list on the left: its icon, what is set right now and the tier it comes with
/// </summary>
public sealed class ST14PerkRow : ContainerButton
{
    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _tile;
    private readonly ShaderInstance _glow;
    private readonly string _icon;
    private readonly string _title;
    private readonly int _tier;
    private float _lit;
    private float _on;

    public bool Selected;
    public bool Locked;

    /// <summary>
    /// What is set, and the colour of a chip before it
    /// </summary>
    public string Value = string.Empty;
    public Color? Chip;

    public ST14PerkRow(IResourceCache cache, IPrototypeManager protoMan, string icon, string title, int tier)
    {
        _cache = cache;
        _glow = ST14SupportArt.Glow(protoMan, true);
        _tile = ST14SupportArt.TileBox(cache);
        _icon = icon;
        _title = title;
        _tier = tier;
        MuteSounds = true;
        StyleBoxOverride = new StyleBoxEmpty();
        DefaultCursorShape = CursorShape.Hand;
        OnPressed += _ => Sounds.Play(ST14HubSound.Click);
    }

    private ST14HubSoundController Sounds => UserInterfaceManager.GetUIController<ST14HubSoundController>();

    protected override void MouseEntered()
    {
        base.MouseEntered();
        if (!Selected)
            Sounds.Play(ST14HubSound.Hover);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _lit = ST14SupportArt.Approach(_lit, IsHovered ? 1 : 0, args.DeltaSeconds);
        _on = ST14SupportArt.Approach(_on, Selected ? 1 : 0, args.DeltaSeconds, 14);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var size = PixelSize / scale;
        var middle = size.Y / 2;
        var bright = Locked ? 0.55f + 0.25f * MathF.Max(_lit, _on) : 1f;

        // light that fades out to the right, and a gold edge on the open one
        handle.DrawGlow(_glow, PixelSizeBox, ST14SupportArt.Faint(ST14SupportArt.Gold, MathF.Max(0.32f * _on, 0.17f * _lit)));
        if (_on > 0.01f)
            handle.DrawRect(ST14SupportArt.Box(scale, 0, middle - middle * _on, 4, size.Y * _on), ST14SupportArt.Gold);

        _tile.Modulate = Color.InterpolateBetween(ST14SupportArt.Tile, ST14SupporterTiers.Colors[_tier], 0.12f + 0.12f * _on).WithAlpha(bright);
        _tile.Draw(handle, ST14SupportArt.Box(scale, 20, middle - 25, 50, 50), scale);
        handle.DrawIcon(this, _cache, _icon, new Vector2(45, middle), 32, Color.White.WithAlpha(bright));

        const float left = 90;
        var room = size.X - left - 84;
        handle.DrawLine(this, _cache, ST14HubFont.TextSemiBold, 21, _title, new Vector2(left, middle - 13), ST14SupportArt.Text.WithAlpha(bright), room: room);

        var x = left;
        if (Chip is { } chip)
        {
            _tile.Modulate = chip.WithAlpha(bright);
            _tile.Draw(handle, ST14SupportArt.Box(scale, x, middle + 6, 18, 18), scale * 0.7f);
            x += 27;
        }

        handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 16, Value, new Vector2(x, middle + 15), ST14SupportArt.Dim.WithAlpha(bright), room: room - x + left);

        // the tier it belongs to
        _tile.Modulate = ST14SupportArt.Faint(Color.White, 0.10f);
        _tile.Draw(handle, ST14SupportArt.Box(scale, size.X - 66, middle - 16, 48, 32), scale);
        handle.DrawLine(this, _cache, ST14HubFont.Bold, 16, ST14SupporterTiers.Numerals[_tier], new Vector2(size.X - 42, middle),
            ST14SupporterTiers.Colors[_tier].WithAlpha(bright), ST14TextAlign.Center);
    }
}

/// <summary>
/// Foot of the tools: whether the perk works, that a change was kept, or how to get it
/// </summary>
public sealed class ST14PerkState : Control
{
    private const float ButtonWidth = 156;

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _plate;
    private readonly ST14SupportButton _button;
    private Color _color;
    private string _icon = "tick";
    private string _title = string.Empty;
    private string _text = string.Empty;

    // seconds since a change was kept
    private float _kept = 10;

    public event Action? OnSubscribe;

    public ST14PerkState(IResourceCache cache)
    {
        _cache = cache;
        _plate = ST14SupportArt.Sheet(cache, "foot", 24);
        var canvas = new ST14CanvasLayout();
        AddChild(canvas);
        _button = new ST14SupportButton(cache, Loc.GetString("st14-support-subscribe").ToUpperInvariant(), true, 14) { FontSize = 17 };
        _button.OnPressed += _ => OnSubscribe?.Invoke();
        canvas.AddAt(_button, new Vector2(1, 0.5f), new Vector2(-32, 0), new Vector2(ButtonWidth, 50), new Vector2(1, 0.5f));
    }

    public void Show(string icon, Color color, string title, string text, bool subscribe)
    {
        _icon = icon;
        _color = color;
        _title = title;
        _text = text;
        _button.Visible = subscribe;
    }

    /// <summary>
    /// Lights up for a moment
    /// </summary>
    public void Flash()
    {
        _kept = 0;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _kept += args.DeltaSeconds;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var size = PixelSize / scale;
        var flash = Math.Clamp(1 - _kept / 0.9f, 0, 1);
        _plate.Modulate = ST14SupportArt.Faint(_color, 0.13f + 0.27f * flash);
        _plate.Draw(handle, PixelSizeBox, scale);
        handle.DrawRect(ST14SupportArt.Box(scale, 0, 0, size.X, 1.5f), ST14SupportArt.Faint(_color, 0.5f + 0.4f * flash));

        var middle = size.Y / 2;
        handle.DrawIcon(this, _cache, _icon, new Vector2(48, middle), 28 * (1 + 0.25f * flash), _color);
        var room = size.X - 80 - (_button.Visible ? ButtonWidth + 50 : 30);
        handle.DrawLine(this, _cache, ST14HubFont.TextSemiBold, 19, _title, new Vector2(80, middle - 12), _color, room: room);
        handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 16, _text, new Vector2(80, middle + 14), ST14SupportArt.Body, room: room);
    }
}

/// <summary>
/// What there is to know about a perk that needs no tools: a few plates under each other, with an icon or the emblem of
/// the tier it is about
/// </summary>
public sealed class ST14PerkFacts : Control
{
    private const float Gap = 12;
    private const float TextSize = 18;

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _tile;
    private readonly float _height;
    private readonly (string Icon, int Tier, string Text)[] _facts;
    private readonly List<string>[] _lines;
    private int _wrappedAt;

    /// <summary>
    /// A fact of a tier above 0 shows its emblem and name instead of the icon
    /// </summary>
    public ST14PerkFacts(IResourceCache cache, float height, params (string Icon, int Tier, string Text)[] facts)
    {
        _cache = cache;
        _tile = ST14SupportArt.TileBox(cache);
        _height = height;
        _facts = facts;
        _lines = new List<string>[facts.Length];
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var width = PixelSize.X / scale;
        for (var i = 0; i < _facts.Length; i++)
        {
            var (icon, tier, text) = _facts[i];
            var left = tier > 0 ? 150f : 88f;
            if (_wrappedAt != PixelSize.X || _lines[i] == null)
                _lines[i] = ST14SupportArt.Wrap(this, _cache, ST14HubFont.TextMedium, TextSize, text, width - left - 16);

            var top = i * (_height + Gap);
            var middle = top + _height / 2;
            _tile.Modulate = Color.FromHex("#1B1E26");
            _tile.Draw(handle, ST14SupportArt.Box(scale, 0, top, width, _height), scale);

            var lines = _lines[i];
            var y = middle - (lines.Count - 1) * 12;
            if (tier > 0)
            {
                var emblem = 120 * scale;
                var corner = (new Vector2(75, middle) * scale - new Vector2(emblem, emblem / ST14SupportArt.EmblemRatio) / 2).Rounded();
                handle.DrawTextureRect(ST14SupportArt.Emblem(_cache, tier, emblem),
                    UIBox2.FromDimensions(corner, new Vector2(emblem, emblem / ST14SupportArt.EmblemRatio).Rounded()));
                y += 14;
                handle.DrawLine(this, _cache, ST14HubFont.Bold, 17, ST14SupporterTiers.NameOf(tier), new Vector2(left, y - 28), ST14SupporterTiers.Colors[tier]);
            }
            else
            {
                handle.DrawIcon(this, _cache, icon, new Vector2(46, middle), 34, ST14SupportArt.Gold);
            }

            for (var l = 0; l < lines.Count; l++)
            {
                handle.DrawLine(this, _cache, ST14HubFont.TextMedium, TextSize, lines[l], new Vector2(left, y + l * 24), ST14SupportArt.Text);
            }
        }

        _wrappedAt = PixelSize.X;
    }
}

/// <summary>
/// A soft light as large as its box
/// </summary>
public sealed class ST14StageLight : Control
{
    private readonly ShaderInstance _glow;

    public Color Color = Color.FromHex("#4A5E86").WithAlpha(0.30f);

    public ST14StageLight(IPrototypeManager protoMan)
    {
        _glow = ST14SupportArt.Glow(protoMan);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        handle.DrawGlow(_glow, PixelSizeBox, Color);
    }
}

/// <summary>
/// Tiles in columns, as tall as told in canvas units. It scrolls inside of a scroll container
/// </summary>
public sealed class ST14TileGrid : Container
{
    private const float Gap = 10;

    private readonly int _columns;
    private readonly float _height;

    public ST14TileGrid(int columns, float height)
    {
        _columns = columns;
        _height = height;
    }

    private float Unit => ST14SupportArt.ScaleOf(this) / UIScale;

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var unit = Unit;
        var width = float.IsFinite(availableSize.X) ? (availableSize.X - Gap * unit * (_columns - 1)) / _columns : 0;
        foreach (var child in Children)
        {
            child.Measure(new Vector2(MathF.Max(0, width), _height * unit));
        }

        var rows = (ChildCount + _columns - 1) / _columns;
        return new Vector2(0, MathF.Max(0, rows * (_height + Gap) - Gap) * unit);
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var unit = Unit;
        var width = (finalSize.X - Gap * unit * (_columns - 1)) / _columns;
        var i = 0;
        foreach (var child in Children)
        {
            var at = new Vector2(i % _columns * (width + Gap * unit), i / _columns * (_height + Gap) * unit);
            child.Arrange(UIBox2.FromDimensions(at, new Vector2(width, _height * unit)));
            i++;
        }

        return finalSize;
    }
}

/// <summary>
/// One of several to pick from: a picture and a name. Pictures are drawn with <see cref="OnPicture"/>, in pixels of the tile
/// </summary>
public sealed class ST14PickTile : ContainerButton
{
    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _tile;
    private readonly bool _wide;
    private float _lit;
    private float _on;

    public bool Selected;
    public string Title = string.Empty;
    public string Text = string.Empty;
    public Action<DrawingHandleScreen, UIBox2>? OnPicture;

    /// <summary>
    /// A wide tile has its picture on the left and the text beside it, the others have the name below the picture
    /// </summary>
    public ST14PickTile(IResourceCache cache, bool wide)
    {
        _cache = cache;
        _wide = wide;
        _tile = ST14SupportArt.TileBox(cache);
        MuteSounds = true;
        RectClipContent = true;
        StyleBoxOverride = new StyleBoxEmpty();
        DefaultCursorShape = CursorShape.Hand;
        OnPressed += _ => Sounds.Play(ST14HubSound.Click);
    }

    private ST14HubSoundController Sounds => UserInterfaceManager.GetUIController<ST14HubSoundController>();

    protected override void MouseEntered()
    {
        base.MouseEntered();
        if (!Selected)
            Sounds.Play(ST14HubSound.Hover);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _lit = ST14SupportArt.Approach(_lit, IsHovered ? 1 : 0, args.DeltaSeconds);
        _on = ST14SupportArt.Approach(_on, Selected ? 1 : 0, args.DeltaSeconds, 14);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        // the picked one has a gold edge around it
        var size = PixelSize / scale;
        if (_on > 0.01f)
        {
            _tile.Modulate = ST14SupportArt.Gold.WithAlpha(_on);
            _tile.Draw(handle, PixelSizeBox, scale);
        }

        var edge = MathF.Max(1, MathF.Round(2 * scale));
        var inside = new UIBox2(edge, edge, PixelSize.X - edge, PixelSize.Y - edge);
        _tile.Modulate = Color.InterpolateBetween(Color.FromHex("#1B1E26"), Color.FromHex("#343A48"), MathF.Max(_lit * 0.7f, _on * 0.8f));
        _tile.Draw(handle, inside, scale);

        var color = Color.InterpolateBetween(ST14SupportArt.Body, ST14SupportArt.Text, MathF.Max(_lit, _on));
        if (_wide)
        {
            // the picture stands in a darker frame
            var side = size.Y - 16;
            var frame = ST14SupportArt.Box(scale, 8, 8, side, side);
            _tile.Modulate = Color.FromHex("#0D0F14");
            _tile.Draw(handle, frame, scale);
            OnPicture?.Invoke(handle, frame);

            var left = side + 26;
            var two = Text.Length > 0;
            handle.DrawLine(this, _cache, ST14HubFont.TextSemiBold, 19, Title, new Vector2(left, size.Y / 2 - (two ? 12 : 0)), color, room: size.X - left - 16);
            if (two)
                handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 15, Text, new Vector2(left, size.Y / 2 + 14), ST14SupportArt.Dim, room: size.X - left - 16);
            return;
        }

        OnPicture?.Invoke(handle, ST14SupportArt.Box(scale, 10, 6, size.X - 20, size.Y - 34));
        handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 15, Title, new Vector2(size.X / 2, size.Y - 17), color, ST14TextAlign.Center, size.X - 16);
    }
}

/// <summary>
/// The sprite of an entity prototype as plain pictures: drawn with whole screen pixels to each of its own, and centred on
/// what can be seen of it instead of on its frame
/// </summary>
public sealed class ST14PixelPicture
{
    private readonly List<Texture> _layers = new();
    private readonly UIBox2 _seen;

    public ST14PixelPicture(SpriteSystem sprites, IClickMapManager clickMaps, EntityPrototype prototype)
    {
        var (left, top, right, bottom) = (int.MaxValue, int.MaxValue, 0, 0);
        foreach (var provider in sprites.GetPrototypeTextures(prototype))
        {
            _layers.Add(provider.Default);
            if (provider is not RSI.State state)
                continue;

            for (var y = 0; y < state.Size.Y; y++)
            {
                for (var x = 0; x < state.Size.X; x++)
                {
                    if (!clickMaps.IsOccluding(state.RSI, state.StateId, RsiDirection.South, 0, new Vector2i(x, y)))
                        continue;

                    (left, top) = (Math.Min(left, x), Math.Min(top, y));
                    (right, bottom) = (Math.Max(right, x + 1), Math.Max(bottom, y + 1));
                }
            }
        }

        // the map takes two pixels around the sprite for its own
        var size = _layers.Count > 0 ? _layers[0].Size : Vector2i.Zero;
        (left, top) = (left > 0 ? left + 2 : left, top > 0 ? top + 2 : top);
        (right, bottom) = (right < size.X ? right - 2 : right, bottom < size.Y ? bottom - 2 : bottom);
        _seen = right > left ? new UIBox2(left, top, right, bottom) : new UIBox2(Vector2.Zero, _layers.Count > 0 ? _layers[0].Size : new Vector2(32));
    }

    public void Draw(DrawingHandleScreen handle, UIBox2 room, Color? color = null)
    {
        var zoom = MathF.Max(1, MathF.Floor(MathF.Min(room.Width / _seen.Width, room.Height / _seen.Height)));
        var corner = (room.Center - _seen.Center * zoom).Rounded();
        foreach (var layer in _layers)
        {
            handle.DrawTextureRect(layer, UIBox2.FromDimensions(corner, (Vector2) layer.Size * zoom), color);
        }
    }
}
