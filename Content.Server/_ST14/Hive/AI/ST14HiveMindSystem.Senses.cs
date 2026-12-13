using System.Linq;
using System.Numerics;
using Content.Server._ST14.Sectors;
using Content.Shared._ST14.Hive.AI;
using Content.Shared._ST14.Hive.Components;
using Content.Shared._ST14.MainHub;
using Content.Shared._ST14.Sectors;
using Content.Shared._ST14.ST14Resources.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles.Jobs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;
using Robust.Shared.Physics.Components;

namespace Content.Server._ST14.Hive.AI;

/// <summary>
/// The senses of the hive. It knows only what its bugs see, feel through the ground or remember, and with a brain bug a
/// little more. Out of that come the influence maps
/// </summary>
public sealed partial class ST14HiveMindSystem
{
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private ST14SubsectorSystem _subsectors = default!;

    /// <summary>
    /// The same squad stirs the swarm again only after this
    /// </summary>
    private static readonly TimeSpan SquadRepeat = TimeSpan.FromSeconds(25);

    private TimeSpan _nextRumours;

    private readonly List<(EntityUid Uid, ST14HiveArea Area, Vector2 Position)> _troopers = new();

    #region Troopers

    private void LookAround(TimeSpan now)
    {
        var senses = Mind.Senses;
        _troopers.Clear();

        var query = EntityQueryEnumerator<HumanoidProfileComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var state, out _))
        {
            if (_mobState.IsDead(uid, state) || _rules.IsHive(uid) || HasComp<ST14HiveGrabbedComponent>(uid) ||
                _container.IsEntityOrParentInContainer(uid) || !TryLocate(uid, out var area, out var position))
                continue;

            _troopers.Add((uid, area, position));
        }

        foreach (var contact in Blackboard.Contacts.Values)
        {
            contact.Visible = false;
        }

        foreach (var (uid, area, position) in _troopers)
        {
            if (!Notices(uid, area, position))
                continue;

            if (!Blackboard.Contacts.TryGetValue(uid, out var contact))
            {
                contact = new ST14HiveContact(uid, area) { Medic = IsMedic(uid) };
                Blackboard.Contacts[uid] = contact;
            }

            contact.Area = area;
            contact.Position = position;
            contact.LastSeen = now;
            contact.Visible = true;
            contact.Down = _mobState.IsIncapacitated(uid);
            contact.Health = HealthLeft(uid);
            contact.Armed = _hands.TryGetActiveItem(uid, out var held) && HasComp<GunComponent>(held);
        }

        foreach (var (uid, contact) in Blackboard.Contacts.ToList())
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid) || now - contact.LastSeen > senses.ContactMemory)
                Blackboard.Contacts.Remove(uid);
        }

        foreach (var contact in Blackboard.Contacts.Values)
        {
            contact.Lone = !Blackboard.Contacts.Values.Any(other => other != contact && !other.Down && other.Area == contact.Area &&
                (other.Position - contact.Position).LengthSquared() < Mind.Micro.LoneRange * Mind.Micro.LoneRange);
        }

        AnnounceSquads(now);

        if (now < _nextRumours)
            return;

        _nextRumours = now + senses.RumourInterval;
        HearRumours(now);
    }

    /// <summary>
    /// Whether any bug of the area sees the trooper or feels it walk
    /// </summary>
    private bool Notices(EntityUid trooper, ST14HiveArea area, Vector2 position)
    {
        var senses = Mind.Senses;
        var sight = senses.SightRange * senses.SightRange;
        var vibration = senses.VibrationRange * senses.VibrationRange;
        var nav = _nav.GetNav(area.Grid);
        bool? moves = null;

        foreach (var (_, bug) in area.Bugs)
        {
            var distance = (bug.Position - position).LengthSquared();
            if (distance > sight)
                continue;

            if (nav == null || nav.Sees(bug.Position, position))
                return true;

            if (distance > vibration)
                continue;

            moves ??= TryComp<PhysicsComponent>(trooper, out var body) &&
                      body.LinearVelocity.LengthSquared() > senses.VibrationSpeed * senses.VibrationSpeed;
            if (moves.Value)
                return true;
        }

        foreach (var (_, queen) in area.Queens)
        {
            if ((queen - position).LengthSquared() <= sight && (nav == null || nav.Sees(queen, position)))
                return true;
        }

        return false;
    }

    private bool IsMedic(EntityUid uid)
    {
        return _minds.TryGetMind(uid, out var mind, out _) && _jobs.MindTryGetJobId(mind, out var job) && job != null &&
               Mind.Senses.MedicJobs.Contains(job.Value);
    }

    /// <summary>
    /// Troopers standing together, the biggest squad first
    /// </summary>
    private static List<ST14HiveSquad> Squads(List<ST14HiveContact> contacts, float range)
    {
        var squads = new List<ST14HiveSquad>();
        var left = new List<ST14HiveContact>(contacts);
        while (left.Count > 0)
        {
            var members = new List<ST14HiveContact> { left[^1] };
            left.RemoveAt(left.Count - 1);
            for (var i = 0; i < members.Count; i++)
            {
                for (var j = left.Count - 1; j >= 0; j--)
                {
                    if (left[j].Area != members[i].Area || (left[j].Position - members[i].Position).LengthSquared() > range * range)
                        continue;

                    members.Add(left[j]);
                    left.RemoveAt(j);
                }
            }

            var middle = members.Aggregate(Vector2.Zero, (sum, c) => sum + c.Position) / members.Count;
            squads.Add(new ST14HiveSquad(members[0].Area, middle, members));
        }

        squads.Sort((a, b) => b.Members.Count.CompareTo(a.Members.Count));
        return squads;
    }

    /// <summary>
    /// The squads the hive knows of, the biggest first
    /// </summary>
    public List<ST14HiveSquad> KnownSquads()
    {
        return Squads(Blackboard.Contacts.Values.ToList(), Mind.Senses.SquadRange);
    }

    private void AnnounceSquads(TimeSpan now)
    {
        var visible = Blackboard.Contacts.Values.Where(c => c is { Visible: true, Down: false }).ToList();
        foreach (var squad in Squads(visible, Mind.Senses.SquadRange))
        {
            if (squad.Members.Count < Mind.Senses.SquadSize)
                break;

            // somebody who joined a squad already known does not make it a new one
            if (squad.Members.Count(c => now - c.Announced > SquadRepeat) * 2 < squad.Members.Count)
                continue;

            foreach (var contact in squad.Members)
            {
                contact.Announced = now;
            }

            var ev = new ST14MarineSquadSpottedEvent(squad.Area, squad.Position, squad.Members.Count);
            RaiseLocalEvent(ref ev);
        }
    }

    /// <summary>
    /// The brain bug senses where many minds are together, the place comes through blurred
    /// </summary>
    private void HearRumours(TimeSpan now)
    {
        Blackboard.Rumours.RemoveAll(r => r.Until < now);
        if (!Mind.Senses.RumoursAlways && !BrainAlive())
            return;

        var all = _troopers.Select(t => new ST14HiveContact(t.Uid, t.Area) { Position = t.Position }).ToList();
        Blackboard.Rumours.Clear();
        foreach (var squad in Squads(all, Mind.Senses.SquadRange * 1.5f))
        {
            if (squad.Members.Count < Mind.Senses.RumourSquad)
                break;

            var blur = _random.NextAngle().ToVec() * _random.NextFloat() * Mind.Senses.RumourError;
            Blackboard.Rumours.Add(new ST14HiveRumour(squad.Area, squad.Position + blur, squad.Members.Count,
                now + Mind.Senses.RumourInterval * 1.5f));
        }
    }

    private bool BrainAlive()
    {
        var brains = EntityQueryEnumerator<ST14BrainBugComponent>();
        while (brains.MoveNext(out var uid, out _))
        {
            if (!_mobState.IsDead(uid))
                return true;
        }

        return false;
    }

    #endregion

    #region Buildings and points

    /// <summary>
    /// Once a second: buildings, resource points, rumours
    /// </summary>
    private void UpdateKnowledge(TimeSpan now)
    {
        RefreshAreas();

        foreach (var (uid, _) in Blackboard.Structures.ToList())
        {
            if (TerminatingOrDeleted(uid))
                Blackboard.Structures.Remove(uid);
        }

        foreach (var data in Mind.Structures)
        {
            if (!Factory.TryGetRegistration(data.Component, out var registration))
                continue;

            foreach (var (uid, _) in EntityManager.GetAllComponents(registration.Type))
            {
                if (Blackboard.Structures.TryGetValue(uid, out var known) && data.Kind != ST14HiveStructureKind.Vehicle)
                    continue;

                if (!Whitelisted(data, uid) || IsOwn(uid) || !TryLocate(uid, out var area, out var position) ||
                    !SeenByBugs(area, position))
                    continue;

                if (known == null)
                    Blackboard.Structures[uid] = known = new ST14HiveKnownStructure(uid, area, data);

                known.Area = area;
                known.Position = position;
            }
        }

        UpdatePoints(now);
    }

    private bool Whitelisted(ST14HiveStructureData data, EntityUid uid)
    {
        return data.Whitelist == null || _whitelist.IsWhitelistPass(data.Whitelist, uid);
    }

    /// <summary>
    /// A nest counts as a holder of a point like a drill does, but it is the hive's own
    /// </summary>
    private bool IsOwn(EntityUid uid)
    {
        return _rules.IsHive(uid) || TryComp<ST14ResourcePointHolderComponent>(uid, out var holder) && holder.Side == ST14GalaxyFaction.Arachnid;
    }

    private bool SeenByBugs(ST14HiveArea area, Vector2 position)
    {
        var range = Mind.Senses.SightRange * Mind.Senses.SightRange;
        var nav = _nav.GetNav(area.Grid);
        foreach (var (_, bug) in area.Bugs)
        {
            if ((bug.Position - position).LengthSquared() <= range && (nav == null || nav.Sees(bug.Position, position)))
                return true;
        }

        return false;
    }

    private void UpdatePoints(TimeSpan now)
    {
        Blackboard.Points.RemoveAll(p => TerminatingOrDeleted(p.Field) || !_areas.ContainsValue(p.Area));

        var fields = EntityQueryEnumerator<ST14ResourceFieldComponent, TransformComponent>();
        while (fields.MoveNext(out var uid, out _, out var xform))
        {
            var point = Blackboard.Points.Find(p => p.Field == uid);
            if (point == null)
            {
                if (!TryLocate(uid, out var area, out var position))
                    continue;

                point = new ST14HiveKnownPoint(uid, area, position);
                Blackboard.Points.Add(point);
            }

            // a nest is a part of the hive, it knows when one is gone; what the troopers do has to be seen
            if (point.Holder != ST14GalaxyFaction.Arachnid && point.LastSeen > TimeSpan.Zero && !SeenByBugs(point.Area, point.Position))
                continue;

            point.Holder = _subsectors.HolderAt(xform.Coordinates);
            point.LastSeen = now;
        }

        var nests = 0;
        var holders = EntityQueryEnumerator<ST14ResourcePointHolderComponent>();
        while (holders.MoveNext(out _, out var holder))
        {
            if (holder.Side == ST14GalaxyFaction.Arachnid)
                nests++;
        }

        Blackboard.Nests = nests;
    }

    #endregion

    #region Influence

    private void UpdateInfluence(TimeSpan now)
    {
        var senses = Mind.Senses;
        foreach (var area in _areas.Values)
        {
            if (_nav.GetNav(area.Grid) is not { } nav)
            {
                area.Influence = null;
                continue;
            }

            if (area.Influence is not { } map || map.Cell != senses.CellSize || map.Origin != nav.Origin || map.Width != nav.Width / map.Cell + 1)
                area.Influence = map = new ST14HiveInfluence(nav, senses.CellSize);
            else
                map.Clear();

            foreach (var contact in Blackboard.Contacts.Values)
            {
                if (contact.Area != area || contact.Down)
                    continue;

                // the longer nobody has seen the trooper the less its gun counts
                var fresh = 1f - 0.7f * (float) Math.Clamp((now - contact.LastSeen) / senses.ContactMemory, 0, 1);
                var power = senses.TrooperFirepower * fresh * (contact.Armed ? 1f : 0.5f);
                map.Stamp(map.Firepower, contact.Position, power, senses.FirepowerRange);
                map.Stamp(map.Control, contact.Position, -fresh, senses.FirepowerRange);
            }

            foreach (var structure in Blackboard.Structures.Values)
            {
                if (structure.Area == area && structure.Data.Firepower > 0f)
                    map.Stamp(map.Firepower, structure.Position, structure.Data.Firepower, structure.Data.Range);
            }

            foreach (var (_, bug) in area.Bugs)
            {
                map.Stamp(map.Control, bug.Position, bug.Caste?.Power ?? 0.2f, senses.CellSize * 2f);
            }

            foreach (var point in Blackboard.Points)
            {
                if (point.Area == area && point.Holder != ST14GalaxyFaction.Arachnid)
                    map.Stamp(map.Resource, point.Position, 1f, senses.FirepowerRange);
            }

            Weigh(map);
        }
    }

    /// <summary>
    /// A cell is a weak spot when the guns next to it are many and on it few
    /// </summary>
    private static void Weigh(ST14HiveInfluence map)
    {
        const int reach = 2;
        for (var y = 0; y < map.Height; y++)
        {
            for (var x = 0; x < map.Width; x++)
            {
                var strongest = 0f;
                for (var dy = -reach; dy <= reach; dy++)
                {
                    for (var dx = -reach; dx <= reach; dx++)
                    {
                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx >= 0 && ny >= 0 && nx < map.Width && ny < map.Height)
                            strongest = MathF.Max(strongest, map.Firepower[ny * map.Width + nx]);
                    }
                }

                var index = y * map.Width + x;
                map.Weakness[index] = strongest <= 0f ? 0f : 1f - map.Firepower[index] / strongest;
            }
        }
    }

    /// <summary>
    /// Known guns over a place
    /// </summary>
    public float FirepowerAt(ST14HiveArea area, Vector2 position)
    {
        return area.Influence is { } map ? map.At(map.Firepower, position) : 0f;
    }

    /// <summary>
    /// The side of the target that is covered the thinnest: from where to strike at it, and how much thinner it is than
    /// the rest, 0 to 1
    /// </summary>
    public (Vector2 From, float Breach) FindBreach(ST14HiveArea area, Vector2 target, float distance)
    {
        const int sides = 16;
        var nav = _nav.GetNav(area.Grid);
        var best = target;
        var least = float.MaxValue;
        var sum = 0f;
        var count = 0;
        for (var i = 0; i < sides; i++)
        {
            var direction = new Angle(MathF.Tau * i / sides).ToVec();
            var spot = target + direction * distance;
            if (nav != null)
            {
                var node = nav.NearestFree(spot, 4, true);
                if (node < 0)
                    continue;

                spot = nav.PositionOf(node);
            }

            // the guns all the way from there to the target
            var fire = 0f;
            for (var step = 0; step < 4; step++)
            {
                fire += FirepowerAt(area, Vector2.Lerp(spot, target, step / 4f));
            }

            sum += fire;
            count++;
            if (fire >= least)
                continue;

            least = fire;
            best = spot;
        }

        if (count == 0)
            return (target, 0f);

        var average = sum / count;
        return (best, average <= 0.01f ? 1f : Math.Clamp(1f - least / average, 0f, 1f));
    }

    #endregion

    #region Being hurt

    private void OnBugDamaged(Entity<ST14HiveBugMindComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || !Enabled)
            return;

        ent.Comp.LastHurt = _timing.CurTime;
        if (args.Origin is { } origin && !_rules.IsHive(origin))
            ent.Comp.Attacker = origin;

        // whoever the brain bug thinks for has to hear it being hurt
        if (HasComp<ST14BrainBugComponent>(ent))
            ReportDamage(ent, args);
    }

    private void OnQueenDamaged(Entity<ST14HiveQueenComponent> ent, ref DamageChangedEvent args)
    {
        ReportDamage(ent, args);
    }

    private void OnNestDamaged(Entity<ST14ResourcePointHolderComponent> ent, ref DamageChangedEvent args)
    {
        if (ent.Comp.Side == ST14GalaxyFaction.Arachnid)
            ReportDamage(ent, args);
    }

    private void ReportDamage(EntityUid uid, DamageChangedEvent args)
    {
        if (!Enabled || !args.DamageIncreased || args.DamageDelta is not { } delta || !TryLocate(uid, out var area, out var position))
            return;

        var ev = new ST14HiveDamagedEvent(uid, area, position, delta.GetTotal().Float());
        RaiseLocalEvent(ref ev);
    }

    #endregion
}
