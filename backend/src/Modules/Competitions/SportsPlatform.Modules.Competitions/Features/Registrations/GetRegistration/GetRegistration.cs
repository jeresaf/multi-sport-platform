using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.GetRegistration;

/// <summary>
/// One registration of an edition of a competition, with its history (S09 D18). An edition of another competition, or a
/// registration of another edition, is not found (D15).
/// </summary>
public sealed class GetRegistrationHandler(RegistrationReader reader)
{
    public async Task<Result<RegistrationResponse>> HandleAsync(
        Guid competitionId, Guid editionId, Guid registrationId, CancellationToken cancellationToken)
    {
        if (await reader.EditionStartAsync(competitionId, editionId, cancellationToken) is not { } start)
        {
            return CompetitionsErrors.EditionNotFound;
        }

        var found = await reader.ReadAsync(
            editionId, start, query => query.Where(r => r.Id == registrationId), withHistory: true, cancellationToken);
        return found.Count == 0 ? CompetitionsErrors.RegistrationNotFound : Result.Success(found[0]);
    }
}

internal static class GetRegistrationEndpoint
{
    public static void Map(IEndpointRouteBuilder registrations) => registrations
        .MapGet("/{registrationId:guid}", HandleAsync)
        .WithName("GetRegistration")
        .WithSummary("Get a registration")
        .WithDescription(
            "A registration of the edition, whatever its status: the team (named as it was on the edition's start date, with " +
            "its status now), status, `source` (DIRECT: entered by the competition; APPLIED: the team applied), when it was " +
            "submitted and last decided, the decision's reason (rejected or disqualified), the note, `history` (oldest first) " +
            "and `version` (also the `ETag`). An APPROVED registration is an entrant. An edition of another competition is " +
            "EDITION_NOT_FOUND; a registration of another edition is REGISTRATION_NOT_FOUND.")
        .RequireAction(CompetitionsActions.RegistrationRead)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ReturnsETag()
        .ProducesErrors(CompetitionsErrors.EditionNotFound, CompetitionsErrors.RegistrationNotFound);

    private static async Task<Results<Ok<RegistrationResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        Guid registrationId,
        GetRegistrationHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, registrationId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
