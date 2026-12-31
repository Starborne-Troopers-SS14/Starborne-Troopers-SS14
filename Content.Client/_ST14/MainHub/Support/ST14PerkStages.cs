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
/// The window in the middle of the settings page in canvas units: its size, and the middle of the leather under its header
/// </summary>
public static class ST14PerkStage
{
    public static readonly Vector2 StageSize = new(900, 722);
    public static readonly Vector2 Middle = new(StageSize.X / 2, (ST14SupportWindow.Header + StageSize.Y - ST14SupportWindow.Edge) / 2);
}

/// <summary>
/// The general chat as it is in the lobby, with a line of the player in it, their name in its colour
/// </summary>
public sealed class ST14ChatStage : Control
{
    private const float TextSize = 21;
    private const float Step = 52;
    private const float ChatWidth = 760;
    private const float ChatHeight = 452;

    /// <summary>
    /// The colour of the channel in the game
    /// </summary>
    public static readonly Color Channel = ChatChannel.OOC.TextColor();

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _plate;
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
        _plate = ST14SupportArt.Leather(cache, size: 0.4f);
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

        var left = ST14PerkStage.Middle.X - ChatWidth / 2;
        var top = ST14PerkStage.Middle.Y - ChatHeight / 2;
        handle.DrawField(ST14SupportArt.Box(scale, left, top, ChatWidth, ChatHeight), scale);

        var y = top + 50;
        for (var i = 0; i < _others.Length; i++)
        {
            // the player speaks in the middle of the talk
            if (i == 2)
            {
                handle.DrawRect(ST14SupportArt.Box(scale, left + 14, y - Step / 2 + 1, ChatWidth - 28, Step - 2), ST14SupportArt.Faint(ST14SupportArt.Gold, 0.24f));
                Say(handle, _player, _own, NameColor ?? Channel, y, left + 30, ChatWidth - 60);
                y += Step;
            }

            Say(handle, _others[i].Name, _others[i].Text, Channel, y, left + 30, ChatWidth - 60);
            y += Step;
        }

        // the channel and the line to write in
        var line = top + ChatHeight - 44;
        _plate.Draw(handle, ST14SupportArt.Box(scale, left + 14, line - 24, 92, 48), scale);
        handle.DrawLine(this, _cache, ST14HubFont.TextSemiBold, 18, "OOC", new Vector2(left + 60, line), Channel, ST14TextAlign.Center);
        handle.DrawField(ST14SupportArt.Box(scale, left + 116, line - 24, ChatWidth - 130, 48), scale, 0.22f);
        handle.DrawLine(this, _cache, ST14HubFont.TextMedium, 18, _hint, new Vector2(left + 134, line), ST14SupportArt.Dim.WithAlpha(0.8f));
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
/// The ghost of the player in its colour, floating over the stand it lights up
/// </summary>
public sealed class ST14GhostStage : Control
{
    private static readonly EntProtoId Ghost = "MobObserver";
    private const float Line = 336;
    private const float StandLine = 612;
    private const float Room = 420;

    // the ghost is that much of its own pixels off the middle of its picture
    private const float Off = 0.5f;

    private readonly IResourceCache _cache;
    private readonly IEntityManager _entMan;
    private readonly ShaderInstance _glow;
    private readonly ST14CanvasLayout _canvas = new();
    private readonly EntityPrototypeView _ghost;
    private float _time;
    private float _zoom;

    // the ghost that was painted last and its colour, the view makes a new one whenever the menu opens
    private (EntityUid Ghost, Color Color) _painted;

    public Color Color = Color.White;

    public ST14GhostStage(IResourceCache cache, IEntityManager entMan, IPrototypeManager protoMan)
    {
        _cache = cache;
        _entMan = entMan;
        _glow = ST14SupportArt.Glow(protoMan);
        AddChild(_canvas);
        _ghost = new EntityPrototypeView { Stretch = SpriteView.StretchMode.None, OverrideDirection = Direction.South };
        _canvas.AddAt(_ghost, Vector2.Zero, new Vector2(ST14PerkStage.Middle.X, Line), new Vector2(Room, Room));
        _ghost.SetPrototype(Ghost);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!VisibleInTree)
            return;

        // as the game paints it
        if (_ghost.Entity is { } ghost && _painted != (ghost.Owner, Color))
        {
            _painted = (ghost.Owner, Color);
            _entMan.System<ST14GhostColorSystem>().Paint(ghost.Owner, Color);
        }

        // whole screen pixels to a pixel of the sprite
        var scale = ST14SupportArt.ScaleOf(this);
        var zoom = MathF.Max(1, MathF.Floor(Room * scale / EyeManager.PixelsPerMeter));
        _time += args.DeltaSeconds;
        _canvas.MoveTo(_ghost, new Vector2(ST14PerkStage.Middle.X + Off * zoom / scale, Line + 9 * MathF.Sin(_time * 1.5f)));
        if (zoom == _zoom)
            return;

        _zoom = zoom;
        _ghost.Scale = new Vector2(zoom / UIScale);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var middle = ST14PerkStage.Middle.X;
        handle.DrawGlow(_glow, ST14SupportArt.Box(scale, middle - 320, Line - 290, 640, 640), Color.WithAlpha(0.13f));
        handle.DrawStand(_cache, _glow, new Vector2(middle, StandLine) * scale, 460 * scale, Color);
    }
}

/// <summary>
/// The gun over the stand, and a golden plate with the name everybody will read
/// </summary>
public sealed class ST14WeaponStage : Control
{
    private const float StandLine = 508;
    private const float PlateLine = 636;
    private const float PlateHeight = 60;

    private readonly IResourceCache _cache;
    private readonly StyleBoxTexture _plate;
    private readonly ShaderInstance _glow;

    public ST14PixelPicture? Gun;
    public string Plate = string.Empty;

    public ST14WeaponStage(IResourceCache cache, IPrototypeManager protoMan)
    {
        _cache = cache;
        _glow = ST14SupportArt.Glow(protoMan);
        _plate = ST14SupportArt.Plate(cache);
        _plate.Modulate = ST14SupportArt.Gold;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var middle = ST14PerkStage.Middle.X;
        handle.DrawGlow(_glow, ST14SupportArt.Box(scale, middle - 400, 20, 800, 520), ST14SupportArt.Gold.WithAlpha(0.15f));
        handle.DrawStand(_cache, _glow, new Vector2(middle, StandLine) * scale, 600 * scale, ST14SupportArt.Rim);
        handle.DrawShadow(_cache, ST14SupportArt.Box(scale, middle - 230, StandLine - 26, 460, 52), 0.8f);
        Gun?.Draw(handle, ST14SupportArt.Box(scale, middle - 340, 110, 680, 330));

        // like the tab that is open in the lobby
        var width = MathF.Min(740, MathF.Max(380, ST14SupportArt.MeasureLine(this, _cache, ST14HubFont.TextSemiBold, 25, Plate) + 90));
        _plate.Draw(handle, ST14SupportArt.Box(scale, middle - width / 2, PlateLine - PlateHeight / 2, width, PlateHeight), scale);
        handle.DrawLine(this, _cache, ST14HubFont.TextSemiBold, 25, Plate, new Vector2(middle - 4, PlateLine), Color.Black, ST14TextAlign.Center, width - 60);
    }
}

/// <summary>
/// The end credits of a round rolling by, the player first among the supporters
/// </summary>
public sealed class ST14CreditsStage : Control
{
    private const float Speed = 42;
    private const char Star = '*';
    private const float RollWidth = 780;
    private const float RollHeight = 600;

    private readonly StyleBoxTexture _frame;
    private readonly Roll _roll;

    public ST14CreditsStage(IResourceCache cache)
    {
        _frame = ST14SupportArt.PictureFrame(cache);
        var canvas = new ST14CanvasLayout();
        AddChild(canvas);
        _roll = new Roll(cache);
        canvas.AddAt(_roll, Vector2.Zero, ST14PerkStage.Middle, new Vector2(RollWidth, RollHeight));
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        var corner = ST14PerkStage.Middle - new Vector2(RollWidth, RollHeight) / 2 - new Vector2(4);
        _frame.Draw(handle, ST14SupportArt.Box(scale, corner.X, corner.Y, RollWidth + 8, RollHeight + 8), scale);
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
/// The trooper of the player as a dark shape on the stand under the red stamp of the mode selection: what they will wear is
/// not made yet
/// </summary>
public sealed class ST14CosmeticsStage : Control
{
    // what a person takes up in the picture of a figurine
    private static readonly UIBox2 Person = new(18, 14, 45, 50);
    private const float StandLine = 600;

    private readonly IResourceCache _cache;
    private readonly ShaderInstance _shader;
    private readonly ShaderInstance _glow;
    private readonly string _soon = Loc.GetString("st14-support-soon");

    public ST14FigurinePicture? Trooper;

    public ST14CosmeticsStage(IResourceCache cache, IPrototypeManager protoMan)
    {
        _cache = cache;
        _shader = protoMan.Index(ST14FigurineSystem.PictureShader).Instance();
        _glow = ST14SupportArt.Glow(protoMan);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = ST14SupportArt.ScaleOf(this);
        if (scale <= 0)
            return;

        var middle = ST14PerkStage.Middle.X;
        handle.DrawGlow(_glow, ST14SupportArt.Box(scale, middle - 330, 30, 660, 660), ST14SupporterTiers.Colors[3].WithAlpha(0.34f));
        handle.DrawStand(_cache, _glow, new Vector2(middle, StandLine) * scale, 460 * scale, ST14SupportArt.Rim);
        if (Trooper?.Texture is { } picture)
        {
            // the feet on the stand
            var zoom = MathF.Max(1, MathF.Floor(470 * scale / Person.Height));
            var corner = (new Vector2(middle, StandLine + 8) * scale - new Vector2(Person.Center.X, Person.Bottom) * zoom).Rounded();
            handle.UseShader(_shader);
            handle.DrawTextureRect(picture, UIBox2.FromDimensions(corner, (Vector2) ST14FigurineSystem.PictureSize * zoom), Color.Black);
            handle.UseShader(null);
        }

        ST14ClassifiedStamp.DrawStamp(handle, _cache, _soon, ST14PerkStage.Middle * scale, new Vector2(500, 84) * scale, -6.6f, scale);
    }
}
