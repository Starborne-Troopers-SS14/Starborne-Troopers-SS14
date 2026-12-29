using System.Numerics;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ZLevels.Core.Components;
using Robust.Client.Graphics;

namespace Content.Client._ST14.Sectors;

/// <summary>
/// The map of the caves and tunnels under one sector, as far as the server told it
/// </summary>
public sealed class ST14UndergroundChart
{
    public readonly ST14UndergroundSheet Sheet = new();

    /// <summary>
    /// The middles of the ways up that are known, in the tiles of the sector
    /// </summary>
    public readonly List<Vector2> Exits = new();

    /// <summary>
    /// The caves by their names, only the hive has them
    /// </summary>
    public ST14UndergroundCave[] Caves = [];

    /// <summary>
    /// Nobody of the side has seen anything of it yet
    /// </summary>
    public bool Blank = true;

    /// <summary>
    /// What is drawn of it so far, null as long as there is nothing on it
    /// </summary>
    internal ST14MapPicture? Picture;
}

/// <summary>
/// Keeps the maps of the caves. They can be drawn while somebody walks: only what has changed is painted anew
/// </summary>
public sealed partial class ST14BattleMapClientSystem
{
    private readonly Dictionary<int, ST14UndergroundChart> _charts = new();
    private readonly List<int> _news = new();
    private bool _wasUnderground;

    /// <summary>
    /// The player is in the caves under a sector of the battle: the map shows those, not the ground above
    /// </summary>
    public bool Underground => State is { Active: true, Here: >= 0 } && OwnMap() is { } map &&
                               TryComp<ST14ZMapComponent>(map, out var level) && level.Depth == ST14UndergroundSheet.Depth;

    private void InitializeUnderground()
    {
        SubscribeNetworkEvent<ST14UndergroundMapEvent>(OnUnderground);
    }

    private void ClearUnderground()
    {
        foreach (var chart in _charts.Values)
        {
            chart.Picture?.Dispose();
        }

        _charts.Clear();
    }

    /// <summary>
    /// What is known of the caves under a sector, null until the server said anything about them
    /// </summary>
    public ST14UndergroundChart? Chart(int cell)
    {
        return _charts.GetValueOrDefault(cell);
    }

    /// <summary>
    /// The caves under a sector for a map that shows a tile <paramref name="zoom"/> pixels wide, see-through where nobody
    /// has been. Null without anything on it
    /// </summary>
    public Texture? UndergroundPicture(int cell, float zoom)
    {
        return _charts.TryGetValue(cell, out var chart) ? chart.Picture?.For(zoom) : null;
    }

    private void OnUnderground(ST14UndergroundMapEvent ev)
    {
        if (ev.Round != _round)
            return;

        if (!_charts.TryGetValue(ev.Cell, out var chart))
            _charts[ev.Cell] = chart = new ST14UndergroundChart();

        _news.Clear();
        if (ev.Anew)
        {
            chart.Sheet.Clear();
            chart.Caves = ev.Caves;
            chart.Blank = true;
            chart.Picture?.OutdateAll();
        }

        chart.Sheet.Unpack(ev.Runs, _news);
        chart.Blank &= _news.Count == 0;
        foreach (var at in _news)
        {
            chart.Picture ??= CavePicture(chart.Sheet, ev.Cell);
            chart.Picture.Outdate(at % ST14UndergroundSheet.Size, at / ST14UndergroundSheet.Size, CaveReach);
        }

        // they never go away again
        if (ev.Anew || _news.Exists(at => chart.Sheet[at] == ST14UndergroundTile.Exit))
            FindExits(chart);

        Changed?.Invoke();
    }

    private ST14MapPicture CavePicture(ST14UndergroundSheet sheet, int cell)
    {
        return new ST14MapPicture(_clyde, $"st14-battle-map-caves-{cell}",
            (left, bottom, size, pixels) => PaintCaves(sheet, cell, left, bottom, size, pixels));
    }

    /// <summary>
    /// A way up is two tiles wide and deep, its lower left one tells where it is
    /// </summary>
    private static void FindExits(ST14UndergroundChart chart)
    {
        chart.Exits.Clear();
        for (var y = 0; y < ST14UndergroundSheet.Size; y++)
        {
            for (var x = 0; x < ST14UndergroundSheet.Size; x++)
            {
                if (chart.Sheet.Get(x, y) == ST14UndergroundTile.Exit && chart.Sheet.Get(x - 1, y) != ST14UndergroundTile.Exit &&
                    chart.Sheet.Get(x, y - 1) != ST14UndergroundTile.Exit)
                {
                    chart.Exits.Add(new Vector2(x + 1, y + 1));
                }
            }
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_wasUnderground == Underground)
            return;

        _wasUnderground = !_wasUnderground;
        Changed?.Invoke();
    }
}
