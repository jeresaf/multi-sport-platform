using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>
/// <c>/api/admin/v1/teams/{teamId}/contests/{contestId}/lineup</c> (S11 D9), the team's door, scoped by <c>TEAM</c>: read, pick,
/// save and submit. Approving, returning, late changes and the history are at the contest's door only.
/// </summary>
internal static class TeamLineupEndpoints
{
    private const string _teamIdRouteValue = "teamId";

    private const string _notFound = "A contest the team isn't in, that isn't published, or an unknown one, is CONTEST_NOT_FOUND.";

    private static readonly Error[] _changeErrors =
    [
        CommonErrors.InvalidRequest, MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
        MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestStatusInvalid,
        MatchOperationsErrors.LineupConcurrencyConflict, MatchOperationsErrors.LineupStatusInvalid, MatchOperationsErrors.LineupInvalid,
    ];

    public static void Map(IEndpointRouteBuilder admin)
    {
        var lineup = admin.MapGroup($"/teams/{{{_teamIdRouteValue}:guid}}/contests/{{contestId:guid}}/lineup").WithTags("Contests");

        lineup.MapGet("", (Guid teamId, Guid contestId, TeamLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
                AnswerAsync(httpContext, handler.GetAsync(teamId, contestId, cancellationToken)))
            .WithName("GetTeamLineup")
            .WithSummary("Get the team's lineup for a contest")
            .WithDescription(
                "The team's own `lineup` for a published contest, as GET …/contests/{contestId}/lineups/{side} answers it; its `version` " +
                "is also the `ETag`. `returnReason` is why the competition sent it back to DRAFT, null once it is submitted again. " +
                "`opponent.submitted` says whether the other side's lineup is in. `opponent.lineup` is null until the contest has " +
                "started, and stays null when that lineup wasn't approved by then. " + _notFound + " Available while the tenant is read-only.")
            .AtTeam(MatchOperationsActions.LineupRead)
            .ReturnsETag()
            .ProducesErrors(MatchOperationsErrors.ContestNotFound);

        lineup.MapGet("/candidates", async Task<Results<Ok<LineupCandidatesResponse>, ProblemHttpResult>> (
                Guid teamId, Guid contestId, TeamLineupHandler handler, CancellationToken cancellationToken) =>
            {
                var result = await handler.CandidatesAsync(teamId, contestId, cancellationToken);
                return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
            })
            .WithName("ListTeamLineupCandidates")
            .WithSummary("List whom the team can pick")
            .WithDescription(
                "As GET …/contests/{contestId}/lineups/{side}/candidates, for the team's side. 409 CONTEST_STATUS_INVALID when the contest " +
                "has started, is over, postponed or cancelled. " + _notFound)
            .AtTeam(MatchOperationsActions.LineupCandidates)
            .ProducesErrors(MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.ContestStatusInvalid);

        lineup.MapPut("", (
                    Guid teamId, Guid contestId, SaveLineupRequest request, TeamLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
                ChangeAsync(httpContext, ifMatch => handler.SaveAsync(teamId, contestId, request, ifMatch, cancellationToken)))
            .WithName("SaveTeamLineup")
            .WithSummary("Save the team's lineup")
            .WithDescription(
                "Replaces the team's draft, or creates it, with the body, checks and errors of PUT …/contests/{contestId}/lineups/{side}: " +
                "once there is a lineup, `version` or `If-Match` is required. Answers as GET does. " + _notFound)
            .AtTeam(MatchOperationsActions.LineupUpdate)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<SaveLineupRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(_changeErrors);

        lineup.MapPost("/submit", (
                    Guid teamId, Guid contestId, SubmitLineupRequest? request, TeamLineupHandler handler, HttpContext httpContext, CancellationToken cancellationToken) =>
                ChangeAsync(httpContext, ifMatch => handler.SubmitAsync(teamId, contestId, request, ifMatch, cancellationToken)))
            .WithName("SubmitTeamLineup")
            .WithSummary("Submit the team's lineup")
            .WithDescription(
                "DRAFT → SUBMITTED, or straight to APPROVED when the rules don't ask for approval, with the body, checks and errors of " +
                "POST …/contests/{contestId}/lineups/{side}/submit: `version` or `If-Match` is required, and a short team needs " +
                "`shortConfirmed: true`. From then on only the competition's side changes it. Answers as GET does. " + _notFound)
            .AtTeam(MatchOperationsActions.LineupSubmit)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<SubmitLineupRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(_changeErrors);
    }

    private static RouteHandlerBuilder AtTeam(this RouteHandlerBuilder builder, ActionDefinition action) =>
        builder.RequireAction(action).ScopedBy(AssignmentScope.Team, _teamIdRouteValue);

    private static async Task<Results<Ok<TeamLineupResponse>, ProblemHttpResult>> ChangeAsync(
        HttpContext httpContext, Func<IfMatch, Task<(TeamLineupResponse? Lineup, ProblemHttpResult? Refusal)>> change) =>
        RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed)
            ? await AnswerAsync(httpContext, change(ifMatch))
            : malformed;

    private static async Task<Results<Ok<TeamLineupResponse>, ProblemHttpResult>> AnswerAsync(
        HttpContext httpContext, Task<(TeamLineupResponse? Lineup, ProblemHttpResult? Refusal)> answer)
    {
        var (lineup, refusal) = await answer;
        if (refusal is not null)
        {
            return refusal;
        }

        lineup!.Lineup.SetETag(httpContext.Response);
        return TypedResults.Ok(lineup);
    }
}
