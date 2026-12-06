using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.GetPlayerMembership;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;

internal static class CreatePlayerMembershipEndpoint
{
    public static void Map(IEndpointRouteBuilder memberships) => memberships
        .MapPost("", HandleAsync)
        .WithName("CreatePlayerMembership")
        .WithSummary("Add a player to a team")
        .WithDescription(
            "Adds the person to the team from `startDate` (the tenant's today when left out; a later day is " +
            "PLAYER_MEMBERSHIP_START_IN_FUTURE). The team must be the tenant's (else PLAYER_MEMBERSHIP_TEAM_NOT_FOUND) and, " +
            "for a current membership, not disbanded or archived (PLAYER_MEMBERSHIP_TEAM_UNAVAILABLE); the person ACTIVE " +
            "(PLAYER_MEMBERSHIP_PERSON_UNAVAILABLE) with an ACTIVE athlete profile for the team's variant " +
            "(PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED). `position` is a position code of the variant " +
            "(PLAYER_MEMBERSHIP_POSITION_UNKNOWN); `shirtNumber` one to three digits, compared exactly: one another open " +
            "member of the team wears is PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN or, when the tenant's team rules allow it, " +
            "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED until `shirtNumberReviewed` is sent (both with `heldBy`). A membership of the person in " +
            "this team whose dates overlap these, open or ended, loan or not, is PLAYER_MEMBERSHIP_EXISTS with `current`; one " +
            "ended as ADDED_IN_ERROR counts in no rule. Unless the tenant's team rules allow several, a person holds one " +
            "open membership per variant and, besides it, one open loan (`isLoan`): a membership with the same loan flag whose dates overlap is PLAYER_MEMBERSHIP_CONFLICT " +
            "with `current`. Send `endCurrent` with that membership's id and an end reason to end it the day before " +
            "`startDate` in the same step (a move; `startDate` must then be after its start, else " +
            "PLAYER_MEMBERSHIP_DATES_INVALID; ending it needs player_membership.end at its team too, else AUTH_FORBIDDEN, " +
            "so a team manager moves a player only from a team they also manage); an `endCurrent` with nothing in the way is " +
            "PLAYER_MEMBERSHIP_END_CURRENT_INVALID. A past membership also sends `endDate` (on or after `startDate`, not " +
            "after today, else PLAYER_MEMBERSHIP_DATES_INVALID) and `endReason`: it is stored ENDED, needs only that the " +
            "team and the person exist (whatever their status), and its dates count in the rule above; it takes no " +
            "`endCurrent`, so a conflict on it is resolved by ending or correcting the other membership first. `endNote` and `endCurrent.note` are needed with OTHER " +
            "and are kept permanently: don't include personal data. Answers the membership as GET …/{membershipId} does.")
        .RequireAction(TeamOperationsActions.PlayerMembershipCreate)
        .ValidateRequest<CreatePlayerMembershipRequest>(CommonErrors.InvalidRequest)
        .ReturnsETag()
        .ProducesErrors(
            TeamOperationsErrors.PlayerMembershipStartInFuture, TeamOperationsErrors.PlayerMembershipDatesInvalid,
            TeamOperationsErrors.PlayerMembershipTeamNotFound, TeamOperationsErrors.PlayerMembershipTeamUnavailable,
            TeamOperationsErrors.PlayerMembershipPersonUnavailable, TeamOperationsErrors.PlayerMembershipAthleteProfileRequired,
            TeamOperationsErrors.PlayerMembershipPositionUnknown, TeamOperationsErrors.PlayerMembershipExists,
            TeamOperationsErrors.PlayerMembershipConflict, TeamOperationsErrors.PlayerMembershipEndCurrentInvalid,
            TeamOperationsErrors.PlayerMembershipShirtNumberTaken, TeamOperationsErrors.PlayerMembershipShirtNumberReviewRequired,
            TeamOperationsErrors.PlayerMembershipConcurrencyConflict)
        .ProducesProblem<PlayerMembershipConflictProblem>(StatusCodes.Status409Conflict)
        .ProducesProblem<PlayerMembershipConflictProblem>(StatusCodes.Status422UnprocessableEntity);

    private static async Task<Results<Created<PlayerMembershipResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        CreatePlayerMembershipRequest request,
        CreatePlayerMembershipHandler handler,
        GetPlayerMembershipHandler read,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var (membershipId, refusal) = await handler.HandleAsync(teamId, request, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        // Saved and committed: the read is not cancelled with the request.
        var membership = await read.HandleAsync(teamId, membershipId!.Value, CancellationToken.None);
        membership.Value.SetETag(response);
        return TypedResults.Created(PlayerMembershipsEndpoints.PathOf(teamId, membershipId.Value), membership.Value);
    }
}
