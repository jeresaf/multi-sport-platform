using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>
/// Whom a side can pick on the contest's day (S11 D9): the team's roster, with its status (null without one), and the
/// team's active staff.
/// </summary>
public sealed record LineupCandidatesResponse(
    [property: PersonalData(PersonalDataClass.Internal)] RosterState? RosterStatus,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupPlayerCandidateResponse> Players,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<LineupStaffCandidateResponse> Staff);

/// <summary>Someone on the roster, with its number and position; <c>status</c> is the person's own.</summary>
public sealed record LineupPlayerCandidateResponse(
    [property: PersonalData(PersonalDataClass.Internal)] LineupPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] PersonStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] Guid RosterEntryId,
    [property: PersonalData(PersonalDataClass.Internal)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Internal)] string? Position,
    [property: PersonalData(PersonalDataClass.Internal)] RosterEligibilityState Eligibility);

/// <summary>A staff member in one of their roles at the team.</summary>
public sealed record LineupStaffCandidateResponse(
    [property: PersonalData(PersonalDataClass.Internal)] LineupPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Internal)] string Role);

/// <summary><c>lineup.candidates</c> (S11 D9), while the side's lineup could change. Takes no lock: a save checks again.</summary>
public sealed class ListLineupCandidatesHandler(
    MatchOperationsDbContext context,
    ICompetitionStructure structures,
    ISportDefinitions definitions,
    IRosters rosters,
    IPeopleDirectory people,
    LineupTeam team,
    TimeProvider timeProvider)
{
    public async Task<Result<LineupCandidatesResponse>> HandleAsync(Guid contestId, ContestSide side, CancellationToken cancellationToken)
    {
        var contest = await context.Set<Contest>().AsNoTracking().Include(c => c.Participants)
            .SingleOrDefaultAsync(c => c.Id == contestId && c.Publication == FixturePublication.Published, cancellationToken);
        if (contest is null)
        {
            return MatchOperationsErrors.ContestNotFound;
        }

        if (!contest.CanChangeLineups)
        {
            return MatchOperationsErrors.ContestStatusInvalid;
        }

        if (contest.Participants.Single(p => p.Side == side).TeamId is not { } teamId)
        {
            return MatchOperationsErrors.LineupTeamUndecided;
        }

        var structure = await structures.GetAsync(contest.EditionId, cancellationToken)
            ?? throw new InvalidOperationException($"Contest {contestId} is of an unknown edition.");
        var definition = await ContestRulesVersion.DefinitionAsync(definitions, structure.RulesVersions, contest, timeProvider.GetUtcNow(), cancellationToken);
        var day = LineupTeam.DayOf(contest);
        var roster = await rosters.GetRosterAsync(contest.EditionId, teamId, day, cancellationToken);
        var entries = roster?.Entries ?? [];

        // Judged now, for that day: the roster's stored result may be older. An entry removed in between is left out.
        var eligibility = (await rosters.CheckEligibilityAsync(
                contest.EditionId, teamId, [.. entries.Select(e => e.PersonId)], day, cancellationToken) ?? [])
            .ToDictionary(c => c.EntryId, c => c.Eligibility);
        var staff = await team.StaffAsync(contest, teamId, cancellationToken);
        var named = (await people.GetSummariesAsync(
                [.. entries.Select(e => e.PersonId).Concat(staff.Select(s => s.PersonId)).Distinct()], cancellationToken))
            .ToDictionary(p => p.Id);
        var roles = definition.StaffRoles.Select(r => r.Code).ToList();
        return Result.Success(new LineupCandidatesResponse(
            roster?.Status,
            [
                .. entries.Where(e => eligibility.ContainsKey(e.EntryId)).Select(e => new LineupPlayerCandidateResponse(
                    LineupPersonResponse.Of(named[e.PersonId]), named[e.PersonId].Status, e.EntryId, e.ShirtNumber, e.Position, eligibility[e.EntryId])),
            ],
            [
                .. staff.OrderBy(s => roles.IndexOf(s.Role)).ThenBy(s => named[s.PersonId].DisplayName, StringComparer.Ordinal).ThenBy(s => s.PersonId)
                    .Select(s => new LineupStaffCandidateResponse(LineupPersonResponse.Of(named[s.PersonId]), s.Role)),
            ]));
    }
}

/// <summary><c>GET /api/admin/v1/contests/{contestId}/lineups/{home|away}/candidates</c>.</summary>
internal static class ListLineupCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapGet(LineupRoutes.OfSide + "/candidates", HandleAsync)
        .WithName("ListContestLineupCandidates")
        .WithSummary("List whom a side can pick")
        .WithDescription(
            "Whom the `home` or `away` side can pick for a published contest, on the contest's day. `players`: everyone on the team's " +
            "roster, by shirt number, with the roster's number and position, their `status` and their `eligibility` judged now for " +
            "that day; only an ACTIVE person who isn't INELIGIBLE can be in a submitted lineup. `rosterStatus` is null, and `players` " +
            "empty, when the team has no roster; it must be APPROVED or LOCKED to submit. `staff`: the team's active staff, once for " +
            "each role, in the sport's order. 409 LINEUP_TEAM_UNDECIDED while the side's team isn't known, and " +
            "CONTEST_STATUS_INVALID when the contest has started, is over, postponed or cancelled. A draft, or an unknown contest, is " +
            "CONTEST_NOT_FOUND.")
        .RequireAction(MatchOperationsActions.LineupCandidates)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .ProducesErrors(
            MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.ContestStatusInvalid, MatchOperationsErrors.LineupTeamUndecided);

    private static async Task<Results<Ok<LineupCandidatesResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, string side, ListLineupCandidatesHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(contestId, LineupRoutes.SideOf(side), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
