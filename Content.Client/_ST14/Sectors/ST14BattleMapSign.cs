using System.Numerics;
using Content.Client._ST14.MainHub;
using Content.Client._ST14.MainHub.Galaxy;
using Content.Shared._ST14.Sectors;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// A sign in the legend of the battle map, drawn like the map draws it: a dot in some colour, a bit of the ground of the
/// caves, or one of the shapes below
/// </summary>
public sealed class ST14BattleMapSign : Control
{
    public enum Shape : byte
    {
        Dot,
        Ground,

        /// <summary>
        /// A way up out of the caves
        /// </summary>
        Exit,

        /// <summary>
        /// The tunnel the hive is digging
        /// </summary>
        Dig,
        Queen,

        /// <summary>
        /// The passages into other sectors
        /// </summary>
        Open,
        Closed,

        /// <summary>
        /// A resource point, and the border between two of them
        /// </summary>
        Point,
        Border,
    }

    private readonly ST14VertexBuffer _buffer = new();
    private readonly Shape _shape;
    private readonly Color _color;
    private readonly Texture? _ground;

    public ST14BattleMapSign(Color dot)
    {
        _shape = Shape.Dot;
        _color = dot;
    }

    public ST14BattleMapSign(Texture ground)
    {
        _shape = Shape.Ground;
        _ground = ground;
    }

    public ST14BattleMapSign(Shape shape)
    {
        _shape = shape;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var middle = (Vector2) PixelSize / 2;
        var size = MathF.Min(PixelSize.X, PixelSize.Y);
        _buffer.Clear();
        switch (_shape)
        {
            case Shape.Dot:
                ST14BattleMapView.AddDot(_buffer, middle, size * 0.42f, _color, _color.A);
                break;
            case Shape.Ground when _ground != null:
                // in a thin frame, without it dark rock is lost on the dark window
                var corner = (middle - new Vector2(size * 0.42f)).Rounded();
                var side = new Vector2(MathF.Round(size * 0.84f));
                handle.DrawRect(UIBox2.FromDimensions(corner, side), ST14HubStyle.Gold);
                handle.DrawTextureRect(_ground, UIBox2.FromDimensions(corner + Vector2.One, side - new Vector2(2f)));
                break;
            case Shape.Exit:
                ST14BattleMapView.AddExit(_buffer, middle, size * 0.36f);
                break;
            case Shape.Dig:
                AddDashes(middle, size, ST14GalaxyColors.Arachnid);
                break;
            case Shape.Queen:
                ST14BattleMapView.AddQueen(_buffer, middle, size * 0.44f);
                break;
            case Shape.Open:
            case Shape.Closed:
                ST14BattleMapView.AddPassage(_buffer, middle, size * 0.4f, Vector2.UnitX, _shape == Shape.Open);
                break;
            case Shape.Point:
                ST14BattleMapView.AddPoint(_buffer, middle, size * 0.36f, ST14BattleMapView.Free);
                break;
            case Shape.Border:
                AddDashes(middle, size, ST14BattleMapView.BorderLine);
                break;
        }

        _buffer.Draw(handle, Texture.White);
    }

    private void AddDashes(Vector2 middle, float size, Color color)
    {
        for (var i = -1; i <= 1; i++)
        {
            var at = middle + new Vector2(i * size * 0.34f, 0);
            _buffer.Line(at - new Vector2(size * 0.12f, 0), at + new Vector2(size * 0.12f, 0), size * 0.18f, color);
        }
    }
}
