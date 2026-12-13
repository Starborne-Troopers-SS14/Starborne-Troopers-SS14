using Content.Server.GameTicking.Events;
using Content.Server.Station.Events;
using Content.Shared._ST14.MainHub;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._ST14.MainHub;

/// <summary>
/// Every player fights for the Federation: the hive is led by the server (ST14HiveMindSystem), and its jobs are closed on
/// every way into the round. The jobs stay as prototypes, the maps have their spawn points
/// </summary>
public sealed partial class ST14GalaxyWarSystem
{
    private void InitializeSides()
    {
        SubscribeLocalEvent<StationJobsGetCandidatesEvent>(OnJobCandidates);
        SubscribeLocalEvent<GetDisallowedJobsEvent>(OnDisallowedJobs);
        SubscribeLocalEvent<IsRoleAllowedEvent>(OnRoleAllowed);
    }

    private bool IsBugJob(ProtoId<JobPrototype> job)
    {
        return ST14CharacterSide.IsBugJob(_protoMan, job);
    }

    private void OnJobCandidates(ref StationJobsGetCandidatesEvent ev)
    {
        for (var i = ev.Jobs.Count - 1; i >= 0; i--)
        {
            if (IsBugJob(ev.Jobs[i]))
                ev.Jobs.RemoveAt(i);
        }
    }

    private void OnDisallowedJobs(ref GetDisallowedJobsEvent ev)
    {
        if (_protoMan.TryIndex(ST14GalaxyWarRules.BugTheme, out var bugs))
            ev.Jobs.UnionWith(bugs.Jobs);
    }

    private void OnRoleAllowed(ref IsRoleAllowedEvent ev)
    {
        if (ev.Jobs is not { } jobs)
            return;

        foreach (var job in jobs)
        {
            if (IsBugJob(job))
                ev.Cancelled = true;
        }
    }
}
