using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;

/// <summary>What <see cref="ReadinessChecks"/> looks at, read as it is now and stored nowhere (S11 D10). Takes no lock: a command holds the contest's row.</summary>
public sealed class ContestReadiness(
    MatchOperationsDbContext context,
    ICompetitionStructure structures,
    IVenueDirectory venues,
    OfficialChecks officials,
    LineupTeam team,
    TimeProvider timeProvider)
{
    /// <summary>Every check of a contest that is still to start, its approved lineups judged again; null for any other.</summary>
    public async Task<ContestReadinessResponse?> OfAsync(Contest contest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        return contest.CanStart
            ? ContestReadinessResponse.Of((await JudgeAsync([contest], recheckLineups: true, rules: null, cancellationToken))[contest.Id])
            : null;
    }

    /// <summary>
    /// As <see cref="OfAsync"/>, for a contest that starts now, judged by the <paramref name="rules"/> its start fixes: an amendment
    /// stored meanwhile can't come between the two.
    /// </summary>
    public async Task<ContestReadinessResponse> AtStartAsync(Contest contest, EditionRulesView rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(rules);
        return ContestReadinessResponse.Of((await JudgeAsync([contest], recheckLineups: true, rules, cancellationToken))[contest.Id]);
    }

    /// <summary>
    /// The checks that fail for each contest that is still to start, for the match board. An approved lineup counts as it is:
    /// judging its players again would take reads for each team. The number of queries doesn't grow with the contests.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ContestCheck>>> FailingAsync(
        IReadOnlyCollection<Contest> contests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contests);
        return (await JudgeAsync([.. contests.Where(c => c.CanStart)], recheckLineups: false, rules: null, cancellationToken)).ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<ContestCheck>)[.. pair.Value.Where(c => c.Status == ContestCheckStatus.Failed).Select(c => c.Check)]);
    }

    private async Task<Dictionary<Guid, IReadOnlyList<ContestCheckResponse>>> JudgeAsync(
        List<Contest> contests, bool recheckLineups, EditionRulesView? rules, CancellationToken cancellationToken)
    {
        if (contests.Count == 0)
        {
            return [];
        }

        var ids = contests.Select(c => c.Id).ToList();
        var editions = (await structures.GetOutlinesAsync([.. contests.Select(c => c.EditionId).Distinct()], cancellationToken))
            .ToDictionary(e => e.EditionId);
        var participants = (await context.Set<ContestParticipant>().AsNoTracking()
            .Where(p => ids.Contains(p.ContestId)).ToListAsync(cancellationToken)).ToLookup(p => p.ContestId);
        var saved = context.Set<ContestLineup>().AsNoTracking().Where(l => ids.Contains(l.ContestId));
        var lineups = (await (recheckLineups ? saved.Include(l => l.Players).Include(l => l.Staff).AsSplitQuery() : saved)
            .ToListAsync(cancellationToken)).ToDictionary(l => (l.ContestId, l.Side));
        var counts = await officials.CountsAsync(ids, cancellationToken);
        var venueIds = contests.Select(c => c.VenueId).OfType<Guid>().Distinct().ToList();
        var places = venueIds.Count == 0
            ? []
            : (await venues.GetSummariesAsync(venueIds, cancellationToken)).ToDictionary(v => v.Id, v => v.Status);
        var overrides = (await context.Set<ContestReadinessOverride>().AsNoTracking()
            .Where(o => ids.Contains(o.ContestId)).ToListAsync(cancellationToken)).ToLookup(o => (o.ContestId, o.ScheduleVersion));

        var now = timeProvider.GetUtcNow();
        var judged = new Dictionary<Guid, IReadOnlyList<ContestCheckResponse>>();
        foreach (var contest in contests)
        {
            var edition = editions[contest.EditionId];
            IReadOnlyList<EditionRulesView> versions = rules is null ? edition.RulesVersions : [rules];
            var entrants = edition.Entrants.Select(e => e.RegistrationId).ToHashSet();
            var sides = new List<ReadinessSide>();
            foreach (var side in participants[contest.Id].OrderBy(p => p.Side))
            {
                var lineup = lineups.GetValueOrDefault((contest.Id, side.Side));
                IReadOnlyList<LineupProblem> problems = recheckLineups && lineup is { Status: LineupStatus.Approved }
                    ? (await team.CheckAsync(contest, lineup, versions, cancellationToken)).Problems
                    : [];
                sides.Add(new ReadinessSide(
                    side.Side, side.TeamId is not null, side.RegistrationId is { } entrant && entrants.Contains(entrant), lineup?.Status, problems));
            }

            judged.Add(contest.Id, ReadinessChecks.Judge(new ReadinessFacts(
                edition.Status,
                ContestRulesVersion.For(versions, contest, now).Snapshot.Values.Operations,
                sides,
                counts.GetValueOrDefault(contest.Id) ?? new Dictionary<string, int>(),
                contest.VenueId is { } venue ? places[venue] : null,
                overrides[(contest.Id, contest.ScheduleVersion!.Value)].ToDictionary(o => o.Check))));
        }

        return judged;
    }
}
