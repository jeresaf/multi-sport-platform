using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.Candidates;

/// <summary>
/// The people who could join a team as players (S08 D15, D17): <c>q</c> matched as the People directory does among those
/// with an open athlete profile for the team's variant, at most <see cref="CandidatesEndpoints.Limit"/>, each with their
/// open memberships in that variant (so two people of one name can be told apart). Archived people are left out.
/// </summary>
public sealed class PlayerCandidatesHandler(TeamOperationsDbContext context, ITeamDirectory teams, IPeopleDirectory people)
{
    public async Task<Result<CandidatesResponse>> HandleAsync(Guid teamId, PlayerCandidatesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var team = (await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).SingleOrDefault();
        if (team is null)
        {
            return TeamOperationsErrors.PlayerMembershipTeamNotFound;
        }

        var found = await people.SearchAsync(
            request.Q!, PeopleSearchFilter.Athletes(team.Variant), CandidatesEndpoints.Limit, cancellationToken);
        var ids = found.Select(p => p.Id).ToArray();
        var open = await context.Set<PlayerMembership>().AsNoTracking()
            .Where(m => ids.Contains(m.PersonId) && m.Variant == team.Variant && m.EndDate == null)
            .ToListAsync(cancellationToken);
        var teamsById = await CandidateTeams.ByIdAsync(teams, open.Select(m => m.TeamId), cancellationToken);
        var byPerson = open.ToLookup(m => m.PersonId);
        return Result.Success(new CandidatesResponse([.. found.Select(person => new CandidateResponse(
            CandidatePersonResponse.From(person),
            [.. byPerson[person.Id]
                .OrderBy(m => m.StartDate).ThenBy(m => m.Id)
                .Select(m => new CandidateMembershipResponse(m.Id, teamsById[m.TeamId], m.StartDate, m.IsLoan, null))]))]));
    }
}

internal static class PlayerCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder team) => team
        .MapGet("/player-candidates", HandleAsync)
        .WithName("ListPlayerCandidates")
        .WithSummary("Search people who could join a team as players")
        .WithDescription(
            "People matching `q` (a name or an alias by prefix or similarity, an external identifier exactly) who hold an " +
            "athlete profile for the team's sport variant; archived people are left out. At most 20, sorted by last name, " +
            "first name. Each with the birth year, age status and status, and the person's open memberships in the variant " +
            "(team, since when, loan flag), so two people of one name can be told apart.")
        .RequireAction(TeamOperationsActions.PlayerMembershipCandidates)
        .ValidateRequest<PlayerCandidatesRequest>(CommonErrors.InvalidQuery)
        .ProducesErrors(TeamOperationsErrors.PlayerMembershipTeamNotFound);

    private static async Task<Results<Ok<CandidatesResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        [AsParameters] PlayerCandidatesRequest request,
        PlayerCandidatesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(teamId, request, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
