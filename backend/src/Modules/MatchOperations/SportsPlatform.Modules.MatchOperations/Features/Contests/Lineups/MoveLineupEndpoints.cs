using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary><c>POST /api/admin/v1/contests/{contestId}/lineups/{home|away}/{submit|approve|return|late-change}</c> (S11 D8): one action each.</summary>
internal static class MoveLineupEndpoints
{
    private const string _common =
        "Any other move is 409 LINEUP_STATUS_INVALID. Send `version` or `If-Match` from the last read: without either, or with an old " +
        "one, it is 409 LINEUP_CONCURRENCY_CONFLICT. 409 too: LINEUP_TEAM_UNDECIDED, and CONTEST_STATUS_INVALID when the contest has " +
        "started, is over, postponed or cancelled. An archived competition (FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition " +
        "(FIXTURE_EDITION_STATUS_INVALID) take no change. Answers the lineup as GET does.";

    private static readonly Error[] _errors =
    [
        MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived, MatchOperationsErrors.FixtureEditionStatusInvalid,
        MatchOperationsErrors.ContestStatusInvalid, MatchOperationsErrors.LineupTeamUndecided, MatchOperationsErrors.LineupConcurrencyConflict,
        MatchOperationsErrors.LineupStatusInvalid,
    ];

    public static void Map(IEndpointRouteBuilder contest)
    {
        contest.MapPost(LineupRoutes.OfSide + "/submit", (
                    Guid contestId, string side, SubmitLineupRequest? request, MoveLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
                AnswerAsync(httpContext, ifMatch => handler.SubmitAsync(contestId, LineupRoutes.SideOf(side), request, ifMatch, cancellationToken)))
            .WithName("SubmitContestLineup")
            .WithSummary("Submit a side's lineup")
            .WithDescription(
                "DRAFT → SUBMITTED, or straight to APPROVED when the rules don't ask for approval (`lineup.requires_approval`). The whole " +
                "lineup is checked on the contest's day: 422 LINEUP_INVALID lists in `errors` everything GET answers as `problems`. " +
                "LINEUP_SHORT (fewer starters than the rules' number, but enough for the sport) passes with `shortConfirmed: true`. " +
                "Keeps the selection as the lineup's next `revision`. " + _common)
            .Move(MatchOperationsActions.LineupSubmit, CommonErrors.InvalidRequest, [.. _errors, MatchOperationsErrors.LineupInvalid])
            .ValidateRequest<SubmitLineupRequest>(CommonErrors.InvalidRequest);

        contest.MapPost(LineupRoutes.OfSide + "/approve", (
                    Guid contestId, string side, ApproveLineupRequest? request, MoveLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
                AnswerAsync(httpContext, ifMatch => handler.ApproveAsync(contestId, LineupRoutes.SideOf(side), request, ifMatch, cancellationToken)))
            .WithName("ApproveContestLineup")
            .WithSummary("Approve a side's lineup")
            .WithDescription(
                "SUBMITTED → APPROVED. The lineup is checked again, as at submission (422 LINEUP_INVALID); a short team confirmed then " +
                "needs no other word, one that became short since is refused. " + _common)
            .Move(MatchOperationsActions.LineupApprove, CommonErrors.InvalidRequest, [.. _errors, MatchOperationsErrors.LineupInvalid])
            .ValidateRequest<ApproveLineupRequest>(CommonErrors.InvalidRequest);

        contest.MapPost(LineupRoutes.OfSide + "/return", (
                    Guid contestId, string side, ReturnLineupRequest request, MoveLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
                AnswerAsync(httpContext, ifMatch => handler.ReturnAsync(contestId, LineupRoutes.SideOf(side), request, ifMatch, cancellationToken)))
            .WithName("ReturnContestLineup")
            .WithSummary("Return a side's lineup to draft")
            .WithDescription(
                "SUBMITTED or APPROVED → DRAFT, with its `reason` (1–500 characters, kept permanently, no personal data). The selection " +
                "stays, to be changed and submitted again. " + _common)
            .Move(MatchOperationsActions.LineupReturn, CommonErrors.ReasonRequired, [.. _errors, CommonErrors.InvalidRequest])
            .ValidateRequest<ReturnLineupRequest>(CommonErrors.InvalidRequest);

        contest.MapPost(LineupRoutes.OfSide + "/late-change", (
                    Guid contestId, string side, LateLineupChangeRequest request, MoveLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
                AnswerAsync(httpContext, ifMatch => handler.ChangeLateAsync(contestId, LineupRoutes.SideOf(side), request, ifMatch, cancellationToken)))
            .WithName("ChangeContestLineupLate")
            .WithSummary("Change an approved lineup before the start")
            .WithDescription(
                "Replaces an APPROVED lineup's whole selection (`starters`, `bench` and `staff`, as a save takes them) with its `reason` " +
                "(1–500 characters, kept permanently, no personal data). It is checked as at submission: 422 LINEUP_INVALID lists every " +
                "problem in `errors`, and a short team needs `shortConfirmed: true` again. It stays APPROVED, whatever the rules say " +
                "about approval, and is the next `revision`; the earlier ones are kept. Sending the selection it has, if " +
                "it still passes, changes nothing, unless a short team is confirmed for the first time or a player has a new roster entry. " + _common)
            .Move(MatchOperationsActions.LineupLateChange, CommonErrors.ReasonRequired, [.. _errors, CommonErrors.InvalidRequest, MatchOperationsErrors.LineupInvalid])
            .ValidateRequest<LateLineupChangeRequest>(CommonErrors.InvalidRequest);
    }

    private static RouteHandlerBuilder Move(this RouteHandlerBuilder builder, ActionDefinition action, Error bodyError, Error[] errors) => builder
        .RequireAction(action)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ProducesErrors([.. errors, bodyError]);

    private static async Task<Results<Ok<ContestLineupResponse>, ProblemHttpResult>> AnswerAsync(
        HttpContext httpContext, Func<IfMatch, Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)>> move)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        var (lineup, refusal) = await move(ifMatch);
        if (refusal is not null)
        {
            return refusal;
        }

        lineup!.SetETag(httpContext.Response);
        return TypedResults.Ok(lineup);
    }
}
