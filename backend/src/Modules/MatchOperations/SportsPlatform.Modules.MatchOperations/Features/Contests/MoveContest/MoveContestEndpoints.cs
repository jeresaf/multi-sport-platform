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
using SportsPlatform.Modules.MatchOperations.Features.Contests.GetContest;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ChangeContestStatus;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.MoveContest;

/// <summary><c>POST /api/admin/v1/contests/{contestId}/{delay|interrupt|resume|suspend|abandon|end|reopen}</c> (S11 D13).</summary>
internal static class MoveContestEndpoints
{
    private const string _reason =
        " Kept with `reason` (1–500 characters, never public, no personal data) and `publicNote` (up to 200, what fans may read).";

    private const string _shared =
        " Any other status is 409 CONTEST_STATUS_INVALID. A cancelled edition takes no move (FIXTURE_EDITION_STATUS_INVALID). Send " +
        "`If-Match` from the last read to get 409 CONTEST_CONCURRENCY_CONFLICT if the contest changed since. Answers the contest as GET does.";

    private const string _archived = " Nor does an archived competition (FIXTURE_COMPETITION_ARCHIVED).";

    public static void Map(IEndpointRouteBuilder contest)
    {
        MapWithReason(
            contest, "/delay", ContestMove.Delay, MatchOperationsActions.ContestDelay, "DelayContest", "Delay a contest",
            "NOT_STARTED → DELAYED: it starts later than planned, its schedule unchanged. To give it another time, postpone it first.");
        MapWithReason(
            contest, "/interrupt", ContestMove.Interrupt, MatchOperationsActions.ContestInterrupt, "InterruptContest", "Interrupt a contest",
            "LIVE → INTERRUPTED: play stops and is expected to go on.");
        MapWithoutReason(
            contest, "/resume", ContestMove.Resume, MatchOperationsActions.ContestResume, "ResumeContest", "Resume a contest",
            "INTERRUPTED or SUSPENDED → LIVE.");
        MapWithReason(
            contest, "/suspend", ContestMove.Suspend, MatchOperationsActions.ContestSuspend, "SuspendContest", "Suspend a contest",
            "INTERRUPTED → SUSPENDED: it isn't known when play goes on.");
        MapWithReason(
            contest, "/abandon", ContestMove.Abandon, MatchOperationsActions.ContestAbandon, "AbandonContest", "Abandon a contest",
            "LIVE, INTERRUPTED or SUSPENDED → ABANDONED, for good: it isn't played on, and has no `endedAt`.");
        MapWithoutReason(
            contest, "/end", ContestMove.End, MatchOperationsActions.ContestEnd, "EndContest", "End a contest",
            "LIVE → ENDED, which sets `endedAt`.");
        MapWithReason(
            contest, "/reopen", ContestMove.Reopen, MatchOperationsActions.ContestReopen, "ReopenContest", "Reopen a contest",
            "ENDED → LIVE, for example when it was ended by mistake: `endedAt` is null again, and what its start fixed stays. One without " +
            "`startedAt` was never played here and is refused as any other status.");
    }

    private static void MapWithReason(
        IEndpointRouteBuilder contest, string route, ContestMove move, ActionDefinition action, string name, string summary, string description) =>
        Describe(
            contest.MapPost(
                route,
                (Guid contestId, [FromBody] JsonElement body, MoveContestHandler handler, GetContestHandler read, IOptions<HttpJsonOptions> json,
                    HttpContext httpContext, CancellationToken cancellationToken) =>
                    HandleWithReasonAsync(contestId, move, body, handler, read, json.Value, httpContext, cancellationToken)),
            move, action, name, summary, description + _reason)
            .AcceptsStrictJson<ChangeContestStatusRequest>()
            .ProducesErrors(CommonErrors.ReasonRequired);

    private static void MapWithoutReason(
        IEndpointRouteBuilder contest, string route, ContestMove move, ActionDefinition action, string name, string summary, string description) =>
        Describe(
            contest.MapPost(
                route,
                (Guid contestId, MoveContestHandler handler, GetContestHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                    HandleAsync(contestId, move, request: null, handler, read, httpContext, cancellationToken)),
            move, action, name, summary, description);

    private static RouteHandlerBuilder Describe(
        RouteHandlerBuilder route, ContestMove move, ActionDefinition action, string name, string summary, string description)
    {
        var refusesArchived = move is ContestMove.Delay or ContestMove.Reopen;
        route
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description + _shared + (refusesArchived ? _archived : string.Empty))
            .RequireAction(action)
            .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ProducesErrors(
                CommonErrors.InvalidRequest, MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureEditionStatusInvalid,
                MatchOperationsErrors.ContestConcurrencyConflict, MatchOperationsErrors.ContestStatusInvalid);
        return refusesArchived ? route.ProducesErrors(MatchOperationsErrors.FixtureCompetitionArchived) : route;
    }

    private static async Task<Results<Ok<ContestResponse>, ProblemHttpResult>> HandleWithReasonAsync(
        Guid contestId,
        ContestMove move,
        JsonElement body,
        MoveContestHandler handler,
        GetContestHandler read,
        HttpJsonOptions json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!StrictJsonBody.TryRead<ChangeContestStatusRequest>(
                body, json.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        return await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid
            ? invalid
            : await HandleAsync(contestId, move, request, handler, read, httpContext, cancellationToken);
    }

    private static async Task<Results<Ok<ContestResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId,
        ContestMove move,
        ChangeContestStatusRequest? request,
        MoveContestHandler handler,
        GetContestHandler read,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        var moved = await handler.HandleAsync(contestId, move, request, ifMatch, cancellationToken);
        if (moved.IsFailure)
        {
            return moved.Error.ToProblem();
        }

        // Committed: a client hanging up now changes nothing.
        var changed = await read.HandleAsync(contestId, CancellationToken.None);
        changed.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(changed.Value);
    }
}
