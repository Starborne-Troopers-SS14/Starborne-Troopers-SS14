using System.Linq;
using Content.Shared._ST14.CCVar;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.MainHub;
using Robust.Shared.Random;

namespace Content.Server._ST14.MainHub;

/// <summary>
/// The command of the hive on the galaxy map: no player gives its orders, so when the initiative is with the Arachnids
/// the server weighs the sectors they may strike and picks one, with the sector to gather in. Nothing here waits for
/// anybody: the choice stands the moment the battle before it is over. An admin may still overrule it on the map
/// </summary>
public sealed partial class ST14GalaxyWarSystem
{
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>
    /// Picks the next battle for the hive if it is its turn and nothing is picked yet
    /// </summary>
    private void HiveTurn(string planet)
    {
        if (!_cfg.GetCVar(ST14CVars.HiveAi) || _picked.Contains(planet) || _fights.ContainsKey(planet) ||
            !_wars.TryGetValue(planet, out var war) || war.Turn != ST14GalaxyFaction.Arachnid ||
            !_protoMan.TryIndex<ST14HiveMindPrototype>(_cfg.GetCVar(ST14CVars.HiveAiMind), out var mind))
        {
            return;
        }

        var best = -1;
        var bestScore = float.MinValue;
        foreach (var cell in war.TargetOptions(ST14GalaxyFaction.Arachnid).Order())
        {
            var score = HiveScore(war, cell, mind.War) + _random.NextFloat(0f, mind.War.Whim);
            if (score <= bestScore)
                continue;

            best = cell;
            bestScore = score;
        }

        if (best < 0)
            return;

        _targets[planet] = best;
        _picked.Add(planet);
        _stagings.Remove(planet);

        // the swarm gathers where its own ground lies behind it, and where its nests already stand
        var staging = war.StagingOptions(best)
            .OrderByDescending(c => war.Grid.Neighbours[c].Count(n => war.Cells[n].Faction == ST14GalaxyFaction.Arachnid) + (war.Cells[c].Initialized ? 2 : 0) + (war.Cells[c].Hive ? 2 : 0))
            .FirstOrDefault(-1);
        if (staging >= 0)
            _stagings[planet] = staging;

        _sawmill.Info($"The hive strikes sector {war.Cells[best].Code} of {planet}, gathering in {(staging >= 0 ? war.Cells[staging].Code : "the sector itself")}");
    }

    /// <summary>
    /// How much the hive wants to strike a sector
    /// </summary>
    public float HiveScore(ST14PlanetWar war, int cell, ST14HiveWarWeights weights)
    {
        var score = 0f;
        foreach (var neighbour in war.Grid.Neighbours[cell])
        {
            score += war.Cells[neighbour].Faction == ST14GalaxyFaction.Arachnid ? weights.HiveNeighbour : weights.TrooperNeighbour;
        }

        var data = war.Cells[cell];
        if (data.Base)
            score += weights.Base;

        if (data.Faction == ST14GalaxyFaction.Federation && !war.StagingOptions(cell).Any())
            score += weights.NoStaging;

        var dead = data.BugsKilled + data.TroopersKilled;
        if (dead > 0)
            score += weights.Bloodshed * data.TroopersKilled / dead;

        return score;
    }
}
