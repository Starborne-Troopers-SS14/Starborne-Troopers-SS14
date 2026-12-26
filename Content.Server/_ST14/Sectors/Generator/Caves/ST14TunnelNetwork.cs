using System.Linq;
using System.Numerics;

namespace Content.Server._ST14.Sectors.Generator.Caves;

/// <summary>
/// A tunnel of the hive, dug or not: the caves it joins by their numbers and the points it goes through, the first in the
/// one and the last in the other
/// </summary>
public sealed record ST14TunnelRoute(int From, int To, List<Vector2> Way)
{
    /// <summary>
    /// In tiles
    /// </summary>
    public readonly float Length = Way.Count * ST14TunnelGround.Stretch;
}

/// <summary>
/// All the tunnels there can be between the caves of a sector. Every cave can be reached from every other through them,
/// and here and there one can go in a circle
/// </summary>
/// <param name="Seed">The rock they were thought out in: with another one a tunnel may run into something hard</param>
public sealed record ST14TunnelNetwork(int Seed, List<ST14TunnelRoute> Routes)
{
    /// <summary>
    /// The tunnels a hive has from the beginning: from one of its caves to another as far as they go, else out of one of them
    /// </summary>
    /// <param name="homes">The caves the hive lives in</param>
    public List<ST14TunnelRoute> First(IReadOnlyList<int> homes, int least, int most, System.Random random)
    {
        var first = new List<ST14TunnelRoute>();
        if (homes.Count > 1 && most > 0)
        {
            var between = Between(homes[0], homes[1]);
            first.AddRange(between.Take(most));

            // too far for so few: a piece at either end
            if (between.Count > most && most > 1)
                first[^1] = between[^1];
        }

        var others = Routes
            .Except(first)
            .OrderBy(r => homes.Contains(r.From) || homes.Contains(r.To) ? 0 : 1)
            .ThenBy(r => r.Length)
            .ToList();

        while (others.Count > 0 && first.Count < most && (first.Count < least || random.Next(2) == 0))
        {
            first.Add(others[0]);
            others.RemoveAt(0);
        }

        return first;
    }

    /// <summary>
    /// The tunnels of the shortest way from one cave to another, in order
    /// </summary>
    private List<ST14TunnelRoute> Between(int from, int to)
    {
        var ways = new Dictionary<int, (float Length, ST14TunnelRoute? Last)> { [from] = (0f, null) };
        for (var round = 0; round < Routes.Count; round++)
        {
            foreach (var route in Routes)
            {
                Step(route, route.From, route.To);
                Step(route, route.To, route.From);
            }
        }

        var tunnels = new List<ST14TunnelRoute>();
        for (var at = to; ways.TryGetValue(at, out var way) && way.Last is { } last;)
        {
            tunnels.Add(last);
            at = last.From == at ? last.To : last.From;
        }

        tunnels.Reverse();
        return tunnels;

        void Step(ST14TunnelRoute route, int a, int b)
        {
            if (ways.TryGetValue(a, out var way) && (!ways.TryGetValue(b, out var other) || way.Length + route.Length < other.Length))
                ways[b] = (way.Length + route.Length, route);
        }
    }
}
