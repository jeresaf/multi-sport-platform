using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.TeamOperations;

/// <summary>The Team Operations module's expected failures; exported to docs/generated/errors.md by the CLI.</summary>
public static class TeamOperationsErrors
{
    public static readonly Error PlayerMembershipConcurrencyConflict = new(
        "PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT", "The membership was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error PlayerMembershipNotFound = new(
        "PLAYER_MEMBERSHIP_NOT_FOUND", "The team has no such membership.", ErrorKind.NotFound);

    public static readonly Error PlayerMembershipTeamNotFound = new(
        "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND", "The team was not found.", ErrorKind.NotFound);

    public static readonly Error PlayerMembershipPersonNotFound = new(
        "PLAYER_MEMBERSHIP_PERSON_NOT_FOUND", "The person was not found.", ErrorKind.NotFound);

    public static readonly Error PlayerMembershipTeamUnavailable = new(
        "PLAYER_MEMBERSHIP_TEAM_UNAVAILABLE", "The team is disbanded or archived: it takes no new members.", ErrorKind.Conflict);

    public static readonly Error PlayerMembershipPersonUnavailable = new(
        "PLAYER_MEMBERSHIP_PERSON_UNAVAILABLE",
        "The person isn't in the registry, or isn't active: only an active person joins a team.",
        ErrorKind.Unprocessable);

    public static readonly Error PlayerMembershipAthleteProfileRequired = new(
        "PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED",
        "The person needs an active athlete profile for the team's sport first.",
        ErrorKind.Unprocessable);

    public static readonly Error PlayerMembershipStartInFuture = new(
        "PLAYER_MEMBERSHIP_START_IN_FUTURE", "A membership can't start after today (the tenant's date).", ErrorKind.Unprocessable);

    public static readonly Error PlayerMembershipDatesInvalid = new(
        "PLAYER_MEMBERSHIP_DATES_INVALID",
        "The dates are out of order: a membership ends on or after its start and not after today, and a move starts after the current membership began.",
        ErrorKind.Unprocessable);

    public static readonly Error PlayerMembershipPositionUnknown = new(
        "PLAYER_MEMBERSHIP_POSITION_UNKNOWN", "The position isn't one of the team's sport.", ErrorKind.Unprocessable);

    public static readonly Error PlayerMembershipExists = new(
        "PLAYER_MEMBERSHIP_EXISTS",
        "The person is, or was over these dates, a member of this team: one person's memberships in one team never share a day.",
        ErrorKind.Conflict);

    public static readonly Error PlayerMembershipConflict = new(
        "PLAYER_MEMBERSHIP_CONFLICT",
        "The person has another membership in this sport over these dates (see current): an open one can be ended with this one by sending endCurrent; an ended one or a past membership's clash needs the other membership corrected first.",
        ErrorKind.Conflict);

    public static readonly Error PlayerMembershipEndCurrentInvalid = new(
        "PLAYER_MEMBERSHIP_END_CURRENT_INVALID",
        "endCurrent names no membership in the way of this one: send it only with the membership a conflict named.",
        ErrorKind.Unprocessable);

    public static readonly Error PlayerMembershipShirtNumberTaken = new(
        "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN", "Another member of the team wears this number.", ErrorKind.Conflict);

    public static readonly Error PlayerMembershipShirtNumberReviewRequired = new(
        "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED",
        "Another member of the team wears this number (see heldBy): the tenant's team rules allow it once you confirm with shirtNumberReviewed.",
        ErrorKind.Unprocessable);

    public static readonly Error PlayerMembershipStatusInvalid = new(
        "PLAYER_MEMBERSHIP_STATUS_INVALID", "The membership's current status doesn't allow this change.", ErrorKind.Conflict);

    public static readonly Error StaffAssignmentConcurrencyConflict = new(
        "STAFF_ASSIGNMENT_CONCURRENCY_CONFLICT", "The staff assignment was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error StaffAssignmentNotFound = new(
        "STAFF_ASSIGNMENT_NOT_FOUND", "The team has no such staff assignment.", ErrorKind.NotFound);

    public static readonly Error StaffAssignmentTeamNotFound = new(
        "STAFF_ASSIGNMENT_TEAM_NOT_FOUND", "The team was not found.", ErrorKind.NotFound);

    public static readonly Error StaffAssignmentPersonNotFound = new(
        "STAFF_ASSIGNMENT_PERSON_NOT_FOUND", "The person was not found.", ErrorKind.NotFound);

    public static readonly Error StaffAssignmentTeamUnavailable = new(
        "STAFF_ASSIGNMENT_TEAM_UNAVAILABLE", "The team is disbanded or archived: it takes no new staff.", ErrorKind.Conflict);

    public static readonly Error StaffAssignmentPersonUnavailable = new(
        "STAFF_ASSIGNMENT_PERSON_UNAVAILABLE",
        "The person isn't in the registry, or isn't active: only an active person joins a team's staff.",
        ErrorKind.Unprocessable);

    public static readonly Error StaffAssignmentCapabilityRequired = new(
        "STAFF_ASSIGNMENT_CAPABILITY_REQUIRED",
        "The person needs an active staff profile with a capability for this role in the team's sport first.",
        ErrorKind.Unprocessable);

    public static readonly Error StaffAssignmentRoleUnknown = new(
        "STAFF_ASSIGNMENT_ROLE_UNKNOWN", "The role isn't a staff role of the team's sport.", ErrorKind.Unprocessable);

    public static readonly Error StaffAssignmentStartInFuture = new(
        "STAFF_ASSIGNMENT_START_IN_FUTURE", "An assignment can't start after today (the tenant's date).", ErrorKind.Unprocessable);

    public static readonly Error StaffAssignmentDatesInvalid = new(
        "STAFF_ASSIGNMENT_DATES_INVALID",
        "The dates are out of order: an assignment ends on or after its start and not after today.",
        ErrorKind.Unprocessable);

    public static readonly Error StaffAssignmentExists = new(
        "STAFF_ASSIGNMENT_EXISTS",
        "The person holds, or held over these dates, this role in this team (see current): one person's assignments to one role in one team never share a day.",
        ErrorKind.Conflict);

    public static readonly Error StaffAssignmentStatusInvalid = new(
        "STAFF_ASSIGNMENT_STATUS_INVALID", "The assignment's current status doesn't allow this change.", ErrorKind.Conflict);

    public static readonly Error TeamPolicyConcurrencyConflict = new(
        "TEAM_POLICY_CONCURRENCY_CONFLICT", "The team rules were changed by someone else. Reload and try again.", ErrorKind.Conflict);
}
