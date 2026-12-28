using System.Numerics;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ZLevels.Core.Components;
using Robust.Client.Graphics;
using SixLabors.ImageSharp.PixelFormats;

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
    /// What is drawn of it so far, see <see cref="ST14BattleMapClientSystem.UndergroundPicture"/>
    /// </summary>
    internal OwnedTexture? Picture;

    /// <summary>
    /// The squares of the picture that have to be painted anew, each once
    /// </summary>
    internal readonly Queue<int> Stale = new();
    internal readonly bool[] IsStale = new bool[ST14BattleMapClientSystem.Patches * ST14BattleMapClientSystem.Patches];
}

/// <summary>
/// Keeps the maps of the caves and paints them square by square, only where something has changed. So the map can be
/// drawn while somebody walks, and a frame never takes longer for it
/// </summary>
public sealed partial class ST14BattleMapClientSystem
{
    /// <summary>
    /// Tiles along the side of a square that is painted at once, and how many squares a level is across
    /// </summary>
    private const int Patch = 16;
    internal const int Patches = (ST14UndergroundSheet.Size + Patch - 1) / Patch;

    private const int PatchesPerFrame = 40;

    [Dependency] private IClyde _clyde = default!;

    private readonly Dictionary<int, ST14UndergroundChart> _charts = new();
    private readonly List<int> _news = new();
    private bool _wasUnderground;
    private readonly Rgba32[] _patch = new Rgba32[Patch * CaveScale * Patch * CaveScale];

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
    /// The picture of the caves under a sector, see-through where nobody has been. Null without anything on it
    /// </summary>
    public Texture? UndergroundPicture(int cell)
    {
        return _charts.TryGetValue(cell, out var chart) ? chart.Picture : null;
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
            for (var i = 0; chart.Picture != null && i < chart.IsStale.Length; i++)
            {
                Outdate(chart, i);
            }
        }

        chart.Sheet.Unpack(ev.Runs, _news);
        chart.Blank &= _news.Count == 0;
        foreach (var at in _news)
        {
            Outdate(chart, at % ST14UndergroundSheet.Size, at / ST14UndergroundSheet.Size);
        }

        // they never go away again
        if (ev.Anew || _news.Exists(at => chart.Sheet[at] == ST14UndergroundTile.Exit))
            FindExits(chart);

        Changed?.Invoke();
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

    private static void Outdate(ST14UndergroundChart chart, int x, int y)
    {
        for (var py = Math.Max(0, y - CaveReach) / Patch; py <= Math.Min(ST14UndergroundSheet.Size - 1, y + CaveReach) / Patch; py++)
        {
            for (var px = Math.Max(0, x - CaveReach) / Patch; px <= Math.Min(ST14UndergroundSheet.Size - 1, x + CaveReach) / Patch; px++)
            {
                Outdate(chart, py * Patches + px);
            }
        }
    }

    private static void Outdate(ST14UndergroundChart chart, int patch)
    {
        if (chart.IsStale[patch])
            return;

        chart.IsStale[patch] = true;
        chart.Stale.Enqueue(patch);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_wasUnderground == Underground)
            return;

        _wasUnderground = !_wasUnderground;
        Changed?.Invoke();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var left = PatchesPerFrame;
        foreach (var (cell, chart) in _charts)
        {
            while (left > 0 && chart.Stale.TryDequeue(out var patch))
            {
                left--;
                chart.IsStale[patch] = false;
                chart.Picture ??= EmptyPicture(cell);
                Paint(chart, cell, patch);
            }
        }
    }

    private OwnedTexture EmptyPicture(int cell)
    {
        var size = new Vector2i(ST14UndergroundSheet.Size, ST14UndergroundSheet.Size) * CaveScale;
        var picture = _clyde.CreateBlankTexture<Rgba32>(size, $"st14-battle-map-caves-{cell}", Smooth);

        // it comes with whatever was in the memory before
        picture.SetSubImage(Vector2i.Zero, size, new ReadOnlySpan<Rgba32>(new Rgba32[size.X * size.Y]));
        return picture;
    }

    private void Paint(ST14UndergroundChart chart, int cell, int patch)
    {
        var left = patch % Patches * Patch;
        var bottom = patch / Patches * Patch;
        var size = new Vector2i(Math.Min(Patch, ST14UndergroundSheet.Size - left), Math.Min(Patch, ST14UndergroundSheet.Size - bottom));
        PaintCaves(chart.Sheet, cell, left, bottom, size, _patch);

        // rows of a picture go down, rows of a map go up
        var corner = new Vector2i(left, ST14UndergroundSheet.Size - bottom - size.Y) * CaveScale;
        chart.Picture!.SetSubImage(corner, size * CaveScale, new ReadOnlySpan<Rgba32>(_patch, 0, size.X * size.Y * CaveScale * CaveScale));
    }
}
