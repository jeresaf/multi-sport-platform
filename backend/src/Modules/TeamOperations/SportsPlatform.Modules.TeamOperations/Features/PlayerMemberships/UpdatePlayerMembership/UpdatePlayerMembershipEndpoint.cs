using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.GetPlayerMembership;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.UpdatePlayerMembership;

/// <summary><c>PUT …/player-memberships/{membershipId}</c> (S08 D9).</summary>
internal static class UpdatePlayerMembershipEndpoint
{
    public static void Map(IEndpointRouteBuilder memberships) => memberships
        .MapPut("/{membershipId:guid}", HandleAsync)
        .WithName("UpdatePlayerMembership")
        .WithSummary("Correct a player membership")
        .WithDescription(
            "Replaces an open (ACTIVE or SUSPENDED) membership's `startDate` (required), `position` and `shirtNumber` " +
            "(left out: cleared); an ENDED membership is PLAYER_MEMBERSHIP_STATUS_INVALID, and the loan flag never changes " +
            "(end the membership and add another). `startDate` is not after today (PLAYER_MEMBERSHIP_START_IN_FUTURE); a " +
            "changed start is checked against the person's other memberships as on create: one in this team whose dates " +
            "overlap is PLAYER_MEMBERSHIP_EXISTS with `current`, and, unless the tenant's team rules allow several, one in " +
            "the variant with the same loan flag is PLAYER_MEMBERSHIP_CONFLICT with `current` (no `endCurrent` here). A " +
            "changed `position` must be the variant's (PLAYER_MEMBERSHIP_POSITION_UNKNOWN). A changed `shirtNumber` that " +
            "another open member wears is PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN, or, when the team rules allow it, " +
            "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED until `shirtNumberReviewed` is sent (both with `heldBy`). What " +
            "didn't change isn't checked again. A membership of another team is PLAYER_MEMBERSHIP_NOT_FOUND here. Send " +
            "`version` or `If-Match` from the last read to get 409 PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT if the " +
            "membership changed since. Answers the membership as GET …/{membershipId} does.")
        .RequireAction(TeamOperationsActions.PlayerMembershipUpdate)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ValidateRequest<UpdatePlayerMembershipRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            TeamOperationsErrors.PlayerMembershipNotFound, TeamOperationsErrors.PlayerMembershipStatusInvalid,
            TeamOperationsErrors.PlayerMembershipConcurrencyConflict, TeamOperationsErrors.PlayerMembershipStartInFuture,
            TeamOperationsErrors.PlayerMembershipPositionUnknown, TeamOperationsErrors.PlayerMembershipExists,
            TeamOperationsErrors.PlayerMembershipConflict, TeamOperationsErrors.PlayerMembershipShirtNumberTaken,
            TeamOperationsErrors.PlayerMembershipShirtNumberReviewRequired)
        .ProducesProblem<PlayerMembershipConflictProblem>(StatusCodes.Status409Conflict)
        .ProducesProblem<PlayerMembershipConflictProblem>(StatusCodes.Status422UnprocessableEntity);

    private static async Task<Results<Ok<PlayerMembershipResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        Guid membershipId,
        UpdatePlayerMembershipRequest request,
        UpdatePlayerMembershipHandler handler,
        GetPlayerMembershipHandler read,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (await handler.HandleAsync(teamId, membershipId, request, ifMatch, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // Saved and committed: the read is not cancelled with the request.
        var membership = await read.HandleAsync(teamId, membershipId, CancellationToken.None);
        membership.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(membership.Value);
    }
}
