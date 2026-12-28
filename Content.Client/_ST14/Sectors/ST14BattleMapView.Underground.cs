using System.Numerics;
using Content.Client._ST14.MainHub;
using Content.Client._ST14.MainHub.Galaxy;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// The caves and tunnels under the sectors, drawn instead of the ground while the player is down there: the ways up, for
/// the hive the names of its caves and the tunnel it is digging. Nothing of the surface is on this map
/// </summary>
public sealed partial class ST14BattleMapView
{
    /// <summary>
    /// The lines over the caves nobody has seen yet, fainter towards the middle of the sector
    /// </summary>
    private static readonly Color UnseenMiddle = Color.FromHex("#93A0B0").WithAlpha(0.13f);
    private static readonly Color UnseenEdge = Color.FromHex("#93A0B0").WithAlpha(0.3f);

    /// <summary>
    /// How much of the colour is left of those who are on the other map
    /// </summary>
    internal const float Dimmed = 0.4f;

    /// <summary>
    /// Tiles from where a queen sits to the rock over her hall
    /// </summary>
    private const float OverTheHall = 13f;

    /// <summary>
    /// The caves are shown, not the ground above them
    /// </summary>
    private bool _below;

    /// <summary>
    /// Where something is written on the map of the caves in this frame, and where the ways out are marked
    /// </summary>
    private readonly List<UIBox2> _plates = new();

    /// <summary>
    /// Thin lines over the sectors of the battle, what is known of their caves goes on top. The lines are as thin however
    /// close the map is, and move along with it
    /// </summary>
    private void DrawUnseen(DrawingHandleScreen handle)
    {
        _buffer.Clear();
        var lines = _system.UnseenLines();
        var origin = ToScreen(Vector2.Zero);
        foreach (var (cell, place) in _layout)
        {
            if (Sector(cell) is not { Loaded: true })
                continue;

            var middle = ToScreen(place.Position);
            for (var i = 0; i < 6; i++)
            {
                var (a, b) = (Corner(place.Position, i), Corner(place.Position, i + 1));
                _buffer.Add(middle, (middle - origin) / lines.Size, UnseenMiddle);
                _buffer.Add(a, (a - origin) / lines.Size, UnseenEdge);
                _buffer.Add(b, (b - origin) / lines.Size, UnseenEdge);
            }
        }

        _buffer.Draw(handle, lines);
    }

    private void AddDigs()
    {
        if (_system.Live is not { } live)
            return;

        var width = Math.Clamp(_zoom * 1.1f, 2f, 5f);
        foreach (var dig in live.Digs)
        {
            if (!_layout.ContainsKey(dig.Cell))
                continue;

            var way = new Vector2[dig.Way.Length];
            for (var i = 0; i < way.Length; i++)
            {
                way[i] = ToScreen(ToWorld(dig.Cell, dig.Way[i]) ?? Vector2.Zero);
            }

            AddDashedWay(way, width + 2.5f, Color.Black.WithAlpha(0.7f));
            AddDashedWay(way, width, ST14GalaxyColors.Arachnid);
        }
    }

    /// <summary>
    /// A dashed line through some points, the dashes go on round the corners
    /// </summary>
    private void AddDashedWay(Vector2[] way, float width, Color color)
    {
        const float dash = 7f, period = 12f;
        var gone = 0f;
        for (var i = 0; i + 1 < way.Length; i++)
        {
            var length = (way[i + 1] - way[i]).Length();
            if (length < 0.01f)
                continue;

            var along = (way[i + 1] - way[i]) / length;
            for (var at = 0f; at < length;)
            {
                var phase = (gone + at) % period;
                var next = MathF.Min(length, at + MathF.Max(0.1f, (phase < dash ? dash : period) - phase));
                if (phase < dash)
                    _buffer.Line(way[i] + along * at, way[i] + along * next, width, color);

                at = next;
            }

            gone += length;
        }
    }

    private void AddExits()
    {
        foreach (var (cell, _) in _layout)
        {
            if (Sector(cell) is not { Loaded: true } || _system.Chart(cell) is not { } chart)
                continue;

            foreach (var exit in chart.Exits)
            {
                if (ToWorld(cell, exit) is { } world)
                    AddExit(_buffer, ToScreen(world), ExitSize);
            }
        }
    }

    private float ExitSize => Math.Clamp(_zoom * 3.2f, 7f, 16f);

    /// <summary>
    /// The sign of a way up: an arch with an arrow in it
    /// </summary>
    internal static void AddExit(ST14VertexBuffer buffer, Vector2 at, float size)
    {
        AddArch(buffer, at, size + 2f, Color.Black);
        AddArch(buffer, at, size, Open);

        var dark = Color.FromHex("#10241A");
        buffer.Triangle(at + new Vector2(0, -size * 0.62f), at + new Vector2(size * 0.58f, size * 0.08f), at + new Vector2(-size * 0.58f, size * 0.08f), dark);
        buffer.Line(at + new Vector2(0, size * 0.05f), at + new Vector2(0, size * 0.62f), size * 0.42f, dark);
    }

    private static void AddArch(ST14VertexBuffer buffer, Vector2 at, float size, Color color)
    {
        buffer.Circle(at, size, color, 24);
        buffer.Line(at, at + new Vector2(0, size), size * 2, color);
    }

    /// <summary>
    /// The names the hive hears of its caves by, over the hall each queen could sit in. Where something else is written or a
    /// way out is marked there, in the hall or under it
    /// </summary>
    private void DrawCaveNames(DrawingHandleScreen handle)
    {
        // from afar they would cover the caves
        if (_zoom < 1.2f)
            return;

        var font = ST14HubStyle.Font(_cache, ST14HubFont.SemiBold, Math.Clamp((int) (_zoom * 5.5f), 10, 18));
        foreach (var (cell, _) in _layout)
        {
            if (Sector(cell) is not { Loaded: true } || _system.Chart(cell) is not { } chart)
                continue;

            foreach (var exit in chart.Exits)
            {
                if (ToWorld(cell, exit) is { } way)
                    _plates.Add(UIBox2.FromDimensions(ToScreen(way) - new Vector2(ExitSize), new Vector2(ExitSize * 2)));
            }

            foreach (var cave in chart.Caves)
            {
                if (ToWorld(cell, cave.Position) is not { } world)
                    continue;

                var name = Loc.GetString($"st14-tunnel-cave-{cave.Side}");
                var seat = ToScreen(world);
                var down = new Vector2(0, OverTheHall * _zoom);
                var places = new[] { seat - down, seat, seat + down };
                var free = Array.FindIndex(places, place => IsFree(PlateFor(handle, font, name, place)));
                DrawOnPlate(handle, font, name, places[Math.Max(0, free)], ST14HubStyle.GoldLight);
            }
        }
    }

    /// <summary>
    /// The code of a sector and what it is, in its upper corner: no cave gets that far. Close up that corner may lie
    /// outside of the view, then they come down into it as long as there is something of the sector
    /// </summary>
    private void DrawCaveTitle(DrawingHandleScreen handle, Font font, ST14BattleSector sector, Vector2 middle, string? tag)
    {
        const float fromCorner = 14f;
        var line = font.GetLineHeight(1f) + 2f;
        var at = ToScreen(middle + new Vector2(0, ST14SectorGeometry.Radius - fromCorner));
        var lower = new Vector2(at.X, line);
        if (at.Y < lower.Y && ST14SectorGeometry.Contains(ToLocal(sector.Cell, ScreenToWorld(lower))))
            at = lower;

        DrawOnPlate(handle, font, sector.Code, at, Color.White);
        if (tag != null)
            DrawOnPlate(handle, font, Loc.GetString(tag), at + new Vector2(0, line), ST14HubStyle.GoldLight);

        if (IsUnseen(sector.Cell))
            DrawUnseenTitle(handle, font, ToScreen(middle));
    }

    private void DrawUnseenTitle(DrawingHandleScreen handle, Font font, Vector2 at)
    {
        DrawOnPlate(handle, font, Loc.GetString("st14-battle-map-unexplored"), at, Color.White.WithAlpha(0.7f));
    }

    /// <summary>
    /// Words that can be read on dark rock and on pale floor alike
    /// </summary>
    private void DrawOnPlate(DrawingHandleScreen handle, Font font, string text, Vector2 at, Color color)
    {
        var plate = PlateFor(handle, font, text, at);
        _plates.Add(plate);
        handle.DrawRect(plate, Color.Black.WithAlpha(0.6f));
        ST14HubStyle.DrawRotatedText(handle, font, text.ToUpperInvariant(), at, 0, color);
    }

    private static UIBox2 PlateFor(DrawingHandleScreen handle, Font font, string text, Vector2 at)
    {
        var size = new Vector2(handle.GetDimensions(font, text.ToUpperInvariant(), 1f).X + 12f, font.GetLineHeight(1f) + 2f);
        return UIBox2.FromDimensions(at - size / 2, size);
    }

    private bool IsFree(UIBox2 plate)
    {
        return _plates.TrueForAll(other => other.Right <= plate.Left || other.Left >= plate.Right || other.Bottom <= plate.Top || other.Top >= plate.Bottom);
    }

    /// <summary>
    /// Whether the side has not seen anything of the caves under a sector yet. The hive always has
    /// </summary>
    private bool IsUnseen(int cell)
    {
        return _system.State?.Side != ST14GalaxyFaction.Arachnid && _system.Chart(cell) is null or { Blank: true };
    }
}
