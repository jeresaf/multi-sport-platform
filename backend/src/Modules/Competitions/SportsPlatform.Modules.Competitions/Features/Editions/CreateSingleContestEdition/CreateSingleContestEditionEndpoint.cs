using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;

namespace SportsPlatform.Modules.Competitions.Features.Editions.CreateSingleContestEdition;

internal static class CreateSingleContestEditionEndpoint
{
    public static void Map(IEndpointRouteBuilder editions) => editions
        .MapPost("/single-contest", HandleAsync)
        .WithName("CreateSingleContestEdition")
        .WithSummary("Add an edition of one contest, ready for its fixture")
        .WithDescription(
            "In one step, for the competition, which must be ACTIVE (else 409 COMPETITION_UNAVAILABLE): a DIRECT edition that " +
            "starts and ends on `date` (a past day too), with the latest version of the ruleset template `template.code`, its " +
            "SINGLE_CONTEST format and its defaults; `homeTeamId` and `awayTeamId` entered; the contest drawn in that order " +
            "and published; and the edition started. POST …/fixtures/generate then makes its fixture. A refusal leaves " +
            "nothing behind.\n\n" +
            "The template is of the competition's sport (422 EDITION_TEMPLATE_NOT_FOUND or EDITION_TEMPLATE_VARIANT_MISMATCH) " +
            "and allows a single contest (422 RULESET_INCOMPATIBLE_FORMAT), each on `template.code`. Each team is one of the " +
            "organisation's (422 REGISTRATION_TEAM_NOT_FOUND), of the competition's sport (422 " +
            "REGISTRATION_TEAM_VARIANT_MISMATCH), active or inactive (409 REGISTRATION_TEAM_UNAVAILABLE), each on its field.\n\n" +
            "Without `label` (up to 50 characters) it is the teams' short names (or names) and the day, the names cut to fit. " +
            "Another edition of the competition that isn't cancelled with the same label is 409 EDITION_LABEL_TAKEN with that " +
            "edition in `heldBy`: send a label for a second contest on one day " +
            "of teams with the same names (the same teams, or two sides of one club). The edition counts toward " +
            "MAX_ACTIVE_EDITIONS (403 ENTITLEMENT_QUOTA_EXCEEDED at the limit). Answers the edition as GET " +
            "…/editions/{editionId} does.")
        .RequireAction(CompetitionsActions.EditionQuickCreate)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ReturnsETag()
        .ValidateRequest<CreateSingleContestEditionRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionUnavailable,
            CompetitionsErrors.EditionTemplateNotFound, CompetitionsErrors.EditionTemplateVariantMismatch,
            CompetitionsErrors.RegistrationTeamNotFound, CompetitionsErrors.RegistrationTeamVariantMismatch,
            CompetitionsErrors.RegistrationTeamUnavailable, CompetitionsErrors.EditionLabelTaken)
        .ProducesProblem<EditionConflictProblem>(StatusCodes.Status409Conflict);

    private static async Task<Results<Created<EditionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        CreateSingleContestEditionRequest request,
        CreateSingleContestEditionHandler handler,
        GetEditionHandler read,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var (editionId, refusal) = await handler.HandleAsync(competitionId, request, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var edition = await EditionChanges.ReadAsync(read, competitionId, editionId!.Value, httpContext.Response);
        return TypedResults.Created(EditionsEndpoints.PathOf(competitionId, edition.Id), edition);
    }
}
