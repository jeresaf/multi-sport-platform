using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace SportsPlatform.Modules.Competitions.Features.Editions.CreateEdition;

internal static class CreateEditionEndpoint
{
    public static void Map(IEndpointRouteBuilder editions) => editions
        .MapPost("", HandleAsync)
        .WithName("CreateEdition")
        .WithSummary("Add an edition")
        .WithDescription(
            "Adds a DRAFT edition to the competition, which must be ACTIVE (else 409 COMPETITION_UNAVAILABLE). `label` (up to " +
            "50 characters, e.g. 2027) is required; another edition of the competition that isn't cancelled with the same " +
            "label, ignoring case and extra spaces, is 409 EDITION_LABEL_TAKEN with that edition in `heldBy`. `endDate` is " +
            "on or after `startDate`; `registrationOpensOn` and `registrationClosesOn` are optional and informative (nothing " +
            "opens or closes by itself), each on or before `endDate`, opening on or before closing (else " +
            "EDITION_DATES_INVALID on the field). `entryMode` is REGISTRATION (teams apply) or DIRECT (the competition enters " +
            "them).\n\n" +
            "`rules` is what POST /ruleset-templates/{code}/preview takes, with the template in `rules.template`: a template " +
            "of the competition's sport (else EDITION_TEMPLATE_VARIANT_MISMATCH; an unknown code or version is " +
            "EDITION_TEMPLATE_NOT_FOUND), one of its formats with its parameters and the changes it allows. The versions " +
            "used are kept (a later template version never changes the edition), and the same request gives the preview's " +
            "snapshot and `hash`. A rule the resolver refuses is 422 with its code (as the preview's: " +
            EditionProblems.ResolverCodes + ") and one `errors` entry per field under " +
            "`rules.` (`rules.overrides.lineup.bench_max`, `rules.format.parameters.cycles`).\n\n" +
            "The tenant's editions that aren't cancelled count toward MAX_ACTIVE_EDITIONS (403 ENTITLEMENT_QUOTA_EXCEEDED at " +
            "the limit). The slug is made from the label, with -2, -3… when taken, and never changes. Answers the edition as " +
            "GET …/editions/{editionId} does.")
        .RequireAction(CompetitionsActions.EditionCreate)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<CreateEditionRequest>()
        .ReturnsETag()
        .ProducesErrors(EditionProblems.Create)
        .ProducesProblem<EditionConflictProblem>(StatusCodes.Status409Conflict);

    private static async Task<Results<Created<EditionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        [FromBody] JsonElement body,
        CreateEditionHandler handler,
        GetEditionHandler read,
        IOptions<HttpJsonOptions> json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!StrictJsonBody.TryRead<CreateEditionBody>(
                body, json.Value.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        if (await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid)
        {
            return invalid;
        }

        var (editionId, refusal) = await handler.HandleAsync(competitionId, request, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var edition = await EditionChanges.ReadAsync(read, competitionId, editionId!.Value, httpContext.Response);
        return TypedResults.Created(EditionsEndpoints.PathOf(competitionId, edition.Id), edition);
    }
}
