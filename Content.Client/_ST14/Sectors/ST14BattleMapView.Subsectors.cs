using System.Linq;
using System.Numerics;
using Content.Client._ST14.MainHub;
using Content.Client._ST14.MainHub.Galaxy;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// The subsectors of the loaded sectors: each sector split between its resource points, every part tinted by the side
/// holding its point. Whoever holds all of them when the round ends takes the sector
/// </summary>
public sealed partial class ST14BattleMapView
{
    // Letters of the points in the client language, one string so a language keeps its own alphabet
    private static string[] PointLetters => Loc.GetString("st14-battle-map-point-letters").Split(' ');
    internal static readonly Color Free = Color.FromHex("#D8D2C2");
    internal static readonly Color BorderLine = ST14HubStyle.GoldLight;
    private static readonly Color PointInk = Color.FromHex("#17140F");

    /// <summary>
    /// The signs of the points in this frame
    /// </summary>
    private readonly List<(Vector2 At, string Letter, ST14GalaxyFaction? Holder)> _points = new();

    /// <summary>
    /// The part of the sector closer to the point than to any other point of the sector, in the tiles of the sector
    /// </summary>
    private static List<Vector2> Subsector(Vector2 point, IEnumerable<Vector2> others)
    {
        var polygon = new List<Vector2>();
        for (var i = 0; i < 6; i++)
        {
            var angle = MathF.PI / 6 + MathF.PI / 3 * i;
            polygon.Add(ST14SectorGeometry.Center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * ST14SectorGeometry.Radius);
        }

        foreach (var other in others)
        {
            var normal = other - point;
            if (normal.LengthSquared() < 0.01f)
                continue;

            polygon = Clip(polygon, (point + other) / 2, normal);
        }

        return polygon;
    }

    /// <summary>
    /// The part of a polygon before a line through <paramref name="at"/>
    /// </summary>
    private static List<Vector2> Clip(List<Vector2> polygon, Vector2 at, Vector2 beyond)
    {
        var clipped = new List<Vector2>();
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var da = Vector2.Dot(a - at, beyond);
            var db = Vector2.Dot(b - at, beyond);
            if (da <= 0)
                clipped.Add(a);

            if (da < 0 != db < 0)
                clipped.Add(a + (b - a) * (da / (da - db)));
        }

        return clipped;
    }

    private IEnumerable<IGrouping<int, ST14SubsectorPoint>> PointsByCell()
    {
        return _system.Live?.Points.Where(p => _layout.ContainsKey(p.Cell)).GroupBy(p => p.Cell) ?? Enumerable.Empty<IGrouping<int, ST14SubsectorPoint>>();
    }

    /// <summary>
    /// A dashed line that breaks off where something is written
    /// </summary>
    private void AddDashed(Vector2 from, Vector2 to, float width, Color color)
    {
        var length = (to - from).Length();
        if (length < 1f)
            return;

        var direction = (to - from) / length;
        const float dash = 7f, gap = 5f;
        for (var at = 0f; at < length; at += dash + gap)
        {
            var (a, b) = (from + direction * at, from + direction * MathF.Min(at + dash, length));
            if (IsFree(UIBox2.FromDimensions(Vector2.Min(a, b), Vector2.Abs(b - a))))
                _buffer.Line(a, b, width, color);
        }
    }

    /// <summary>
    /// The colour of whoever holds a part lies along the borders of all they hold, so it does not cover the ground. The
    /// borders between the parts are dashed
    /// </summary>
    private void AddSubsectors()
    {
        var borders = new List<(Vector2 From, Vector2 To)>();
        foreach (var group in PointsByCell())
        {
            var points = group.ToList();
            for (var i = 0; i < points.Count; i++)
            {
                var polygon = Subsector(points[i].Position, points.Where((_, other) => other != i).Select(p => p.Position));
                if (polygon.Count < 3)
                    continue;

                if (points[i].Holder is { } holder)
                {
                    var own = points[i].Position;
                    AddHeld(group.Key, polygon, ST14GalaxyColors.Of(holder), middle => !points.Exists(p =>
                        p.Holder == holder && p.Position != own && MathF.Abs((p.Position - middle).Length() - (own - middle).Length()) < 0.5f));
                }

                // two parts share a border, it is drawn once. The one around them all is the outline of the sector
                foreach (var (from, to) in polygon.Select((corner, at) => (corner, polygon[(at + 1) % polygon.Count])))
                {
                    if (ST14MapBrush.EdgeDistance((from + to) / 2) > 1.5f && !borders.Exists(b => ((b.From + b.To) / 2 - (from + to) / 2).LengthSquared() < 0.5f))
                        borders.Add((from, to));
                }
            }

            foreach (var (from, to) in borders)
            {
                var (a, b) = (ToScreen(ToWorld(group.Key, from) ?? Vector2.Zero), ToScreen(ToWorld(group.Key, to) ?? Vector2.Zero));
                AddDashed(a, b, 5f, Color.Black.WithAlpha(0.35f));
                AddDashed(a, b, 2.5f, BorderLine);
            }

            borders.Clear();
        }
    }

    /// <summary>
    /// A faint tint over a held part, stronger towards its borders
    /// </summary>
    /// <param name="isBorder">By the middle of a side of the part, false where the next one belongs to the same holder</param>
    private void AddHeld(int cell, List<Vector2> polygon, Color color, Func<Vector2, bool> isBorder)
    {
        const float strong = 0.42f, faint = 0.05f;
        AddFan(polygon, _ => faint);

        // as wide as this in tiles, and close up no wider than so many pixels
        var band = MathF.Min(8f, 30f / _zoom);
        for (var i = 0; i < polygon.Count; i++)
        {
            var from = polygon[i];
            var along = polygon[(i + 1) % polygon.Count] - from;
            if (along.LengthSquared() < 0.01f || !isBorder(from + along / 2))
                continue;

            // the corners run counter-clockwise, so inside is to the left of every border
            var inside = Vector2.Normalize(new Vector2(-along.Y, along.X));
            AddFan(Clip(polygon, from + inside * band, inside), corner => strong * (1f - Vector2.Dot(corner - from, inside) / band));
        }

        void AddFan(List<Vector2> corners, Func<Vector2, float> alpha)
        {
            var vertices = corners.Select(corner => (At: ToScreen(ToWorld(cell, corner) ?? Vector2.Zero), Color: color.WithAlpha(Math.Clamp(alpha(corner), 0f, 1f)))).ToArray();
            for (var i = 2; i < vertices.Length; i++)
            {
                _buffer.Triangle(vertices[0].At, vertices[0].Color, vertices[i - 1].At, vertices[i - 1].Color, vertices[i].At, vertices[i].Color);
            }
        }
    }

    private float PointSize => Math.Clamp(6.5f * _zoom, 11f, 18f);

    /// <summary>
    /// A point is marked where it lies. When the building that holds it or a sign of the plan is there, the mark stands on top
    /// of that, so neither hides the other
    /// </summary>
    private void ArrangePoints(ST14BattleMapStateEvent state)
    {
        var things = Icons().Select(icon => (icon.At, Size: IconSize * IconRing)).ToList();
        foreach (var mark in state.Marks)
        {
            if (SignOf(mark) is not { } sign)
                continue;

            things.Add(sign);
            _taken.Add(Around(sign.At, sign.Size));
        }

        var letters = PointLetters;
        foreach (var group in PointsByCell())
        {
            var index = 0;
            foreach (var point in group)
            {
                var letter = letters[index++ % letters.Length];
                if (ToWorld(point.Cell, point.Position) is not { } world)
                    continue;

                var at = ToScreen(world);
                for (var step = 0; step < 3; step++)
                {
                    // on top of the first there may be another
                    var under = things.Where(thing => (thing.At - at).Length() < thing.Size + PointSize / 2).ToList();
                    if (under.Count == 0)
                        break;

                    var highest = under.MinBy(thing => thing.At.Y - thing.Size);
                    at = highest.At - new Vector2(0, highest.Size + PointSize);
                }

                _points.Add((at, letter, point.Holder));
                _taken.Add(Around(at, PointSize));
            }
        }
    }

    /// <summary>
    /// A diamond on every point, in the colour of the side holding it
    /// </summary>
    private void AddPointMarks()
    {
        foreach (var (at, _, holder) in _points)
        {
            AddPoint(_buffer, at, PointSize, holder is { } side ? ST14GalaxyColors.Of(side) : Free);
        }
    }

    internal static void AddPoint(ST14VertexBuffer buffer, Vector2 at, float size, Color color)
    {
        AddDiamond(buffer, at, size + 3f, Color.Black);
        AddDiamond(buffer, at, size, color);
    }

    private static void AddDiamond(ST14VertexBuffer buffer, Vector2 at, float size, Color color)
    {
        var up = new Vector2(0, -size);
        var right = new Vector2(size, 0);
        buffer.Triangle(at + up, at + right, at - up, color);
        buffer.Triangle(at + up, at - right, at - up, color);
    }

    private void DrawPointLetters(DrawingHandleScreen handle)
    {
        var font = ST14HubStyle.Font(_cache, ST14HubFont.Bold, (int) (PointSize * 0.95f));
        foreach (var (at, letter, holder) in _points)
        {
            ST14HubStyle.DrawRotatedText(handle, font, letter, at, 0, holder == null ? PointInk : Color.White);
        }
    }
}
