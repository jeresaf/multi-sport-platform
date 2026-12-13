using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.ChangeCompetitionStatus;

internal static class ChangeCompetitionStatusEndpoint
{
    public static void Map(IEndpointRouteBuilder competitions) => competitions
        .MapPost("/{competitionId:guid}/status", HandleAsync)
        .WithName("ChangeCompetitionStatus")
        .WithSummary("Change a competition's status")
        .WithDescription(
            "Moves the competition, with a reason (body `{ \"status\": …, \"reason\": … }`, both required): ACTIVE ⇄ " +
            "INACTIVE, ACTIVE or INACTIVE → ARCHIVED, and ARCHIVED → INACTIVE (unarchive). Any other move is " +
            "COMPETITION_STATUS_INVALID. Unarchiving checks the name again: another competition of the variant that isn't " +
            "archived with the same name is 409 COMPETITION_NAME_TAKEN with `heldBy`. Nothing is deleted: each move is kept " +
            "in the competition's history (GET /competitions/{competitionId}/status-changes). The reason is kept permanently " +
            "in that history and the audit trail: don't include personal data. Send `version` or `If-Match` from the last " +
            "read to get 409 COMPETITION_CONCURRENCY_CONFLICT if the competition changed since. Answers the competition as " +
            "GET /competitions/{competitionId} does.")
        .RequireAction(CompetitionsActions.CompetitionStatusChange)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ValidateRequest<ChangeCompetitionStatusRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.ReasonRequired, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionConcurrencyConflict,
            CompetitionsErrors.CompetitionStatusInvalid, CompetitionsErrors.CompetitionNameTaken)
        .ProducesProblem<CompetitionConflictProblem>(StatusCodes.Status409Conflict);

    private static Task<Results<Ok<CompetitionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        ChangeCompetitionStatusRequest request,
        ChangeCompetitionStatusHandler handler,
        GetCompetitionHandler read,
        HttpRequest httpRequest,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        CompetitionChanges.AnswerAsync(competitionId, read, httpRequest, response,
            ifMatch => handler.HandleAsync(competitionId, request, ifMatch, cancellationToken));
}
