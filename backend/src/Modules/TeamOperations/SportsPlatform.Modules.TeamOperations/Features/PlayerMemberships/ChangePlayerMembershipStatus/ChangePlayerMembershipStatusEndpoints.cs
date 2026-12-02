using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.GetPlayerMembership;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ChangePlayerMembershipStatus;

/// <summary><c>POST …/player-memberships/{membershipId}/{suspend|reinstate|end}</c> (S08 D5): one action each.</summary>
internal static class ChangePlayerMembershipStatusEndpoints
{
    private const string _common =
        "A membership of another team is PLAYER_MEMBERSHIP_NOT_FOUND here; any other move is PLAYER_MEMBERSHIP_STATUS_INVALID. " +
        "Send `version` or `If-Match` from the last read to get 409 PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT if the " +
        "membership changed since. Answers the membership as GET …/{membershipId} does.";

    private const string _keptNote = "is kept permanently in the history and the audit trail: don't include personal data.";

    private static readonly Error[] _errors =
    [
        TeamOperationsErrors.PlayerMembershipNotFound, TeamOperationsErrors.PlayerMembershipStatusInvalid,
        TeamOperationsErrors.PlayerMembershipConcurrencyConflict,
    ];

    public static void Map(IEndpointRouteBuilder memberships)
    {
        memberships
            .MapPost("/{membershipId:guid}/suspend", (
                    Guid teamId, Guid membershipId, SuspendPlayerMembershipRequest request, ChangePlayerMembershipStatusHandler handler,
                    GetPlayerMembershipHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                HandleAsync(teamId, membershipId, read, httpContext,
                    ifMatch => handler.SuspendAsync(teamId, membershipId, request, ifMatch, cancellationToken)))
            .WithName("SuspendPlayerMembership")
            .WithSummary("Suspend a player membership")
            .WithDescription(
                "ACTIVE → SUSPENDED, with a reason (body `{ \"reason\": … }`, required). The player stays a member: the " +
                $"membership keeps its days, its shirt number and its place in the membership rules. The reason {_keptNote} {_common}")
            .RequireAction(TeamOperationsActions.PlayerMembershipSuspend)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<SuspendPlayerMembershipRequest>(CommonErrors.ReasonRequired)
            .ProducesErrors(_errors);

        memberships
            .MapPost("/{membershipId:guid}/reinstate", (
                    Guid teamId, Guid membershipId, ReinstatePlayerMembershipRequest? request, ChangePlayerMembershipStatusHandler handler,
                    GetPlayerMembershipHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                HandleAsync(teamId, membershipId, read, httpContext,
                    ifMatch => handler.ReinstateAsync(teamId, membershipId, request, ifMatch, cancellationToken)))
            .WithName("ReinstatePlayerMembership")
            .WithSummary("Reinstate a suspended player membership")
            .WithDescription($"SUSPENDED → ACTIVE. The body is optional; its `reason`, when sent, {_keptNote} {_common}")
            .RequireAction(TeamOperationsActions.PlayerMembershipReinstate)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<ReinstatePlayerMembershipRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(_errors);

        memberships
            .MapPost("/{membershipId:guid}/end", (
                    Guid teamId, Guid membershipId, EndPlayerMembershipRequest request, ChangePlayerMembershipStatusHandler handler,
                    GetPlayerMembershipHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                HandleAsync(teamId, membershipId, read, httpContext,
                    ifMatch => handler.EndAsync(teamId, membershipId, request, ifMatch, cancellationToken)))
            .WithName("EndPlayerMembership")
            .WithSummary("End a player membership")
            .WithDescription(
                "ACTIVE or SUSPENDED → ENDED (final). `endReason` is RELEASED, TRANSFERRED_OUT, CONTRACT_EXPIRED, RETIRED, " +
                "LOAN_RETURNED, OTHER or ADDED_IN_ERROR; `endDate` is the last day as a member (the tenant's today when left " +
                "out), on or after the start and not after today, else PLAYER_MEMBERSHIP_DATES_INVALID. Nothing is deleted: a " +
                "membership added by mistake is ended with ADDED_IN_ERROR, which keeps it in the history but leaves it out of " +
                "every membership rule and of the members on a day, so the corrected membership can cover the same days; an ENDED " +
                "membership (a past one recorded by mistake) takes ADDED_IN_ERROR too, keeping its last day (another `endDate` is " +
                "PLAYER_MEMBERSHIP_DATES_INVALID); any other end of an ENDED or void membership is PLAYER_MEMBERSHIP_STATUS_INVALID. To make a loan permanent, end it with " +
                "LOAN_RETURNED and add a new membership from the next day. `note` is needed with OTHER and " +
                $"{_keptNote} {_common}")
            .RequireAction(TeamOperationsActions.PlayerMembershipEnd)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<EndPlayerMembershipRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors([.. _errors, TeamOperationsErrors.PlayerMembershipDatesInvalid]);
    }

    private static async Task<Results<Ok<PlayerMembershipResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        Guid membershipId,
        GetPlayerMembershipHandler read,
        HttpContext httpContext,
        Func<IfMatch, Task<ProblemHttpResult?>> change)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (await change(ifMatch) is { } refusal)
        {
            return refusal;
        }

        // Saved: the read is not cancelled with the request.
        var membership = await read.HandleAsync(teamId, membershipId, CancellationToken.None);
        membership.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(membership.Value);
    }
}
