using System.Numerics;
using Content.Client._ST14.Supporter;
using Content.Shared.Chat;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// The size of the stage in the middle of the settings page, in canvas units
/// </summary>
public static class ST14PerkStage
{
    public static readonly Vector2 StageSize = new(820, 770);
}

/// <summary>
/// The general chat with a line of the player in it, their name in its colour
/// </summary>
public sealed class ST14ChatStage : Control
{
    private const float TextSize = 21;
    private const float Step = 48;

    /// <summary>
    /// The colour of the channel in the game
    /// </summary>
    public static readonly Color Channel = ChatChannel.OOC.TextColor();

    private readonly IResourceCache _cache;
    private readonly string _player;
    private readonly string _own = Loc.GetString("st14-support-chat-own");
    private readonly string _hint = Loc.GetString("st14-support-chat-hint");
    private readonly (string Name, string Text)[] _others;

    /// <summary>
    /// Null is the plain colour of the channel
    /// </summary>
    public Color? NameColor;

    public ST14ChatStage(IResourceCache cache, string player)
    {
        _cache = cache;
        _player = player;
        _others = new[]
        {
            ("Rico", Loc.GetString("st14-support-chat-1")),
            ("Dizzy", Loc.GetString("st14-support-chat-2")),
            ("Carmen", Loc.GetString("st14-support-chat-3")),
            ("Ace", Loc.GetString("st14-support-chat-4")),
        };
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        const float left = 56;
        const float top = 196;
        const float width = 708;
        const float height = 388;
        handle.DrawRect(ST14SupportArt.Box(scale, left - 1.5f, top - 1.5f, width + 3, height + 3), ST14SupportArt.Faint(Color.White, 0.16f));
        handle.DrawRect(ST14SupportArt.Box(scale, left, top, width, height), Color.FromHex("#0B0C10"));

        var y = top + 44;
        for (var i = 0; i < _others.Length; i++)
        {
            // the player speaks in the middle of the talk
            if (i == 2)
            {
                handle.DrawRect(ST14SupportArt.Box(scale, left + 12, y - Step / 2 + 1, width - 24, Step - 2), ST14SupportArt.Faint(Color.White, 0.10f));
                Say(handle, _player, _own, NameColor ?? Channel, y, left + 28, width - 56);
                y += Step;
            }

            Say(handle, _others[i].Name, _others[i].Text, Channel, y, left + 28, width - 56);
            y += Step;
        }

        var field = top + height - 74;
        handle.DrawRect(ST14SupportArt.Box(scale, left + 26, field, width - 52, 50), ST14SupportArt.Faint(Color.White, 0.16f));
        handle.DrawRect(ST14SupportArt.Box(scale, left + 27.5f, field + 1.5f, width - 55, 47), Color.FromHex("#101218"));
        handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 18, _hint, new Vector2(left + 44, field + 25), ST14SupportArt.Dim.WithAlpha(0.7f));
    }

    private void Say(DrawingHandleScreen handle, string name, string text, Color color, float y, float x, float room)
    {
        // a long name makes the whole line smaller
        var size = TextSize;
        while (size > 10 && Line(null, name, text, color, y, x, size) > room)
        {
            size--;
        }

        Line(handle, name, text, color, y, x, size);
    }

    private float Line(DrawingHandleScreen? handle, string name, string text, Color color, float y, float x, float size)
    {
        var start = x;
        Part("OOC: ", ST14HubFont.TextMedium, Channel);
        Part(name, ST14HubFont.TextBold, color);
        Part(": ", ST14HubFont.TextBold, Channel);
        Part(text, ST14HubFont.TextMedium, Channel);
        return x - start;

        void Part(string part, ST14HubFont font, Color partColor)
        {
            x += handle == null
                ? ST14SupportArt.MeasureLine(this, _cache, font, size, part)
                : handle.DrawLine(this, _cache, font, size, part, new Vector2(x, y), partColor);
        }
    }
}

/// <summary>
/// The ghost of the player in its colour, floating over the light it throws
/// </summary>
public sealed class ST14GhostStage : Control
{
    private static readonly EntProtoId Ghost = "MobObserver";
    private const float Middle = 370;
    private const float Room = 420;

    private readonly ST14CanvasLayout _canvas = new();
    private readonly ST14StageLight _light;
    private readonly ST14StageLight _floor;
    private readonly EntityPrototypeView _ghost;
    private float _time;
    private float _zoom;

    public Color Color
    {
        set
        {
            _ghost.Modulate = value;
            _light.Color = value.WithAlpha(0.11f);
            _floor.Color = value.WithAlpha(0.16f);
        }
    }

    public ST14GhostStage(IPrototypeManager protoMan)
    {
        AddChild(_canvas);
        _light = new ST14StageLight(protoMan);
        _floor = new ST14StageLight(protoMan);
        _canvas.AddAt(_light, Vector2.Zero, new Vector2(ST14PerkStage.StageSize.X / 2, Middle), new Vector2(620, 620));
        _canvas.AddAt(_floor, Vector2.Zero, new Vector2(ST14PerkStage.StageSize.X / 2, 632), new Vector2(420, 90));

        _ghost = new EntityPrototypeView { Stretch = SpriteView.StretchMode.None, OverrideDirection = Direction.South };
        _canvas.AddAt(_ghost, Vector2.Zero, new Vector2(ST14PerkStage.StageSize.X / 2, Middle), new Vector2(Room, Room));
        _ghost.SetPrototype(Ghost);
        Color = Color.White;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!VisibleInTree)
            return;

        _time += args.DeltaSeconds;
        _canvas.MoveTo(_ghost, new Vector2(ST14PerkStage.StageSize.X / 2, Middle + 9 * MathF.Sin(_time * 1.5f)));

        // whole screen pixels to a pixel of the sprite
        var zoom = MathF.Max(1, MathF.Floor(Room * ST14SupportArt.ScaleOf(this) / EyeManager.PixelsPerMeter));
        if (zoom == _zoom)
            return;

        _zoom = zoom;
        _ghost.Scale = new Vector2(zoom / UIScale);
    }
}

/// <summary>
/// The gun under a lamp, and a brass plate with the name everybody will read
/// </summary>
public sealed class ST14WeaponStage : Control
{
    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _plate;
    private readonly ShaderInstance _glow;

    public ST14PixelPicture? Gun;
    public string Plate = string.Empty;

    public ST14WeaponStage(IResourceCache cache, IPrototypeManager protoMan)
    {
        _cache = cache;
        _glow = ST14SupportArt.Glow(protoMan);
        _plate = ST14SupportArt.Sheet(cache, "tab", 14, Color.FromHex("#DDB765"));
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var middle = ST14PerkStage.StageSize.X / 2;
        handle.DrawGlow(_glow, ST14SupportArt.Box(scale, middle - 400, 50, 800, 520), ST14SupportArt.Gold.WithAlpha(0.15f));
        handle.DrawShadow(_cache, ST14SupportArt.Box(scale, middle - 260, 458, 520, 60), 0.8f);
        Gun?.Draw(handle, ST14SupportArt.Box(scale, middle - 330, 140, 660, 340));

        var width = MathF.Min(700, MathF.Max(380, ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextBold, 25, Plate) + 84));
        _plate.Draw(handle, ST14SupportArt.Box(scale, middle - width / 2, 562, width, 66), scale);
        handle.DrawLine(this, _cache, ST14HubFont.TextBold, 25, Plate, new Vector2(middle, 595), Color.FromHex("#2A1A08"), ST14TextAlign.Center, width - 50);
    }
}

/// <summary>
/// The end credits of a round rolling by, the player first among the supporters
/// </summary>
public sealed class ST14CreditsStage : Control
{
    private const float Speed = 42;
    private const char Star = '*';
    private const float Left = 56;
    private const float Top = 100;
    private const float RollWidth = 708;
    private const float RollHeight = 600;

    private readonly Roll _roll;

    public ST14CreditsStage(IResourceCache cache)
    {
        var canvas = new ST14CanvasLayout();
        AddChild(canvas);
        _roll = new Roll(cache);
        canvas.AddAt(_roll, Vector2.Zero, new Vector2(Left, Top), new Vector2(RollWidth, RollHeight), Vector2.Zero);
    }

    /// <summary>
    /// Fills the credits as the round would: the job and the name of the character, and the name of the player
    /// </summary>
    public void SetPlayer(string job, string character, string player)
    {
        var top = ST14SupporterTiers.Max;
        _roll.Lines = new (string, ST14HubFont, float, Color, float)[]
        {
            (Loc.GetString("st14-credits-title"), ST14HubFont.TextBlack, 34, ST14SupportArt.Gold, 0),
            (Loc.GetString("st14-credits-supporters").ToUpperInvariant(), ST14HubFont.TextBold, 20, ST14SupporterTiers.Colors[top], 58),
            ($"{Star}{ST14SupporterTiers.Numerals[top]}  {job}  {character}  ({player})", ST14HubFont.Bold, 30, ST14SupporterTiers.Colors[top], 16),
            ($"{Star}III   Johnny Rico", ST14HubFont.Bold, 25, ST14SupporterTiers.Colors[3], 14),
            ($"{Star}II   Dizzy Flores", ST14HubFont.Bold, 22, ST14SupporterTiers.Colors[2], 14),
            ($"{Star}I   Carmen Ibanez", ST14HubFont.Bold, 20, ST14SupporterTiers.Colors[1], 14),
            (Loc.GetString("st14-credits-players").ToUpperInvariant(), ST14HubFont.TextBold, 20, ST14SupportArt.Gold, 52),
            ("Ace Levy", ST14HubFont.TextMedium, 19, ST14SupportArt.Body, 14),
            ("Charles Zim", ST14HubFont.TextMedium, 19, ST14SupportArt.Body, 12),
            ("Carl Jenkins", ST14HubFont.TextMedium, 19, ST14SupportArt.Body, 12),
            (Loc.GetString("st14-credits-thanks"), ST14HubFont.TextBold, 22, ST14SupportArt.Gold, 60),
        };
    }

    private sealed class Roll : Control
    {
        private readonly IResourceCache _cache;
        private float _time;

        // text, font, size, colour and the room above it
        public (string Text, ST14HubFont Font, float Size, Color Color, float Above)[] Lines = Array.Empty<(string, ST14HubFont, float, Color, float)>();

        public Roll(IResourceCache cache)
        {
            _cache = cache;
            RectClipContent = true;
        }

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            _time = VisibleInTree ? _time + args.DeltaSeconds : 0;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);

            handle.DrawRect(PixelSizeBox, Color.FromHex("#050506"));
            var length = 0f;
            foreach (var line in Lines)
            {
                length += line.Above + line.Size * 1.3f;
            }

            // begins with the player on the screen, comes in from below again after the last line
            var from = (_time * Speed + RollHeight - 90) % (length + RollHeight);
            var y = RollHeight - from;
            foreach (var (text, font, size, color, above) in Lines)
            {
                y += above + size * 0.65f;
                if (y > -40 && y < RollHeight + 40)
                    DrawCredit(handle, font, size, text, y, color);
                y += size * 0.65f;
            }

            handle.DrawRect(PixelSizeBox, ST14SupportArt.Faint(Color.White, 0.2f), false);
        }

        /// <summary>
        /// A line in the middle, with a star before it if it begins with one. No font has that sign, it is an icon
        /// </summary>
        private void DrawCredit(DrawingHandleScreen handle, ST14HubFont font, float size, string text, float y, Color color)
        {
            var star = text.StartsWith(Star) ? size * 1.25f : 0;
            if (star > 0)
                text = text[1..];

            var room = RollWidth - 60 - star;
            var width = MathF.Min(room, ST14SupportArt.MeasureLine(this, _cache, font, size, text));
            var left = (RollWidth - width - star) / 2;
            if (star > 0)
                handle.DrawIcon(this, _cache, "mention", new Vector2(left + size * 0.45f, y), size * 0.9f, color);
            handle.DrawLine(this, _cache, font, size, text, new Vector2(left + star, y), color, room: room);
        }
    }
}

/// <summary>
/// The trooper of the player as a dark shape: what they will wear is not made yet
/// </summary>
public sealed class ST14CosmeticsStage : Control
{
    // what a person takes up in the picture of a figurine
    private static readonly UIBox2 Person = new(18, 14, 45, 50);

    private readonly IResourceCache _cache;
    private readonly ShaderInstance _shader;
    private readonly ShaderInstance _glow;
    private readonly StyleBoxTexture _plate;
    private readonly string _soon = Loc.GetString("st14-support-soon").ToUpperInvariant();

    public ST14FigurinePicture? Trooper;

    public ST14CosmeticsStage(IResourceCache cache, IPrototypeManager protoMan)
    {
        _cache = cache;
        _shader = protoMan.Index(ST14FigurineSystem.PictureShader).Instance();
        _glow = ST14SupportArt.Glow(protoMan);
        _plate = ST14SupportArt.Sheet(cache, "tab", 14, ST14SupportArt.Quiet);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var middle = ST14PerkStage.StageSize.X / 2;
        handle.DrawGlow(_glow, ST14SupportArt.Box(scale, middle - 350, 2, 700, 700), ST14SupporterTiers.Colors[3].WithAlpha(0.34f));
        if (Trooper?.Texture is { } picture)
        {
            var zoom = MathF.Max(1, MathF.Floor(430 * scale / Person.Height));
            var corner = (new Vector2(middle, 352) * scale - Person.Center * zoom).Rounded();
            handle.UseShader(_shader);
            handle.DrawTextureRect(picture, UIBox2.FromDimensions(corner, (Vector2) ST14FigurineSystem.PictureSize * zoom), Color.Black);
            handle.UseShader(null);
        }

        handle.DrawLine(this, _cache, ST14HubFont.Black, 120, "?", new Vector2(middle, 350), ST14SupportArt.Gold, ST14TextAlign.Center);
        _plate.Draw(handle, ST14SupportArt.Box(scale, middle - 190, 614, 380, 62), scale);
        handle.DrawLine(this, _cache, ST14HubFont.TextBold, 21, _soon, new Vector2(middle, 645), Color.White, ST14TextAlign.Center, 340);
    }
}
