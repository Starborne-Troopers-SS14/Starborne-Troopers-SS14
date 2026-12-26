#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors.Generator;
using Content.Server._ST14.Sectors.Generator.Caves;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._ST14;

/// <summary>
/// Walks through a plan of the level under a sector by the outlines of everything solid in it, in cells of an eighth of a
/// tile
/// </summary>
public sealed class ST14CaveWalker
{
    private const int PerTile = ST14SectorShapes.CellsPerTile;

    /// <summary>
    /// Half the size of a trooper and of the brain bug, in cells
    /// </summary>
    public const int Trooper = 3;
    public const int BrainBug = 7;

    public readonly HashSet<Vector2i> Solid = new();
    private readonly Func<Vector2i, bool> _hasFloor;

    public ST14CaveWalker(IEnumerable<ST14PlannedEntity> things, Func<Vector2i, bool> hasFloor)
    {
        _hasFloor = hasFloor;
        foreach (var thing in things.Where(t => t.Id != ST14TunnelGround.Exit))
        {
            var corner = thing.Tile * PerTile + new Vector2i((int) MathF.Round(thing.Shift.X * PerTile), (int) MathF.Round(thing.Shift.Y * PerTile));
            foreach (var (x, y) in ST14SectorShapes.Get(thing.Id).Solid.Cells)
            {
                Solid.Add(corner + new Vector2i(x, y));
            }
        }
    }

    /// <summary>
    /// The cells somebody gets to from a place, step by step. <paramref name="outside"/> is a tile without floor they got
    /// onto: the walls have a gap there
    /// </summary>
    public HashSet<Vector2i> WalkFrom(Vector2 from, int half, out Vector2i? outside)
    {
        var start = new Vector2i((int) (from.X * PerTile) / 2 * 2, (int) (from.Y * PerTile) / 2 * 2);
        var seen = new HashSet<Vector2i> { start };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(start);
        outside = null;
        while (queue.TryDequeue(out var at))
        {
            var tile = new Vector2i((int) MathF.Floor(at.X / (float) PerTile), (int) MathF.Floor(at.Y / (float) PerTile));
            if (!_hasFloor(tile))
            {
                outside = tile;
                break;
            }

            foreach (var way in new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right })
            {
                var next = at + way * 2;
                if (!seen.Contains(next) && Fits(next, half) && seen.Add(next))
                    queue.Enqueue(next);
            }
        }

        return seen;
    }

    private bool Fits(Vector2i cell, int half)
    {
        for (var x = -half; x < half; x++)
        {
            for (var y = -half; y < half; y++)
            {
                if (Solid.Contains(cell + new Vector2i(x, y)))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether they got near a place, in tiles
    /// </summary>
    public static bool Reaches(HashSet<Vector2i> seen, Vector2 place, float near)
    {
        return seen.Any(c => ((Vector2) c / PerTile - place).Length() < near);
    }
}
