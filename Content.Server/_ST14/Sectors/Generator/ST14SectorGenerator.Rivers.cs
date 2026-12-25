using System.Numerics;
using Robust.Shared.Maths;
using static Content.Server._ST14.Sectors.Generator.ST14SectorLooks;

namespace Content.Server._ST14.Sectors.Generator;

/// <summary>
/// Beds of rivers that dried up long ago. They wind across the sector around the cliffs: cracked mud along the middle,
/// stones washed up along the banks, grass where the last water stood, at both ends of them
/// </summary>
public sealed partial class ST14SectorGenerator
{
    /// <summary>
    /// Finds the ways of the rivers. Comes before the rocks, so none stands in a bed
    /// </summary>
    private void RunRivers()
    {
        const int shortest = 40;
        const float bed = 2.4f;

        for (var i = 0; i < _style.Rivers; i++)
        {
            List<Vector2>? longest = null;
            for (var tries = 0; tries < 24; tries++)
            {
                var river = RunRiver(_random.Next(70, 150));
                if (longest == null || river.Count > longest.Count)
                    longest = river;
            }

            if (longest == null || longest.Count < shortest)
                continue;

            _plan.Rivers.Add(longest);
            foreach (var at in longest)
            {
                _canvas.PaintDisc(at.X, at.Y, bed, ST14Ground.Open);
            }
        }
    }

    /// <summary>
    /// A river swings from side to side in even bends and turns aside in front of a cliff. It ends where there is no way on
    /// </summary>
    private List<Vector2> RunRiver(int length)
    {
        const float clear = 3.4f;

        var river = new List<Vector2>();
        var at = new Vector2(Between(30f, Size - 30f), Between(30f, Size - 30f));
        if (!CanRun(at, clear))
            return river;

        var course = Between(0f, MathF.Tau);
        var bend = Between(26f, 44f);
        var swing = Between(0.7f, 1.1f);
        var phase = Between(0f, MathF.Tau);
        for (var i = 0; i < length; i++)
        {
            var heading = course + swing * MathF.Sin(MathF.Tau * i / bend + phase);
            var found = false;
            for (var turn = 0; turn < 7 && !found; turn++)
            {
                // straight on, then a little to either side, further and further
                var aside = (turn + 1) / 2 * 0.36f * (turn % 2 == 0 ? 1f : -1f);
                var way = Direction(heading + aside);
                if (!CanRun(at + way * 2f, clear) || !CanRun(at + way * 5f, clear) || Meets(river, at + way * 3f))
                    continue;

                // once turned aside it does not come back at the same cliff
                course += aside * 0.5f;
                at += way;
                found = true;
            }

            if (!found)
                break;

            river.Add(at);
        }

        return river;
    }

    /// <summary>
    /// The river would come back to a stretch of itself it left long ago
    /// </summary>
    private static bool Meets(List<Vector2> river, Vector2 at)
    {
        const float apart = 9f;
        const int behind = 20;

        for (var i = 0; i < river.Count - behind; i += 3)
        {
            if ((river[i] - at).LengthSquared() < apart * apart)
                return true;
        }

        return false;
    }

    private bool CanRun(Vector2 at, float clear)
    {
        const float fromPoints = 12f;
        const float fromRivers = 14f;

        if (ClearanceAt(at.X, at.Y) < clear)
            return false;

        foreach (var point in _plan.Points)
        {
            if ((Middle(point) - at).LengthSquared() < fromPoints * fromPoints)
                return false;
        }

        foreach (var river in _plan.Rivers)
        {
            for (var i = 0; i < river.Count; i += 4)
            {
                if ((river[i] - at).LengthSquared() < fromRivers * fromRivers)
                    return false;
            }
        }

        return true;
    }

    private void LayRivers()
    {
        foreach (var river in _plan.Rivers)
        {
            LayRiver(river);
        }
    }

    private void LayRiver(List<Vector2> river)
    {
        const float half = 2.6f;

        // the mud cracked all along the bed, the drawings lie the way the water ran, here and there two side by side
        foreach (var (aside, share) in (ReadOnlySpan<(float, float)>) [(0f, 1f), (1.5f, 0.3f), (-1.5f, 0.3f)])
        {
            var next = 0f;
            for (var i = 0; i < river.Count; i++)
            {
                if (i < next)
                    continue;

                var way = WayOf(river, i);
                var at = river[i] + new Vector2(-way.Y, way.X) * (aside + Between(-0.5f, 0.5f));
                next = i + (Chance(share) && LayCrack(at, way) is { } crack ? 2f * Radius(crack.Half, way) * Between(0.68f, 0.82f) : aside == 0f ? 0.5f : 2f);
            }
        }

        // the outer bank of a bend is washed out to the stone, on the inner one sand and grass stayed
        foreach (var bank in (ReadOnlySpan<int>) [-1, 1])
        {
            for (var i = 1f; i < river.Count - 1; i += Between(0.45f, 1f))
            {
                var at = river[(int) i];
                var way = WayOf(river, (int) i);
                var before = WayOf(river, Math.Max(0, (int) i - 6));
                var outer = Math.Clamp((before.Y * way.X - before.X * way.Y) * bank * 1.5f, -1f, 1f);

                // and neither is the same all the way
                var washed = 0.55f + 0.35f * outer + (Field(at.X, at.Y, 9f, 13 + bank) - 0.5f) * 0.9f;
                at += new Vector2(-way.Y, way.X) * bank * (half + Between(-0.25f, 0.45f + 0.5f * Between(0f, 1f)));
                if (Chance(washed))
                    LayWithCompany(PickWeighted([0.55f, 0.36f, 0.09f]) switch { 0 => Stones, 1 => Flats, _ => Slabs }, at, _random.Next(0, 2));
                else if (Chance(0.3f))
                    LayWithCompany(PickWeighted([0.45f, 0.3f, 0.25f]) switch { 0 => Reeds, 1 => Mounds, _ => Tufts }, at, _random.Next(0, 2));
            }
        }

        foreach (var at in river)
        {
            _canvas.PaintDisc(at.X, at.Y, half - 0.7f, ST14Ground.Bare);
        }

        // the last water stood at its ends: a pan with grass around it
        foreach (var end in (ReadOnlySpan<Vector2>) [river[0], river[^1]])
        {
            SpreadCracks(end, _random.Next(4, 9));
            for (var i = _random.Next(2, 5); i > 0; i--)
            {
                var at = end + Direction(Between(0f, MathF.Tau)) * new Vector2(1f, 0.74f) * Between(4.5f, 7.5f);
                if (IsGround(at) && Chance(0.5f))
                    GrowThicket(at);
                else
                    GrowMeadow(at);
            }
        }
    }

    /// <summary>
    /// The way the water ran at a point of a river
    /// </summary>
    private static Vector2 WayOf(List<Vector2> river, int at)
    {
        var way = river[Math.Min(river.Count - 1, at + 2)] - river[Math.Max(0, at - 2)];
        return way.LengthSquared() < 0.01f ? Vector2.UnitX : Vector2.Normalize(way);
    }
}
