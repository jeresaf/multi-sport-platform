using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.CreateCompetition;

internal static class CreateCompetitionEndpoint
{
    public static void Map(IEndpointRouteBuilder competitions) => competitions
        .MapPost("", HandleAsync)
        .WithName("CreateCompetition")
        .WithSummary("Add a competition")
        .WithDescription(
            "Adds an ACTIVE competition to the tenant named by `X-Tenant-Id`. `variant` must be a sport variant the tenant " +
            "has enabled (else COMPETITION_SPORT_NOT_ENABLED); it never changes. `name` (up to 100 characters, with a letter " +
            "or a digit, else COMPETITION_NAME_INVALID) is required; `shortName` (up to 30) and `description` (up to 1,000) " +
            "are optional. Another competition of the same variant that isn't archived and whose name matches once accents, " +
            "case, punctuation and word order are ignored is 409 COMPETITION_NAME_TAKEN, with that competition in `heldBy`. " +
            "`governingOrganisationId` is an organisation of the tenant that isn't archived (else " +
            "COMPETITION_GOVERNING_ORGANISATION_INVALID). The slug is made from the name, with -2, -3… when taken, and never " +
            "changes. Answers the competition as GET /competitions/{competitionId} does.")
        .RequireAction(CompetitionsActions.CompetitionCreate)
        .ValidateRequest<CreateCompetitionRequest>(CommonErrors.InvalidRequest)
        .ReturnsETag()
        .ProducesErrors(
            CompetitionsErrors.CompetitionSportNotEnabled, CompetitionsErrors.CompetitionNameInvalid,
            CompetitionsErrors.CompetitionGoverningOrganisationInvalid, CompetitionsErrors.CompetitionNameTaken)
        .ProducesProblem<CompetitionConflictProblem>(StatusCodes.Status409Conflict);

    private static async Task<Results<Created<CompetitionResponse>, ProblemHttpResult>> HandleAsync(
        CreateCompetitionRequest request,
        CreateCompetitionHandler handler,
        GetCompetitionHandler read,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var (competitionId, refusal) = await handler.HandleAsync(request, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        // Saved and committed: the read is not cancelled with the request.
        var competition = await read.HandleAsync(competitionId!.Value, CancellationToken.None);
        competition.Value.SetETag(response);
        return TypedResults.Created(CompetitionsEndpoints.PathOf(competition.Value.Id), competition.Value);
    }
}
