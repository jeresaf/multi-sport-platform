using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary>
/// What stands against people officiating a contest (S11 D5), the same for the search and the assignment: another contest at
/// that time, which refuses, and what a manager confirms. The number of queries doesn't grow with the people, except one
/// permission check for each other contest.
/// </summary>
public sealed class OfficialChecks(
    MatchOperationsDbContext context,
    ISportDefinitions definitions,
    ITeamMembers members,
    ITeamDirectory teams,
    FixtureReader reader,
    IAuthorizationEvaluator authorization,
    ITenantAccess tenantAccess,
    ITenantContext tenantContext,
    ICurrentActor actor,
    TimeProvider timeProvider)
{
    private Guid TenantId => tenantContext.TenantId ?? throw new InvalidOperationException("Officials are checked under a tenant.");

    /// <summary>The official role <paramref name="code"/> of the definition the contest's rules pin, or null.</summary>
    public async Task<OfficialRoleDefinition?> FindRoleAsync(
        IReadOnlyList<EditionRulesView> rules, Contest contest, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        var sport = ContestRulesVersion.At(rules, contest.StartsAt).Snapshot.Sport;
        var definition = await definitions.GetAsync(sport.Variant, sport.Version, cancellationToken)
            ?? throw new InvalidOperationException($"Frozen rules pin the unknown definition {sport.Variant} v{sport.Version}.");
        return definition.OfficialRoles.SingleOrDefault(r => r.Code == code);
    }

    /// <summary>
    /// For each person at another contest between this one's start and planned end, touching ones apart, the earliest of them. The
    /// caller may hold a role at this contest alone, so the other is named only when they may read it. A contest without a time
    /// overlaps none.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, OfficialConflictResponse>> ConflictsAsync(
        Contest contest, IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        if (contest is not { StartsAt: { } start, PlannedEndAt: { } end } || personIds.Count == 0)
        {
            return new Dictionary<Guid, OfficialConflictResponse>();
        }

        var overlapping = await context.Set<ContestOfficial>().AsNoTracking()
            .Where(o => personIds.Contains(o.PersonId) && o.Status == OfficialAssignmentStatus.Assigned && o.ContestId != contest.Id)
            .Join(
                context.Set<Contest>().Where(c => c.StartsAt < end && c.PlannedEndAt > start
                    && c.Status != ContestStatus.Postponed && c.Status != ContestStatus.Cancelled && c.Status != ContestStatus.Abandoned),
                o => o.ContestId,
                c => c.Id,
                (o, c) => new { o.PersonId, Contest = c })
            .ToListAsync(cancellationToken);
        var earliest = overlapping
            .GroupBy(o => o.PersonId)
            .ToDictionary(g => g.Key, g => g.Select(o => o.Contest).OrderBy(c => c.StartsAt).ThenBy(c => c.Id).First());

        var readable = new List<Guid>();
        foreach (var other in earliest.Values.Select(c => c.Id).Distinct())
        {
            var allowed = await authorization.AuthorizeAsync(
                new AuthorizationRequest(MatchOperationsActions.ContestRead, actor, TenantId, new ScopeRef(AssignmentScope.Contest, other)),
                cancellationToken);
            if (allowed.IsSuccess)
            {
                readable.Add(other);
            }
        }

        var named = await reader.ReadOthersAsync(readable, cancellationToken);
        return earliest.ToDictionary(
            pair => pair.Key,
            pair => new OfficialConflictResponse(FixtureReader.ScheduleOf(pair.Value)!, named.GetValueOrDefault(pair.Value.Id)));
    }

    /// <summary>
    /// What a manager confirms of each person, by the last day of their licence, on the contest's day: a licence that has expired,
    /// and each of the two teams they play or work for, suspended members included. A contest without a day (postponed) is judged
    /// on the tenant's today. A side that is still a slot has no team. People with nothing to confirm are left out.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<OfficialReviewResponse>>> ReviewsAsync(
        Contest contest, IReadOnlyDictionary<Guid, DateOnly?> licences, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(licences);
        if (licences.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<OfficialReviewResponse>>();
        }

        var day = contest.LocalDate ?? await tenantAccess.GetDayAsync(TenantId, timeProvider.GetUtcNow(), cancellationToken);
        var participants = await context.Set<Contest>().AsNoTracking()
            .Where(c => c.Id == contest.Id)
            .SelectMany(c => c.Participants)
            .Where(p => p.TeamId != null)
            .Select(p => new { p.Side, TeamId = p.TeamId!.Value })
            .ToListAsync(cancellationToken);

        // Home first: the column holds the side's code, which would sort away before it.
        var sides = participants.OrderBy(p => p.Side).Select(p => p.TeamId).ToList();
        var names = (await teams.GetSummariesAsync(sides, day, cancellationToken)).ToDictionary(t => t.Id);
        var tied = new List<(HashSet<Guid> People, FixtureTeamResponse Team)>();
        foreach (var team in sides)
        {
            var people = (await members.GetPlayersAsync(team, day, cancellationToken)).Select(p => p.PersonId)
                .Concat((await members.GetStaffAsync(team, day, cancellationToken)).Select(s => s.PersonId));
            tied.Add(([.. people], FixtureReader.ToResponse(names[team])));
        }

        return licences
            .Select(l => (Person: l.Key, Found: (IReadOnlyList<OfficialReviewResponse>)
            [
                .. l.Value < day ? [new OfficialReviewResponse(OfficialReviewCode.LicenceExpired, null)] : Array.Empty<OfficialReviewResponse>(),
                .. tied.Where(t => t.People.Contains(l.Key)).Select(t => new OfficialReviewResponse(OfficialReviewCode.TeamInvolved, t.Team)),
            ]))
            .Where(r => r.Found.Count > 0)
            .ToDictionary(r => r.Person, r => r.Found);
    }
}
