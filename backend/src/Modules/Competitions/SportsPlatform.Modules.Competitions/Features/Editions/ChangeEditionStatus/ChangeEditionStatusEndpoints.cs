using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;

namespace SportsPlatform.Modules.Competitions.Features.Editions.ChangeEditionStatus;

/// <summary><c>POST …/editions/{editionId}/{registration/open|registration/close|cancel}</c> (S09 D4): one action each.</summary>
internal static class ChangeEditionStatusEndpoints
{
    private const string _freezes =
        "Leaving DRAFT freezes the edition's rules: they become version 1 (GET …/rules), and from then on they change only by " +
        "an amendment (POST …/rules/amendments).";

    private const string _common =
        "Any other move is EDITION_STATUS_INVALID. An archived competition's edition is COMPETITION_ARCHIVED; an edition of " +
        "another competition is EDITION_NOT_FOUND. Send `version` or `If-Match` from the last read to get 409 " +
        "EDITION_CONCURRENCY_CONFLICT if the edition changed since. Answers the edition as GET …/editions/{editionId} does.";

    private static readonly Error[] _errors =
    [
        CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound,
        CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.EditionConcurrencyConflict,
    ];

    public static void Map(IEndpointRouteBuilder editions)
    {
        editions
            .MapPost("/{editionId:guid}/registration/open", (
                    Guid competitionId, Guid editionId, ChangeEditionRegistrationRequest? request, ChangeEditionStatusHandler handler,
                    GetEditionHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                EditionChanges.AnswerAsync(competitionId, editionId, read, httpContext,
                    ifMatch => handler.OpenRegistrationAsync(competitionId, editionId, request, ifMatch, cancellationToken)))
            .WithName("OpenEditionRegistration")
            .WithSummary("Open registration for an edition")
            .WithDescription(
                "DRAFT → REGISTRATION_OPEN, for an edition with `entryMode` REGISTRATION (a DIRECT one is " +
                $"EDITION_STATUS_INVALID). The body is optional. {_freezes} {_common}")
            .RequireAction(CompetitionsActions.EditionRegistrationOpen)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<ChangeEditionRegistrationRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(_errors);

        editions
            .MapPost("/{editionId:guid}/registration/close", (
                    Guid competitionId, Guid editionId, ChangeEditionRegistrationRequest? request, ChangeEditionStatusHandler handler,
                    GetEditionHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                EditionChanges.AnswerAsync(competitionId, editionId, read, httpContext,
                    ifMatch => handler.CloseRegistrationAsync(competitionId, editionId, request, ifMatch, cancellationToken)))
            .WithName("CloseEditionRegistration")
            .WithSummary("Close an edition's registration")
            .WithDescription($"REGISTRATION_OPEN → REGISTRATION_CLOSED. The body is optional. {_common}")
            .RequireAction(CompetitionsActions.EditionRegistrationClose)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<ChangeEditionRegistrationRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(_errors);

        editions
            .MapPost("/{editionId:guid}/cancel", (
                    Guid competitionId, Guid editionId, CancelEditionRequest request, ChangeEditionStatusHandler handler,
                    GetEditionHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                EditionChanges.AnswerAsync(competitionId, editionId, read, httpContext,
                    ifMatch => handler.CancelAsync(competitionId, editionId, request, ifMatch, cancellationToken)))
            .WithName("CancelEdition")
            .WithSummary("Cancel an edition")
            .WithDescription(
                "Any status but CANCELLED → CANCELLED, with a reason (body `{ \"reason\": … }`, required). The edition keeps " +
                "everything it had, no longer counts toward MAX_ACTIVE_EDITIONS, and its label may be used again; nothing " +
                "moves it back. A draft's rules freeze as version 1, as on any move out of DRAFT. The reason is kept " +
                $"permanently in the history and the audit trail: don't include personal data. {_common}")
            .RequireAction(CompetitionsActions.EditionCancel)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<CancelEditionRequest>(CommonErrors.ReasonRequired)
            .ProducesErrors([.. _errors, CommonErrors.ReasonRequired, CommonErrors.InvalidRequest]);
    }
}
