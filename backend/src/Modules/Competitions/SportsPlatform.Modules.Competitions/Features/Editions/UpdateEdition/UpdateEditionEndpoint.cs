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

namespace SportsPlatform.Modules.Competitions.Features.Editions.UpdateEdition;

internal static class UpdateEditionEndpoint
{
    public static void Map(IEndpointRouteBuilder editions) => editions
        .MapPut("/{editionId:guid}", HandleAsync)
        .WithName("UpdateEdition")
        .WithSummary("Change an edition")
        .WithDescription(
            "Replaces an edition's `label`, dates, registration days, `entryMode` and `rules` (what isn't sent is cleared), " +
            "with the rules of POST …/editions: the rules are resolved again, so versions left out pin the latest ones, and a " +
            "rule the resolver refuses is 422 with its code (" + EditionProblems.ResolverCodes + ") on its field under " +
            "`rules.`. Once the edition has left DRAFT its rules are frozen: `rules` must resolve to the current version's " +
            "hash (send back what GET answered), else 409 EDITION_RULES_FROZEN on `rules` (amend them with POST " +
            "…/rules/amendments), and `entryMode` can't change (409 EDITION_STATUS_INVALID on `entryMode`). A cancelled " +
            "edition takes no change (EDITION_STATUS_INVALID). A draft's entrants must fit a new format: one that takes fewer " +
            "participants than the edition has is 409 EDITION_ENTRANTS_FULL on `rules`. A label another edition of the competition that isn't " +
            "cancelled has is 409 EDITION_LABEL_TAKEN with `heldBy`. The slug never changes. An archived competition's " +
            "edition is COMPETITION_ARCHIVED. Send `version` or `If-Match` from the last read to get 409 " +
            "EDITION_CONCURRENCY_CONFLICT if the edition changed since. Answers the edition as GET …/editions/{editionId} " +
            "does.")
        .RequireAction(CompetitionsActions.EditionUpdate)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<UpdateEditionRequest>()
        .AcceptsIfMatch()
        .ReturnsETag()
        .ProducesErrors(EditionProblems.Update)
        .ProducesProblem<EditionConflictProblem>(StatusCodes.Status409Conflict);

    private static async Task<Results<Ok<EditionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [FromBody] JsonElement body,
        UpdateEditionHandler handler,
        GetEditionHandler read,
        IOptions<HttpJsonOptions> json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (!StrictJsonBody.TryRead<UpdateEditionBody>(
                body, json.Value.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        if (await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid)
        {
            return invalid;
        }

        if (await handler.HandleAsync(competitionId, editionId, request, ifMatch, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        return TypedResults.Ok(await EditionChanges.ReadAsync(read, competitionId, editionId, httpContext.Response));
    }
}
