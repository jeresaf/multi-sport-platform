using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.Candidates.ListPlayerCandidates;

/// <summary>The player search's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record PlayerCandidatesRequest([FromQuery(Name = "q")] string? Q, [FromQuery(Name = "past")] string? Past);

public sealed class PlayerCandidatesRequestValidator : AbstractValidator<PlayerCandidatesRequest>
{
    public PlayerCandidatesRequestValidator()
    {
        SearchTextRules.Apply(RuleFor(request => request.Q));
        SearchTextRules.ApplyPast(RuleFor(request => request.Past));
    }
}

/// <summary>
/// The people who could join a team as players (S08 D15, D17): <c>q</c> matched as the People directory does among those
/// with an open athlete profile for the team's variant (with <c>past=true</c>, anyone, archived people included: a past
/// membership only needs the person to exist, D3), at most <see cref="CandidatesEndpoints.Limit"/>, each with the
/// profile's status and primary position and their open memberships in that variant (so two people of one name can be
/// told apart).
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
            request.Q!,
            PeopleSearchFilter.Athletes(team.Variant, SearchTextRules.IsPast(request.Past)),
            CandidatesEndpoints.Limit,
            cancellationToken);
        var ids = found.Items.Select(p => p.Id).ToArray();
        var open = await context.Set<PlayerMembership>().AsNoTracking()
            .Where(m => ids.Contains(m.PersonId) && m.Variant == team.Variant && m.EndDate == null)
            .ToListAsync(cancellationToken);
        var teamsById = await CandidateTeams.ByIdAsync(teams, open.Select(m => m.TeamId), cancellationToken);
        var positions = ids.Length == 0
            ? new Dictionary<Guid, string?>()
            : (await people.GetRoleProfilesAsync(ids, team.Variant, cancellationToken))
                .ToDictionary(p => p.PersonId, p => p.Athlete?.PrimaryPosition);
        var byPerson = open.ToLookup(m => m.PersonId);
        return Result.Success(new CandidatesResponse(
            [.. found.Items.Select(person => new CandidateResponse(
                CandidatePersonResponse.From(person, positions.GetValueOrDefault(person.Id)),
                [.. byPerson[person.Id]
                    .OrderBy(m => m.StartDate).ThenBy(m => m.Id)
                    .Select(m => new CandidateMembershipResponse(m.Id, teamsById[m.TeamId], m.StartDate, m.IsLoan, null))]))],
            found.HasMore));
    }
}

internal static class PlayerCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder team) => team
        .MapGet("/player-candidates", HandleAsync)
        .WithName("ListPlayerCandidates")
        .WithSummary("Search people who could join a team as players")
        .WithDescription(
            "People matching `q` (a name or an alias by prefix or similarity, an external identifier exactly). Without " +
            "`past=true`, only those who hold an athlete profile for the team's sport variant, archived people left out. " +
            CandidatesEndpoints.Rules +
            " Each also with the person's open memberships in the variant (team, since when, loan flag), so two people of " +
            "one name can be told apart.")
        .RequireAction(TeamOperationsActions.PlayerMembershipCandidates)
        .ValidateRequest<PlayerCandidatesRequest>(CommonErrors.InvalidQuery)
        .DocumentsSearch()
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
