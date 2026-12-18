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

namespace SportsPlatform.Modules.Competitions.Features.Editions.AmendEditionRules;

internal static class AmendEditionRulesEndpoint
{
    public static void Map(IEndpointRouteBuilder editions) => editions
        .MapPost("/{editionId:guid}/rules/amendments", HandleAsync)
        .WithName("AmendEditionRules")
        .WithSummary("Amend an edition's frozen rules")
        .WithDescription(
            "Stores the next version of the edition's rules with `overrides` (the changes to the template's editable rules, " +
            "replacing the current version's whole; {} for the template's own values) and a `reason`, both required. Only an " +
            "edition in REGISTRATION_OPEN, REGISTRATION_CLOSED or IN_PROGRESS is amended (EDITION_STATUS_INVALID otherwise: " +
            "a draft's rules change with PUT …/editions/{editionId}). The template, the format, their versions and the " +
            "format's parameters stay as frozen; any other member is 400. A rule the resolver refuses is 422 with its code (" +
            EditionProblems.ResolverCodes + ") on its field under `overrides.`; rules equal to the current version's are 422 " +
            "EDITION_RULES_UNCHANGED. The version is effective from the moment it is stored, and every earlier version is " +
            "kept (GET …/rules). The reason is kept permanently with the version and in the audit trail: don't include " +
            "personal data. An archived competition's edition is COMPETITION_ARCHIVED. Send `version` or `If-Match` from the " +
            "last read to get 409 EDITION_CONCURRENCY_CONFLICT if the edition changed since. Answers the edition as GET " +
            "…/editions/{editionId} does.")
        .RequireAction(CompetitionsActions.EditionRulesAmend)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<AmendEditionRulesRequest>()
        .AcceptsIfMatch()
        .ReturnsETag()
        .ProducesErrors(
            CommonErrors.InvalidRequest, CommonErrors.ReasonRequired, CompetitionsErrors.CompetitionNotFound,
            CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound, CompetitionsErrors.EditionStatusInvalid,
            CompetitionsErrors.EditionRulesUnchanged, CompetitionsErrors.EditionConcurrencyConflict);

    private static async Task<Results<Ok<EditionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [FromBody] JsonElement body,
        AmendEditionRulesHandler handler,
        GetEditionHandler read,
        IOptions<HttpJsonOptions> json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!StrictJsonBody.TryRead<AmendEditionRulesBody>(
                body, json.Value.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        if (await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid)
        {
            return invalid;
        }

        return await EditionChanges.AnswerAsync(competitionId, editionId, read, httpContext,
            ifMatch => handler.HandleAsync(competitionId, editionId, request, ifMatch, cancellationToken));
    }
}
