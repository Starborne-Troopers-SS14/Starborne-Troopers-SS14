using System.Linq;
using Content.Server._ST14.Caves;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._ST14.Sectors;

/// <summary>
/// The map of the caves and tunnels, for whoever is down there. The hive knows all of them. The troopers begin with an
/// empty sheet: a place gets onto it when one of them has seen it, the way it was then. Only what is on the sheet of a
/// side is ever sent to it
/// </summary>
public sealed partial class ST14BattleMapSystem
{
    /// <summary>
    /// Every trooper looks around once in so many ticks, and everybody with the map open is sent the news once in so many.
    /// A share of them each tick, so no tick has to do it all
    /// </summary>
    private const int LookEvery = 6;
    private const int SendEvery = 8;

    [Dependency] private ST14TunnelSystem _tunnels = default!;

    /// <summary>
    /// A level on the map of a side, and the tiles that changed on it in the order they did
    /// </summary>
    private sealed class Survey
    {
        public readonly ST14UndergroundSheet Sheet = new();
        public readonly List<int> Changes = new();

        public void Set(int at, ST14UndergroundTile tile)
        {
            if (Sheet.Set(at, tile))
                Changes.Add(at);
        }
    }

    /// <summary>
    /// What a viewer has been sent: for which side, and how many of the changes of every sector
    /// </summary>
    private sealed class Sent
    {
        public ST14GalaxyFaction Side;
        public readonly Dictionary<int, int> Changes = new();
    }

    /// <summary>
    /// The levels with caves as they are, by sector
    /// </summary>
    private readonly Dictionary<int, Survey> _levels = new();

    /// <summary>
    /// What the troopers have seen of them, by who keeps it and by sector
    /// </summary>
    private readonly Dictionary<(NetUserId? Keeper, int Cell), Survey> _scouted = new();

    /// <summary>
    /// Where every trooper has looked around last, and how many changes the level had seen by then
    /// </summary>
    private readonly Dictionary<NetUserId, (int Cell, int Tile, int Changes)> _looks = new();

    private readonly Dictionary<ICommonSession, Sent> _sent = new();
    private readonly ST14UndergroundSight _sight = new();
    private Survey? _rock;

    /// <summary>
    /// Whose sheet a trooper draws on and reads: one for the whole Federation. What one of them has seen all of them know,
    /// until the battle is over, whatever becomes of the scout. This is the only place that says so, return
    /// <paramref name="trooper"/> and everybody sees no more than they have seen themselves
    /// </summary>
    private static NetUserId? KeeperOf(NetUserId trooper)
    {
        return null;
    }

    private void InitializeUnderground()
    {
        SubscribeLocalEvent<ST14RockGaveWayEvent>(OnRockGaveWay);
    }

    private void ClearUnderground()
    {
        _levels.Clear();
        _scouted.Clear();
        _looks.Clear();
        _sent.Clear();
    }

    /// <summary>
    /// The sector whose caves somebody is in, null anywhere else
    /// </summary>
    private int? CaveCellOf(EntityUid uid)
    {
        return Transform(uid).MapUid is { } level && _sectors.CellOf(level) is >= 0 and var cell && level == CavesOf(cell) ? cell : null;
    }

    private EntityUid? CavesOf(int cell)
    {
        return _sectors.LevelsOfCell(cell) is { } levels && levels.TryGetValue(ST14CaveSystem.Depth, out var level) ? level : null;
    }

    #region What is there

    /// <summary>
    /// The level under a sector as it is right now, read when somebody first asks. Null when the sector has none
    /// </summary>
    private Survey? LevelOf(int cell)
    {
        if (_levels.TryGetValue(cell, out var known))
            return known;

        if (CavesOf(cell) is not { } level)
            return null;

        // a sector saved before there were caves is rock from one end to the other, nobody can dig in it
        if (_tunnels.GroundOn(level) is not { } ground)
            return _rock ??= Draw((_, _) => ST14UndergroundTile.Rock);

        return _levels[cell] = Draw(ground.TileAt);
    }

    private static Survey Draw(Func<int, int, ST14UndergroundTile> tileAt)
    {
        var survey = new Survey();
        for (var y = 0; y < ST14UndergroundSheet.Size; y++)
        {
            for (var x = 0; x < ST14UndergroundSheet.Size; x++)
            {
                survey.Sheet.Set(ST14UndergroundSheet.At(x, y), tileAt(x, y));
            }
        }

        return survey;
    }

    private void OnRockGaveWay(ref ST14RockGaveWayEvent ev)
    {
        // a level nobody has asked for yet is read with the change in it
        if (_sectors.CellOf(ev.Level) is not (>= 0 and var cell) || !_levels.TryGetValue(cell, out var survey) || _tunnels.GroundOn(ev.Level) is not { } ground)
            return;

        for (var y = ev.Part.Bottom; y <= ev.Part.Top; y++)
        {
            for (var x = ev.Part.Left; x <= ev.Part.Right; x++)
            {
                if (ST14UndergroundSheet.IsInside(x, y))
                    survey.Set(ST14UndergroundSheet.At(x, y), ground.TileAt(x, y));
            }
        }
    }

    #endregion

    #region Scouting

    private void UpdateScouts()
    {
        if (_sectors.Planet == null)
            return;

        var sessions = _players.Sessions;
        for (var i = (int) (_timing.CurTick.Value % LookEvery); i < sessions.Length; i += LookEvery)
        {
            LookAround(sessions[i]);
        }
    }

    /// <summary>
    /// A trooper on their feet in a cave puts what they see on the map. There is something new to see only when they have
    /// moved, or when rock has given way: a tunnel dug where they have been before stays off it until somebody goes there
    /// </summary>
    private void LookAround(ICommonSession session)
    {
        if (session.AttachedEntity is not { } body || CaveCellOf(body) is not { } cell || !_mobState.IsAlive(body) ||
            SideOf(session) != ST14GalaxyFaction.Federation || LevelOf(cell) is not { } level)
        {
            return;
        }

        var at = _transform.GetWorldPosition(body);
        var (x, y) = ((int) MathF.Floor(at.X), (int) MathF.Floor(at.Y));
        var look = (cell, ST14UndergroundSheet.At(x, y), level.Changes.Count);
        if (_looks.TryGetValue(session.UserId, out var last) && last == look)
            return;

        _looks[session.UserId] = look;
        var sheet = _scouted.GetOrNew((KeeperOf(session.UserId), cell));
        _sight.Look(level.Sheet, x, y);
        foreach (var seen in _sight.Seen)
        {
            sheet.Set(seen, level.Sheet[seen]);
        }
    }

    #endregion

    #region Sending

    private void UpdateUnderground()
    {
        var turn = _timing.CurTick.Value % SendEvery;
        var place = 0;
        foreach (var session in _open)
        {
            if (place++ % SendEvery == turn && session.Status == SessionStatus.InGame && session.AttachedEntity is { } body && CaveCellOf(body) is { } here)
                SendUnderground(session, here);
        }
    }

    /// <summary>
    /// Sends a player in the caves what their side has learned since the last time. A sector they know nothing of yet goes
    /// out whole, one at a time and the one they are in first
    /// </summary>
    private void SendUnderground(ICommonSession session, int here)
    {
        var side = ViewedSide(session);
        var sent = _sent.GetOrNew(session);
        if (sent.Side != side)
        {
            sent.Side = side;
            sent.Changes.Clear();
        }

        var whole = false;
        foreach (var cell in _sectors.LoadedMaps.Keys.OrderBy(c => c != here))
        {
            var anew = !sent.Changes.TryGetValue(cell, out var before);
            if (anew && whole)
                continue;

            var survey = side == ST14GalaxyFaction.Arachnid ? LevelOf(cell) : _scouted.GetValueOrDefault((KeeperOf(session.UserId), cell));
            var changes = survey?.Changes.Count ?? 0;
            if (!anew && before == changes)
                continue;

            var runs = survey == null ? []
                : anew ? survey.Sheet.Pack()
                : survey.Sheet.Pack(survey.Changes.GetRange(before, changes - before));
            var caves = anew && side == ST14GalaxyFaction.Arachnid && CavesOf(cell) is { } level ? _tunnels.CavesOn(level) : [];

            whole |= anew;
            sent.Changes[cell] = changes;
            RaiseNetworkEvent(new ST14UndergroundMapEvent(_ticker.RoundId, cell, anew, runs, caves), session);
        }
    }

    /// <summary>
    /// The tunnels the hive is digging right now in all the sectors
    /// </summary>
    private ST14UndergroundDig[] Digs()
    {
        var digs = new List<ST14UndergroundDig>();
        foreach (var cell in _sectors.LoadedMaps.Keys)
        {
            if (CavesOf(cell) is { } level && _tunnels.UnfinishedOn(level) is { } way)
                digs.Add(new ST14UndergroundDig(cell, way));
        }

        return digs.ToArray();
    }

    /// <summary>
    /// The queens in the caves of all the sectors. A dead one stays lying where she was, she is not among them
    /// </summary>
    private ST14UndergroundQueen[] Queens()
    {
        var queens = new List<ST14UndergroundQueen>();
        var query = EntityQueryEnumerator<ST14HiveQueenComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (!_mobState.IsDead(uid) && Place(xform) is { Below: true } place)
                queens.Add(new ST14UndergroundQueen(place.Cell, place.Position));
        }

        return queens.ToArray();
    }

    #endregion
}
