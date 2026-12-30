using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary>
/// What stands against people officiating a contest (S11 D5), the same for the search, the assignment and the flags of those
/// assigned: another contest at that time, which refuses, and what a manager confirms. The number of queries doesn't grow with
/// the people, except one permission check for each other contest.
/// </summary>
public sealed class OfficialChecks(
    MatchOperationsDbContext context,
    ISportDefinitions definitions,
    IPeopleDirectory people,
    ITeamMembers members,
    ITeamDirectory teams,
    FixtureReader reader,
    IAuthorizationEvaluator authorization,
    ITenantAccess tenantAccess,
    ITenantContext tenantContext,
    ICurrentActor actor,
    TimeProvider timeProvider)
{
    // A contest in one of these takes nobody's time: it is off, or it has ended, before its planned end as may be.
    private static readonly ContestStatus[] _off =
        [ContestStatus.Postponed, ContestStatus.Cancelled, ContestStatus.Abandoned, ContestStatus.Ended, ContestStatus.Closed];

    private Guid TenantId => tenantContext.TenantId ?? throw new InvalidOperationException("Officials are checked under a tenant.");

    /// <summary>The official role <paramref name="code"/> of the definition the contest's rules pin, or null.</summary>
    public async Task<OfficialRoleDefinition?> FindRoleAsync(
        IReadOnlyList<EditionRulesView> rules, Contest contest, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        var definition = await ContestRulesVersion.DefinitionAsync(definitions, rules, contest, timeProvider.GetUtcNow(), cancellationToken);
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
                context.Set<Contest>().Where(c => c.StartsAt < end && c.PlannedEndAt > start && !_off.Contains(c.Status)),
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

        var day = contest.LocalDate ?? await TodayAsync(cancellationToken);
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
            var theirs = (await members.GetPlayersAsync(team, day, cancellationToken)).Select(p => p.PersonId)
                .Concat((await members.GetStaffAsync(team, day, cancellationToken)).Select(s => s.PersonId));
            tied.Add(([.. theirs], FixtureReader.ToResponse(names[team])));
        }

        return licences
            .Select(l => (Person: l.Key, Found: (IReadOnlyList<OfficialReviewResponse>)
            [
                .. HasExpired(l.Value, day) ? [new OfficialReviewResponse(OfficialReviewCode.LicenceExpired, null)] : Array.Empty<OfficialReviewResponse>(),
                .. tied.Where(t => t.People.Contains(l.Key)).Select(t => new OfficialReviewResponse(OfficialReviewCode.TeamInvolved, t.Team)),
            ]))
            .Where(r => r.Found.Count > 0)
            .ToDictionary(r => r.Person, r => r.Found);
    }

    /// <summary>
    /// The flags of a contest's assigned officials, by person, by the licence they have now (<see cref="CurrentLicencesAsync"/>).
    /// None once the contest is over or off.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<OfficialFlagResponse>>> FlagsAsync(
        Contest contest, IReadOnlyCollection<ContestOfficial> assigned, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(assigned);
        if (!contest.CanChangeOfficials || assigned.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<OfficialFlagResponse>>();
        }

        var conflicts = await ConflictsAsync(contest, [.. assigned.Select(o => o.PersonId)], cancellationToken);
        var licences = await CurrentLicencesAsync(contest.Variant, [.. assigned.Select(LicenceHeld.Of)], cancellationToken);
        var reviews = await ReviewsAsync(contest, assigned.ToDictionary(o => o.PersonId, o => licences[LicenceHeld.Of(o)]), cancellationToken);
        return assigned.ToDictionary(
            o => o.PersonId,
            o => (IReadOnlyList<OfficialFlagResponse>)
            [
                .. conflicts.TryGetValue(o.PersonId, out var conflict)
                    ? [new OfficialFlagResponse(OfficialFlagCode.Conflict, conflict, null)]
                    : Array.Empty<OfficialFlagResponse>(),
                .. (reviews.GetValueOrDefault(o.PersonId) ?? []).Select(r => new OfficialFlagResponse(
                    r.Code == OfficialReviewCode.LicenceExpired ? OfficialFlagCode.LicenceExpired : OfficialFlagCode.TeamInvolved, null, r.Team)),
            ]);
    }

    /// <summary>
    /// Which kinds of flag each contest's officials have, for the match board: clashes and expired licences. Ties to a team are
    /// left out, since each team's members would be read apart. The number of queries grows with the sports, not the contests.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<OfficialFlagCode>>> FlagCodesAsync(
        IReadOnlyCollection<Contest> contests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contests);
        var open = contests.Where(c => c.CanChangeOfficials).ToDictionary(c => c.Id);
        var ids = open.Keys.ToList();
        var assigned = ids.Count == 0
            ? []
            : await context.Set<ContestOfficial>().AsNoTracking()
                .Where(o => ids.Contains(o.ContestId) && o.Status == OfficialAssignmentStatus.Assigned)
                .Select(o => new { o.ContestId, Held = new LicenceHeld(o.PersonId, o.Role, o.LicenceValidUntil) })
                .ToListAsync(cancellationToken);
        if (assigned.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<OfficialFlagCode>>();
        }

        var clashing = (await ClashingAsync(ids, cancellationToken)).Select(c => c.ContestId).ToHashSet();

        var today = open.Values.Any(c => c.LocalDate is null) ? await TodayAsync(cancellationToken) : default;
        var expired = new HashSet<Guid>();
        foreach (var sport in assigned.GroupBy(o => open[o.ContestId].Variant))
        {
            var licences = await CurrentLicencesAsync(sport.Key, [.. sport.Select(o => o.Held).Distinct()], cancellationToken);
            expired.UnionWith(sport
                .Where(o => HasExpired(licences[o.Held], open[o.ContestId].LocalDate ?? today))
                .Select(o => o.ContestId));
        }

        return ids.Where(id => clashing.Contains(id) || expired.Contains(id)).ToDictionary(
            id => id,
            id => (IReadOnlyList<OfficialFlagCode>)
            [
                .. clashing.Contains(id) ? [OfficialFlagCode.Conflict] : Array.Empty<OfficialFlagCode>(),
                .. expired.Contains(id) ? [OfficialFlagCode.LicenceExpired] : Array.Empty<OfficialFlagCode>(),
            ]);
    }

    /// <summary>
    /// How many officials each contest has in each role, by role code, without those who are at another contest at that time (S11
    /// D10). Contests without any are left out.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, int>>> CountsAsync(
        IReadOnlyCollection<Guid> contestIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contestIds);
        var assigned = await context.Set<ContestOfficial>().AsNoTracking()
            .Where(o => contestIds.Contains(o.ContestId) && o.Status == OfficialAssignmentStatus.Assigned)
            .Select(o => new { o.ContestId, o.PersonId, o.Role })
            .ToListAsync(cancellationToken);
        var clashing = await ClashingAsync(contestIds, cancellationToken);
        return assigned.Where(o => !clashing.Contains((o.ContestId, o.PersonId)))
            .GroupBy(o => o.ContestId)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, int>)g.CountBy(o => o.Role).ToDictionary());
    }

    /// <summary>The officials who are at another contest at that time, as <see cref="ConflictsAsync"/> finds them, for many contests at once.</summary>
    private async Task<IReadOnlySet<(Guid ContestId, Guid PersonId)>> ClashingAsync(
        IReadOnlyCollection<Guid> contestIds, CancellationToken cancellationToken) =>
        (await (
            from own in context.Set<ContestOfficial>()
            join contest in context.Set<Contest>() on own.ContestId equals contest.Id
            join also in context.Set<ContestOfficial>() on own.PersonId equals also.PersonId
            join other in context.Set<Contest>() on also.ContestId equals other.Id
            where contestIds.Contains(contest.Id) && other.Id != contest.Id
                && own.Status == OfficialAssignmentStatus.Assigned && also.Status == OfficialAssignmentStatus.Assigned
                && other.StartsAt < contest.PlannedEndAt && other.PlannedEndAt > contest.StartsAt && !_off.Contains(other.Status)
            select new { ContestId = contest.Id, own.PersonId }).Distinct().ToListAsync(cancellationToken))
        .Select(c => (c.ContestId, c.PersonId)).ToHashSet();

    private static bool HasExpired(DateOnly? lastDay, DateOnly day) => lastDay < day;

    /// <summary>
    /// The last day of the licence each has for their role now, so that a renewal clears the flag; the one they were assigned with
    /// when they no longer hold the role.
    /// </summary>
    private async Task<IReadOnlyDictionary<LicenceHeld, DateOnly?>> CurrentLicencesAsync(
        string variant, IReadOnlyCollection<LicenceHeld> assigned, CancellationToken cancellationToken)
    {
        var now = (await people.GetRoleProfilesAsync([.. assigned.Select(o => o.PersonId).Distinct()], variant, cancellationToken))
            .SelectMany(p => p.OfficialCapabilities, (p, c) => (Key: (p.PersonId, c.Role), c.LicenceValidUntil))
            .ToDictionary(c => c.Key, c => c.LicenceValidUntil);
        return assigned.ToDictionary(o => o, o => now.TryGetValue((o.PersonId, o.Role), out var current) ? current : o.LicenceValidUntil);
    }

    private Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        tenantAccess.GetDayAsync(TenantId, timeProvider.GetUtcNow(), cancellationToken);

    /// <summary>What an official was assigned with.</summary>
    private sealed record LicenceHeld(Guid PersonId, string Role, DateOnly? LicenceValidUntil)
    {
        public static LicenceHeld Of(ContestOfficial official) => new(official.PersonId, official.Role, official.LicenceValidUntil);
    }
}
