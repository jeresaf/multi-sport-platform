using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.UpdateCompetition;

internal static class UpdateCompetitionEndpoint
{
    public static void Map(IEndpointRouteBuilder competitions) => competitions
        .MapPut("/{competitionId:guid}", HandleAsync)
        .WithName("UpdateCompetition")
        .WithSummary("Change a competition")
        .WithDescription(
            "Replaces the competition's `name`, `shortName`, `governingOrganisationId` and `description` (what isn't sent " +
            "is cleared), with the rules of POST /competitions: a name another competition of the variant that isn't archived " +
            "has is 409 COMPETITION_NAME_TAKEN with `heldBy`; a governing organisation is checked only when it is set or " +
            "changed. The variant and the slug never change. An archived competition is COMPETITION_ARCHIVED. Send " +
            "`version` or `If-Match` from the last read to get 409 COMPETITION_CONCURRENCY_CONFLICT if the competition " +
            "changed since. Answers the competition as GET /competitions/{competitionId} does.")
        .RequireAction(CompetitionsActions.CompetitionUpdate)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ValidateRequest<UpdateCompetitionRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionConcurrencyConflict,
            CompetitionsErrors.CompetitionArchived, CompetitionsErrors.CompetitionNameInvalid,
            CompetitionsErrors.CompetitionGoverningOrganisationInvalid, CompetitionsErrors.CompetitionNameTaken)
        .ProducesProblem<CompetitionConflictProblem>(StatusCodes.Status409Conflict);

    private static Task<Results<Ok<CompetitionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        UpdateCompetitionRequest request,
        UpdateCompetitionHandler handler,
        GetCompetitionHandler read,
        HttpRequest httpRequest,
        HttpResponse response,
        CancellationToken cancellationToken) =>
        CompetitionChanges.AnswerAsync(competitionId, read, httpRequest, response,
            ifMatch => handler.HandleAsync(competitionId, request, ifMatch, cancellationToken));
}
