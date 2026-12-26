using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Features.Registrations.EntrantCandidates;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.TeamCandidates;

/// <summary>A team of the competition's sport (S10 D20): the fields of an entrant candidate, without an edition's registration.</summary>
public sealed record TeamCandidateResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string? Code,
    [property: PersonalData(PersonalDataClass.Public)] GenderCategory GenderCategory,
    [property: PersonalData(PersonalDataClass.Public)] AgeGroup AgeGroup,
    [property: PersonalData(PersonalDataClass.Public)] TeamLevel Level,
    [property: PersonalData(PersonalDataClass.Public)] TeamStatus Status);

/// <summary><c>GET …/team-candidates</c>: at most <c>limit</c> teams, and whether more matched.</summary>
public sealed record TeamCandidatesResponse(IReadOnlyList<TeamCandidateResponse> Items, bool HasMore);

/// <summary>
/// The quick match's team search (S10 D20): the entrant candidates' search before there is an edition. Suspended and
/// disbanded teams are listed with their status: <c>edition.quick_create</c> refuses them. Takes no lock.
/// </summary>
public sealed class TeamCandidatesHandler(CompetitionsDbContext context, ITeamDirectory teams)
{
    public async Task<Result<TeamCandidatesResponse>> HandleAsync(
        Guid competitionId, string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        var variant = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Id == competitionId)
            .Select(c => c.Variant)
            .SingleOrDefaultAsync(cancellationToken);
        if (variant is null)
        {
            return CompetitionsErrors.CompetitionNotFound;
        }

        var found = await teams.SearchAsync(text.Trim(), variant, limit, cancellationToken);
        return Result.Success(new TeamCandidatesResponse(
            [.. found.Items.Select(t => new TeamCandidateResponse(
                t.Id, t.Name, t.ShortName, t.Code, t.GenderCategory, t.AgeGroup, t.Level, t.Status))],
            found.HasMore));
    }
}

internal static class TeamCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder competitions) => competitions
        .MapGet($"/{{{CompetitionsEndpoints.CompetitionIdRouteValue}:guid}}/team-candidates", HandleAsync)
        .WithName("ListTeamCandidates")
        .WithSummary("Search teams for a contest of a competition")
        .WithDescription(
            "The organisation's teams of the competition's sport that aren't archived, matching `q` (required, at most 100 " +
            "characters) as the Teams directory does, in its order: at most `limit` (1–50, default 20), with `hasMore`. Each " +
            "has its current name, category and status. It needs no edition: use it to pick the two teams of POST " +
            "…/editions/single-contest, which takes active and inactive teams only.")
        .RequireAction(CompetitionsActions.EditionTeamCandidates)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ValidateRequest<EntrantCandidatesRequest>(CommonErrors.InvalidQuery)
        .ProducesErrors(CommonErrors.InvalidQuery, CompetitionsErrors.CompetitionNotFound);

    private static async Task<Results<Ok<TeamCandidatesResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        [AsParameters] EntrantCandidatesRequest request,
        TeamCandidatesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, request.Q!, request.LimitOrDefault(), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
