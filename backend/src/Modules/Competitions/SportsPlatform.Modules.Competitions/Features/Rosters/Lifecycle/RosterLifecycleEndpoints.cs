using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;

/// <summary>
/// The roster's lifecycle routes (S09 D9, D15; S09-T4a2): <c>POST …/rosters/{rosterId}/submit</c> through either door;
/// <c>…/approve</c>, <c>…/return</c>, <c>…/lock</c> and <c>…/reopen</c> through the competition's only. One action each.
/// </summary>
internal static class RosterLifecycleEndpoints
{
    private const string _reasonText =
        "is required, at most 500 characters, and kept permanently in the roster's history and the audit trail: don't include " +
        "personal data.";

    private const string _common =
        "Any other move is 409 ROSTER_STATUS_INVALID. The team must still be an entrant (else 409 ROSTER_ENTRANT_REMOVED), the " +
        "competition not archived (COMPETITION_ARCHIVED) and the edition not cancelled (EDITION_STATUS_INVALID). Send `version` " +
        "or `If-Match` from the last read to get 409 ROSTER_CONCURRENCY_CONFLICT if the roster changed since. Answers the " +
        "roster as GET …/rosters/{rosterId} does.";

    private static readonly Error[] _errors =
    [
        CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound,
        CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.RosterNotFound, CompetitionsErrors.RosterStatusInvalid,
        CompetitionsErrors.RosterEntrantRemoved, CompetitionsErrors.RosterConcurrencyConflict,
    ];

    /// <summary><c>…/submit</c>, the same through either door.</summary>
    public static void MapSubmit(
        IEndpointRouteBuilder group, string path, Func<HttpContext, Guid, RosterRoute> routeOf, bool competitionDoor, string doorNote)
    {
        var door = competitionDoor ? string.Empty : "Team";
        Error[] doorErrors = competitionDoor ? [] : [CompetitionsErrors.CompetitionTeamNotFound];
        group.MapPost($"{path}/submit", (
                    Guid rosterId, RosterMoveRequest? request, HttpContext httpContext, RosterLifecycleHandler handler, RosterReader reader,
                    CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, ifMatch => handler.SubmitAsync(routeOf(httpContext, rosterId), request, ifMatch, cancellationToken)))
            .WithName($"Submit{door}Roster")
            .WithSummary(competitionDoor ? "Submit a roster" : "Submit the team's roster")
            .WithDescription(
                "DRAFT or REOPENED → SUBMITTED, for the competition to approve; straight on to APPROVED when the edition's current " +
                "rules don't require approval (`roster.requiresApproval` false: two history rows). A roster with fewer active " +
                "entries than the rules' `roster.min` is 422 ROSTER_TOO_SMALL, one with more than their `roster.max` (an amendment " +
                "lowered it) 422 ROSTER_TOO_LARGE. Records the rules version it was checked against " +
                "(null before the edition's rules are frozen). Every active entry's eligibility is evaluated again first; one that is " +
                "INELIGIBLE is 422 ROSTER_INELIGIBLE_ENTRIES, listing them with their reasons in `ineligibleEntries` (CONDITIONAL " +
                "passes). The body is optional. " + doorNote + " " + _common)
            .Move(
                CompetitionsActions.RosterSubmit, competitionDoor, CommonErrors.InvalidRequest,
                [.. _errors, .. doorErrors, CompetitionsErrors.RosterTooSmall, CompetitionsErrors.RosterTooLarge,
                    CompetitionsErrors.RosterIneligibleEntries])
            .ProducesProblem<RosterIneligibleProblem>(StatusCodes.Status422UnprocessableEntity)
            .ValidateRequest<RosterMoveRequest>(CommonErrors.InvalidRequest);
    }

    /// <summary><c>…/approve</c>, <c>…/return</c>, <c>…/lock</c> and <c>…/reopen</c>: the competition's door only.</summary>
    public static void MapDecisions(IEndpointRouteBuilder group, string path, Func<HttpContext, Guid, RosterRoute> routeOf, string doorNote)
    {
        group.MapPost($"{path}/approve", (
                    Guid rosterId, RosterMoveRequest? request, HttpContext httpContext, RosterLifecycleHandler handler, RosterReader reader,
                    CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, ifMatch => handler.ApproveAsync(routeOf(httpContext, rosterId), request, ifMatch, cancellationToken)))
            .WithName("ApproveRoster")
            .WithSummary("Approve a roster")
            .WithDescription(
                "SUBMITTED → APPROVED. Every active entry's eligibility is evaluated again and recorded; an INELIGIBLE one doesn't " +
                "stop the approval and stays flagged. The body is optional. " + doorNote + " " + _common)
            .Move(CompetitionsActions.RosterApprove, competitionDoor: true, CommonErrors.InvalidRequest, _errors)
            .ValidateRequest<RosterMoveRequest>(CommonErrors.InvalidRequest);

        group.MapPost($"{path}/return", (
                    Guid rosterId, ReturnRosterRequest request, HttpContext httpContext, RosterLifecycleHandler handler, RosterReader reader,
                    CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, ifMatch => handler.ReturnAsync(routeOf(httpContext, rosterId), request, ifMatch, cancellationToken)))
            .WithName("ReturnRoster")
            .WithSummary("Return a roster to the team")
            .WithDescription(
                "SUBMITTED → DRAFT, with notes saying what to change: the team changes its entries and submits again. The notes " +
                "(body `{ \"notes\": … }`) " + _reasonText + " " + doorNote + " " + _common)
            .Move(CompetitionsActions.RosterReturn, competitionDoor: true, CommonErrors.ReasonRequired, _errors)
            .ValidateRequest<ReturnRosterRequest>(CommonErrors.ReasonRequired);

        group.MapPost($"{path}/lock", (
                    Guid rosterId, RosterMoveRequest? request, HttpContext httpContext, RosterLifecycleHandler handler, RosterReader reader,
                    CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, ifMatch => handler.LockAsync(routeOf(httpContext, rosterId), request, ifMatch, cancellationToken)))
            .WithName("LockRoster")
            .WithSummary("Lock a roster")
            .WithDescription(
                "APPROVED → LOCKED, by hand (whatever the rules' lock policy): the roster takes no change until reopened. Publishes " +
                "RosterLocked.V1. Every active entry's eligibility is evaluated again and recorded, as at approval. The body is " +
                "optional. " + doorNote + " " + _common)
            .Move(CompetitionsActions.RosterLock, competitionDoor: true, CommonErrors.InvalidRequest, _errors)
            .ValidateRequest<RosterMoveRequest>(CommonErrors.InvalidRequest);

        group.MapPost($"{path}/reopen", (
                    Guid rosterId, ReopenRosterRequest request, HttpContext httpContext, RosterLifecycleHandler handler, RosterReader reader,
                    CancellationToken cancellationToken) =>
                AnswerAsync(reader, httpContext, ifMatch => handler.ReopenAsync(routeOf(httpContext, rosterId), request, ifMatch, cancellationToken)))
            .WithName("ReopenRoster")
            .WithSummary("Reopen a roster")
            .WithDescription(
                "LOCKED → REOPENED, with a reason: entries change again until the roster is submitted. The reason (body " +
                "`{ \"reason\": … }`) " + _reasonText + " " + doorNote + " " + _common)
            .Move(CompetitionsActions.RosterReopen, competitionDoor: true, CommonErrors.ReasonRequired, _errors)
            .ValidateRequest<ReopenRosterRequest>(CommonErrors.ReasonRequired);
    }

    /// <summary>What every move declares: its action and door, <c>If-Match</c>, the <c>ETag</c> and its errors.</summary>
    private static RouteHandlerBuilder Move(
        this RouteHandlerBuilder builder, ActionDefinition action, bool competitionDoor, Error bodyError, Error[] errors) =>
        RostersEndpoints.Door(builder, action, competitionDoor)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ProducesErrors([.. errors, bodyError]);

    /// <summary>Reads <c>If-Match</c>, runs the move and answers the saved roster, or the refusal.</summary>
    private static Task<Results<Ok<RosterResponse>, ProblemHttpResult>> AnswerAsync(
        RosterReader reader,
        HttpContext httpContext,
        Func<IfMatch, Task<(RosterLocation? Location, ProblemHttpResult? Refusal)>> move) =>
        RostersEndpoints.AnswerAsync(reader, httpContext, () =>
            RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed)
                ? move(ifMatch)
                : Task.FromResult<(RosterLocation?, ProblemHttpResult?)>((null, malformed)));
}
