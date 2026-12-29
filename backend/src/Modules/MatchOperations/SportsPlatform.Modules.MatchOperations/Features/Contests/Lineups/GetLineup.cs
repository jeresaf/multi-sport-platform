using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>The addresses of a contest's two lineups at the contest's door (S11 D9).</summary>
internal static class LineupRoutes
{
    /// <summary><c>/lineups/home</c> and <c>/lineups/away</c>; anything else is no route.</summary>
    public const string OfSide = "/lineups/{side:regex(^(home|away)$)}";

    public static ContestSide SideOf(string side) =>
        string.Equals(side, "home", StringComparison.OrdinalIgnoreCase) ? ContestSide.Home : ContestSide.Away;
}

/// <summary><c>lineup.read</c> (S11 D6): one side's lineup of a published contest, whatever its status. Takes no lock.</summary>
public sealed class GetLineupHandler(
    MatchOperationsDbContext context, IPeopleDirectory people, ITeamDirectory teams, ICompetitionStructure structures, LineupTeam lineupTeam)
{
    public async Task<Result<ContestLineupResponse>> HandleAsync(Guid contestId, ContestSide side, CancellationToken cancellationToken)
    {
        var contest = await context.Set<Contest>().AsNoTracking().Include(c => c.Participants)
            .SingleOrDefaultAsync(c => c.Id == contestId && c.Publication == FixturePublication.Published, cancellationToken);
        if (contest is null)
        {
            return MatchOperationsErrors.ContestNotFound;
        }

        // Tracked: the version is a shadow property.
        var lineup = await context.Set<ContestLineup>().Include(l => l.Players).Include(l => l.Staff).AsSplitQuery()
            .SingleOrDefaultAsync(l => l.ContestId == contestId && l.Side == side, cancellationToken);
        return Result.Success(await DescribeAsync(contest, contest.Participants.Single(p => p.Side == side), lineup, rules: null, cancellationToken));
    }

    /// <summary>The side as it is answered; <paramref name="lineup"/> is null when nobody saved one, else tracked;
    /// <paramref name="rules"/> are the edition's, when the caller has read them.</summary>
    public async Task<ContestLineupResponse> DescribeAsync(
        Contest contest,
        ContestParticipant participant,
        ContestLineup? lineup,
        IReadOnlyList<EditionRulesView>? rules,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(participant);
        var team = participant.TeamId is { } teamId
            ? (await teams.GetSummariesAsync([teamId], contest.LocalDate, cancellationToken)).Single()
            : null;
        var (players, staff) = (lineup?.Players ?? [], lineup?.Staff ?? []);

        // People are never deleted, so each has a name.
        Guid[] ids = [.. players.Select(p => p.PersonId).Concat(staff.Select(s => s.PersonId)).Distinct()];
        var named = ids.Length == 0
            ? []
            : (await people.GetSummariesAsync(ids, cancellationToken)).ToDictionary(p => p.Id);
        IReadOnlyList<LineupProblem>? problems = null;
        if (lineup is { Status: LineupStatus.Draft or LineupStatus.Submitted } && contest.CanChangeLineups)
        {
            rules ??= (await structures.GetAsync(contest.EditionId, cancellationToken))?.RulesVersions
                ?? throw new InvalidOperationException($"Contest {contest.Id} is of an unknown edition.");
            problems = (await lineupTeam.CheckAsync(contest, lineup, rules, cancellationToken)).Problems;
        }

        return new ContestLineupResponse(
            participant.Side,
            team is null ? null : new FixtureTeamResponse(team.Id, team.Name, team.ShortName, team.Code),
            lineup?.Status,
            lineup?.Revision ?? 0,
            lineup?.ShortConfirmed ?? false,
            In(LineupRole.Starter),
            In(LineupRole.Bench),
            [.. staff.OrderBy(s => s.Sequence).Select(s => new LineupStaffResponse(LineupPersonResponse.Of(named[s.PersonId]), s.Role))],
            problems,
            lineup is null ? ContestLineupResponse.UnsavedVersion : context.Entry(lineup).Property<uint>(AuditColumns.Version).CurrentValue);

        List<LineupPlayerResponse> In(LineupRole role) =>
        [
            .. players.Where(p => p.Role == role).OrderBy(p => p.Sequence)
                .Select(p => LineupPlayerResponse.Of(
                    new SelectedPlayer(p.PersonId, p.RosterEntryId, p.ShirtNumber, p.Position, p.SpecialRoles), named)),
        ];
    }
}

/// <summary><c>GET /api/admin/v1/contests/{contestId}/lineups/{home|away}</c>.</summary>
internal static class GetLineupEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapGet(LineupRoutes.OfSide, HandleAsync)
        .WithName("GetContestLineup")
        .WithSummary("Get a side's lineup")
        .WithDescription(
            "The `home` or `away` side's lineup for a published contest: starters, bench and staff, each in the order they were " +
            "saved, and its `version` (also the `ETag`). `revision` is the number of the selection last submitted or changed late, 0 before that, and " +
            "`shortConfirmed` whether a team short of starters was confirmed. `status` is null and `version` 0 until the first save; `team` is null while " +
            "the side is still to be decided. `problems` lists what keeps a DRAFT from being submitted or a SUBMITTED lineup from being approved, judged now against the " +
            "rules, the roster and the staff on the contest's day; each has a LINEUP_* code, its `field` as in a save, and for a count " +
            "its `subject` (a position, group or special role), `count`, `min` and `max`. LINEUP_SHORT alone needs only a confirmation. " +
            "`problems` is null for any other status, or when the contest has started, is over, postponed or cancelled. Names, " +
            "and whether someone is a minor, are as they are now. A contest that isn't published, or an unknown one, is " +
            "CONTEST_NOT_FOUND. Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.LineupRead)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ReturnsETag()
        .ProducesErrors(MatchOperationsErrors.ContestNotFound);

    private static async Task<Results<Ok<ContestLineupResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, string side, GetLineupHandler handler, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(contestId, LineupRoutes.SideOf(side), cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
