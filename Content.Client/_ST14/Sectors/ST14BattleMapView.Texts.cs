using System.Linq;
using System.Numerics;
using Content.Client._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// What is written on the battle map. Everything stands on a dark plate, so it can be read on pale sand and on dark rock
/// alike. The places are found before anything is drawn: signs and words keep out of each other's way, and lines break off
/// before them
/// </summary>
public sealed partial class ST14BattleMapView
{
    /// <summary>
    /// Tiles from where a queen sits to the rock over her hall
    /// </summary>
    private const float OverTheHall = 13f;

    private static readonly Color QueenText = Color.FromHex("#FFBE93");

    /// <summary>
    /// The words of this frame on their plates: first so many names of places, then those of people
    /// </summary>
    private readonly List<(UIBox2 Plate, Font Font, string Text, Color Color)> _texts = new();
    private int _places;

    /// <summary>
    /// Where there is something already, words or a sign
    /// </summary>
    private readonly List<UIBox2> _taken = new();

    /// <summary>
    /// Finds a place for everything that is written on the map: the signs stay where they belong, the words go round them
    /// </summary>
    private void Arrange(DrawingHandleScreen handle, ST14BattleMapStateEvent state)
    {
        _texts.Clear();
        _taken.Clear();
        _queens.Clear();
        _points.Clear();
        _taken.AddRange(Icons().Select(icon => Around(icon.At, IconSize * IconRing)));
        if (_below)
            ArrangeCaves(handle);
        else
            ArrangePoints(state);

        var people = People(state);
        _taken.AddRange(people.Select(person => Around(person.At, DotSize)));
        var far = TitleFont(0.16f, 26);
        foreach (var (cell, place) in _layout)
        {
            if (Sector(cell) is not { } sector)
                continue;

            if (sector.Loaded)
            {
                ArrangeTitle(handle, sector, place.Position, TagOf(state, cell));
                continue;
            }

            var plate = PlateFor(handle, far, sector.Code, ToScreen(place.Position));
            Write(handle, far, sector.Code, IntoView(cell, plate.Center, plate.Size) ?? plate.Center, Color.White.WithAlpha(0.6f));
        }

        _places = _texts.Count;
        var font = ST14HubStyle.Font(_cache, ST14HubFont.Medium, 12);
        foreach (var (at, name, color) in people)
        {
            WriteBeside(handle, font, name, color, at, DotSize + 1f);
        }
    }

    /// <summary>
    /// Where the player and their squad are, and what to call them
    /// </summary>
    private List<(Vector2 At, string Name, Color Color)> People(ST14BattleMapStateEvent state)
    {
        var people = new List<(Vector2 At, string Name, Color Color)>();
        if (state.Here >= 0 && _system.OwnPosition() is { } position && ToWorld(state.Here, position) is { } own)
            people.Add((ToScreen(own), Loc.GetString("st14-battle-map-you").ToUpperInvariant(), Color.White));

        foreach (var mate in _system.Live?.Mates ?? [])
        {
            if (!mate.Me && ToWorld(mate.Cell, mate.Position) is { } world)
                people.Add((ToScreen(world), mate.Name, Color.White.WithAlpha(mate.Below == _below ? 1f : Dimmed)));
        }

        return people;
    }

    private static string? TagOf(ST14BattleMapStateEvent state, int cell)
    {
        return cell == state.Here ? "st14-battle-map-tag-here"
            : cell == state.Target ? "st14-battle-map-tag-target"
            : cell == state.Staging ? "st14-battle-map-tag-staging"
            : null;
    }

    /// <summary>
    /// A font that grows with the sectors on the screen
    /// </summary>
    private Font TitleFont(float share, int most)
    {
        return ST14HubStyle.Font(_cache, ST14HubFont.SemiBold, Math.Clamp((int) (ST14SectorGeometry.Radius * _zoom * share), 9, most));
    }

    /// <summary>
    /// The code of a sector and what it is. Where there is no room for both the code alone
    /// </summary>
    private void ArrangeTitle(DrawingHandleScreen handle, ST14BattleSector sector, Vector2 middle, string? tag)
    {
        var code = (sector.Code, TitleFont(0.055f, 19), Color.White);
        var small = TitleFont(0.042f, 14);
        if (tag == null)
        {
            WriteInCorner(handle, sector.Cell, middle, true, code);
        }
        else
        {
            var what = (Loc.GetString(tag).ToUpperInvariant(), small, ST14HubStyle.GoldLight);
            if (!WriteInCorner(handle, sector.Cell, middle, false, code, what) && !WriteInCorner(handle, sector.Cell, middle, false, code))
                WriteInCorner(handle, sector.Cell, middle, true, code, what);
        }

        if (!_below || !IsUnseen(sector.Cell))
            return;

        // the lines over the sector say the same, so where it does not fit it is left out
        var unseen = Loc.GetString("st14-battle-map-unexplored").ToUpperInvariant();
        var plate = PlateFor(handle, small, unseen, ToScreen(middle));
        if (new UIBox2(Vector2.Zero, PixelSize).Encloses(plate) && IsFree(plate))
            Write(handle, small, unseen, plate.Center, Color.White.WithAlpha(0.7f));
    }

    /// <summary>
    /// The place for something of this size where the edge of the view does not cut it off, null when it would not all be in
    /// its sector there
    /// </summary>
    private Vector2? IntoView(int cell, Vector2 at, Vector2 size)
    {
        var inView = Vector2.Clamp(at, size / 2, Vector2.Max(size / 2, PixelSize - size / 2));
        var plate = UIBox2.FromDimensions(inView - size / 2, size);
        var corners = new[] { plate.TopLeft, plate.TopRight, plate.BottomLeft, plate.BottomRight };
        return corners.All(corner => IsInSector(cell, corner)) ? inView : null;
    }

    private bool IsInSector(int cell, Vector2 pixel)
    {
        return ST14SectorGeometry.Contains(ToLocal(cell, ScreenToWorld(pixel)));
    }

    /// <summary>
    /// The place for something of this size as far in the upper or the lower corner of a sector as it fits. When that is cut
    /// off by the edge of the view, the next one towards the other corner that is not
    /// </summary>
    private Vector2 InCorner(int cell, Vector2 middle, Vector2 size, bool upper)
    {
        const float slope = 1.7320508f;
        var down = upper ? 1 : -1;
        var corner = Corner(middle, upper ? 1 : 4) + new Vector2(0, down * (size.X / 2 / slope + size.Y / 2 + 4f));
        for (var at = corner; IsInSector(cell, at); at.Y += down * size.Y / 4)
        {
            if (IntoView(cell, at, size) is { } place)
                return place;
        }

        return corner;
    }

    /// <summary>
    /// Writes some lines into the upper corner of a sector or, when something is there, into the lower one
    /// </summary>
    /// <param name="force">When both are taken, over what is in the upper one</param>
    private bool WriteInCorner(DrawingHandleScreen handle, int cell, Vector2 middle, bool force, params (string Text, Font Font, Color Color)[] lines)
    {
        var plates = lines.Select(line => PlateFor(handle, line.Font, line.Text, Vector2.Zero)).ToArray();
        var size = new Vector2(plates.Max(plate => plate.Width), plates.Sum(plate => plate.Height));
        var places = new[] { InCorner(cell, middle, size, true), InCorner(cell, middle, size, false) };
        var free = Array.FindIndex(places, place => IsFree(UIBox2.FromDimensions(place - size / 2, size)));
        if (free < 0 && !force)
            return false;

        var at = places[Math.Max(0, free)] - new Vector2(0, size.Y / 2);
        for (var i = 0; i < lines.Length; i++)
        {
            Write(handle, lines[i].Font, lines[i].Text, at + new Vector2(0, plates[i].Height / 2), lines[i].Color);
            at.Y += plates[i].Height;
        }

        return true;
    }

    /// <summary>
    /// The queens beside the ways out, and the names the hive hears of its caves by over the hall each queen could sit in.
    /// Where something is there already, in the hall or under it
    /// </summary>
    private void ArrangeCaves(DrawingHandleScreen handle)
    {
        foreach (var (cell, _) in _layout)
        {
            if (Sector(cell) is not { Loaded: true } || _system.Chart(cell) is not { } chart)
                continue;

            foreach (var exit in chart.Exits)
            {
                if (ToWorld(cell, exit) is { } way)
                    _taken.Add(Around(ToScreen(way), ExitSize + 2f));
            }
        }

        foreach (var queen in _system.Live?.Queens ?? [])
        {
            if (ToWorld(queen.Cell, queen.Position) is { } world)
                ArrangeQueen(ToScreen(world));
        }

        // from afar the names would cover the caves
        if (_zoom < 1.2f)
            return;

        var font = ST14HubStyle.Font(_cache, ST14HubFont.SemiBold, Math.Clamp((int) (_zoom * 5.5f), 10, 18));
        var down = new Vector2(0, OverTheHall * _zoom);
        foreach (var (cell, _) in _layout)
        {
            if (Sector(cell) is not { Loaded: true } || _system.Chart(cell) is not { } chart)
                continue;

            foreach (var cave in chart.Caves)
            {
                if (ToWorld(cell, cave.Position) is not { } world)
                    continue;

                var seat = ToScreen(world);
                WriteWhereFree(handle, font, Loc.GetString($"st14-tunnel-cave-{cave.Side}").ToUpperInvariant(), ST14HubStyle.GoldLight, seat - down, seat, seat + down);
            }
        }

        foreach (var (sign, _) in _queens)
        {
            WriteBeside(handle, font, Loc.GetString("st14-battle-map-queen").ToUpperInvariant(), QueenText, sign, QueenSize + 2f);
        }
    }

    /// <summary>
    /// Marks a queen where she sits. From afar the ways out of her cave are marked right beside her, then she moves over
    /// </summary>
    private void ArrangeQueen(Vector2 seat)
    {
        var size = QueenSize + 2f;
        var sign = seat;
        for (var away = 0; away <= 4 && !IsFree(Around(sign, size)); away++)
        {
            for (var i = 0; i < 12; i++)
            {
                var angle = MathF.Tau * i / 12;
                var there = seat + new Vector2(MathF.Cos(angle), -MathF.Sin(angle)) * (size * (0.75f + 0.5f * away));
                if (!IsFree(Around(there, size)))
                    continue;

                sign = there;
                break;
            }
        }

        _queens.Add((sign, seat));
        _taken.Add(Around(sign, size));
    }

    private void Write(DrawingHandleScreen handle, Font font, string text, Vector2 at, Color color)
    {
        var plate = PlateFor(handle, font, text, at);
        _taken.Add(plate);
        _texts.Add((plate, font, text, color));
    }

    /// <summary>
    /// Writes something at the first of these places that is free, or at the first of all
    /// </summary>
    private void WriteWhereFree(DrawingHandleScreen handle, Font font, string text, Color color, params Vector2[] places)
    {
        var free = Array.FindIndex(places, place => IsFree(PlateFor(handle, font, text, place)));
        Write(handle, font, text, places[Math.Max(0, free)], color);
    }

    /// <summary>
    /// Names a sign of some size: over it, or where there is room around it. Beside the edge of the view where the name is
    /// not cut off
    /// </summary>
    private void WriteBeside(DrawingHandleScreen handle, Font font, string text, Color color, Vector2 sign, float size)
    {
        var plate = PlateFor(handle, font, text, sign);
        var over = new Vector2(0, size + plate.Height / 2 + 2f);
        var aside = new Vector2(size + plate.Width / 2 + 2f, 0);
        var places = new[]
        {
            sign - over, sign + over, sign + aside, sign - aside,
            sign - over * 2, sign + over * 2, sign + aside * 2, sign - aside * 2, sign - over * 3, sign + over * 3,
        };

        var view = new UIBox2(Vector2.Zero, PixelSize);
        if (view.Contains(sign))
            places = places.OrderByDescending(place => view.Encloses(PlateFor(handle, font, text, place))).ToArray();

        WriteWhereFree(handle, font, text, color, places);
    }

    private static void DrawTexts(DrawingHandleScreen handle, IEnumerable<(UIBox2 Plate, Font Font, string Text, Color Color)> texts)
    {
        foreach (var (plate, font, text, color) in texts)
        {
            handle.DrawRect(plate, Color.Black.WithAlpha(0.6f * color.A));
            ST14HubStyle.DrawRotatedText(handle, font, text, plate.Center, 0, color);
        }
    }

    private static UIBox2 PlateFor(DrawingHandleScreen handle, Font font, string text, Vector2 at)
    {
        var size = new Vector2(handle.GetDimensions(font, text, 1f).X + 12f, font.GetLineHeight(1f) + 2f);
        return UIBox2.FromDimensions(at - size / 2, size);
    }

    private static UIBox2 Around(Vector2 at, float size)
    {
        return UIBox2.FromDimensions(at - new Vector2(size), new Vector2(size * 2));
    }

    private bool IsFree(UIBox2 place)
    {
        return _taken.TrueForAll(other => other.Right <= place.Left || other.Left >= place.Right || other.Bottom <= place.Top || other.Top >= place.Bottom);
    }
}
