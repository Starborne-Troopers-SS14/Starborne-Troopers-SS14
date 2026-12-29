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
    /// The caves are shown, not the ground above them
    /// </summary>
    private bool _below;

    /// <summary>
    /// Where the queens are marked in this frame, and where they sit
    /// </summary>
    private readonly List<(Vector2 Sign, Vector2 Seat)> _queens = new();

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
        buffer.Triangle(at + new Vector2(0, -size * 0.62f), at + new Vector2(size * 0.58f, size * 0.08f), at + new Vector2(-size * 0.58f, size * 0.08f), SignInk);
        buffer.Line(at + new Vector2(0, size * 0.05f), at + new Vector2(0, size * 0.62f), size * 0.42f, SignInk);
    }

    private static void AddArch(ST14VertexBuffer buffer, Vector2 at, float size, Color color)
    {
        buffer.Circle(at, size, color, 24);
        buffer.Line(at, at + new Vector2(0, size), size * 2, color);
    }

    private float QueenSize => Math.Clamp(_zoom * 4f, 9f, 19f);

    private void AddQueens()
    {
        foreach (var (sign, seat) in _queens)
        {
            // pushed aside from afar, a string holds her sign to where she sits
            if (sign != seat)
            {
                _buffer.Line(seat, sign, 4f, Color.Black.WithAlpha(0.7f));
                _buffer.Line(seat, sign, 2f, ST14GalaxyColors.Arachnid);
            }

            AddQueen(_buffer, sign, QueenSize);
        }
    }

    /// <summary>
    /// The sign of a queen: a crown on a round shield in the colour of the hive
    /// </summary>
    internal static void AddQueen(ST14VertexBuffer buffer, Vector2 at, float size)
    {
        var crown = Color.FromHex("#FFEFD2");
        buffer.Circle(at, size + 2f, Color.Black, 28);
        buffer.Circle(at, size, ST14GalaxyColors.Arachnid, 28);

        // the band, the three points and a pearl on each
        var (left, right, foot) = (new Vector2(-size * 0.55f, 0), new Vector2(size * 0.55f, 0), new Vector2(0, size * 0.42f));
        buffer.Line(at + left + foot, at + right + foot, size * 0.26f, crown);
        for (var i = -1; i <= 1; i++)
        {
            var tip = at + new Vector2(i * size * 0.58f, i == 0 ? -size * 0.58f : -size * 0.36f);
            var root = at + new Vector2(i * size * 0.34f, size * 0.34f);
            buffer.Triangle(tip, root - new Vector2(size * 0.24f, 0), root + new Vector2(size * 0.24f, 0), crown);
            buffer.Circle(tip, size * 0.13f, crown, 10);
        }
    }

    /// <summary>
    /// Whether the side has not seen anything of the caves under a sector yet. The hive always has
    /// </summary>
    private bool IsUnseen(int cell)
    {
        return _system.State?.Side != ST14GalaxyFaction.Arachnid && _system.Chart(cell) is null or { Blank: true };
    }
}
