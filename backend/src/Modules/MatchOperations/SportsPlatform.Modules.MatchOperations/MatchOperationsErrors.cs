using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>The Match Operations module's expected failures; exported to docs/generated/errors.md by the CLI.</summary>
public static class MatchOperationsErrors
{
    public static readonly Error ContestCheckNotOverridable = new(
        "CONTEST_CHECK_NOT_OVERRIDABLE", "Only a readiness check that fails now, and that the rules ask for, can be overridden.",
        ErrorKind.Unprocessable);

    public static readonly Error ContestConcurrencyConflict = new(
        "CONTEST_CONCURRENCY_CONFLICT", "The fixture was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error ContestNotFound = new(
        "CONTEST_NOT_FOUND", "The fixture was not found.", ErrorKind.NotFound);

    public static readonly Error ContestNotReady = new(
        "CONTEST_NOT_READY", "Something is still missing before the fixture can start. See its readiness.", ErrorKind.Conflict);

    public static readonly Error ContestStartTooEarly = new(
        "CONTEST_START_TOO_EARLY", "A fixture can't start before its scheduled day.", ErrorKind.Conflict);

    public static readonly Error ContestStatusInvalid = new(
        "CONTEST_STATUS_INVALID", "The fixture's status doesn't allow this change.", ErrorKind.Conflict);

    public static readonly Error LineupBenchTooMany = new(
        "LINEUP_BENCH_TOO_MANY", "There are more players on the bench than the rules allow.", ErrorKind.Unprocessable);

    public static readonly Error LineupConcurrencyConflict = new(
        "LINEUP_CONCURRENCY_CONFLICT", "The lineup was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error LineupInvalid = new(
        "LINEUP_INVALID", "The lineup can't be accepted as it is. See what is wrong with it.", ErrorKind.Unprocessable);

    public static readonly Error LineupPlayerIneligible = new(
        "LINEUP_PLAYER_INELIGIBLE", "The player isn't eligible on the fixture's day.", ErrorKind.Unprocessable);

    public static readonly Error LineupPlayerNotActive = new(
        "LINEUP_PLAYER_NOT_ACTIVE", "The player's record isn't active.", ErrorKind.Unprocessable);

    public static readonly Error LineupPlayerNotOnRoster = new(
        "LINEUP_PLAYER_NOT_ON_ROSTER", "The player isn't on the team's roster on the fixture's day.", ErrorKind.Unprocessable);

    public static readonly Error LineupPositionCount = new(
        "LINEUP_POSITION_COUNT", "The rules ask for another number of starters in this position.", ErrorKind.Unprocessable);

    public static readonly Error LineupPositionUnknown = new(
        "LINEUP_POSITION_UNKNOWN", "The sport has no such position.", ErrorKind.Unprocessable);

    public static readonly Error LineupRosterNotApproved = new(
        "LINEUP_ROSTER_NOT_APPROVED", "The team's roster isn't approved.", ErrorKind.Unprocessable);

    public static readonly Error LineupShort = new(
        "LINEUP_SHORT", "The team starts short of players. Confirm to go on.", ErrorKind.Unprocessable);

    public static readonly Error LineupSpecialRoleNotOne = new(
        "LINEUP_SPECIAL_ROLE_NOT_ONE", "Exactly one starter must have this special role.", ErrorKind.Unprocessable);

    public static readonly Error LineupSpecialRoleUnknown = new(
        "LINEUP_SPECIAL_ROLE_UNKNOWN", "The sport has no such special role.", ErrorKind.Unprocessable);

    public static readonly Error LineupStaffNotAtTeam = new(
        "LINEUP_STAFF_NOT_AT_TEAM", "This person isn't active staff of the team in that role on the fixture's day.", ErrorKind.Unprocessable);

    public static readonly Error LineupStartersTooFew = new(
        "LINEUP_STARTERS_TOO_FEW", "There are fewer starters than the rules allow.", ErrorKind.Unprocessable);

    public static readonly Error LineupStartersTooMany = new(
        "LINEUP_STARTERS_TOO_MANY", "There are more starters than the rules allow.", ErrorKind.Unprocessable);

    public static readonly Error LineupStatusInvalid = new(
        "LINEUP_STATUS_INVALID", "The lineup's status doesn't allow this change.", ErrorKind.Conflict);

    public static readonly Error LineupTeamUndecided = new(
        "LINEUP_TEAM_UNDECIDED", "The side's team isn't known yet, so it has no lineup.", ErrorKind.Conflict);

    public static readonly Error OfficialAlreadyAssigned = new(
        "OFFICIAL_ALREADY_ASSIGNED", "This person is already an official of this fixture. Remove them first to change their role.", ErrorKind.Conflict);

    public static readonly Error OfficialAssignmentNotFound = new(
        "OFFICIAL_ASSIGNMENT_NOT_FOUND", "The official wasn't found on this fixture.", ErrorKind.NotFound);

    public static readonly Error OfficialAssignmentRemoved = new(
        "OFFICIAL_ASSIGNMENT_REMOVED", "This official was already removed from the fixture.", ErrorKind.Conflict);

    public static readonly Error OfficialConflict = new(
        "OFFICIAL_CONFLICT", "This person officiates another fixture at that time.", ErrorKind.Conflict);

    public static readonly Error OfficialNotQualified = new(
        "OFFICIAL_NOT_QUALIFIED", "The person isn't active, or has no active official profile with this role in this sport.", ErrorKind.Unprocessable);

    public static readonly Error OfficialReviewRequired = new(
        "OFFICIAL_REVIEW_REQUIRED", "Their licence has expired by the fixture's day, or they belong to one of its teams. Review it and confirm.", ErrorKind.Unprocessable);

    public static readonly Error OfficialRoleFull = new(
        "OFFICIAL_ROLE_FULL", "The fixture already has as many officials in this role as the sport allows.", ErrorKind.Conflict);

    public static readonly Error OfficialRoleUnknown = new(
        "OFFICIAL_ROLE_UNKNOWN", "The sport has no such official role.", ErrorKind.Unprocessable);

    public static readonly Error FixtureScheduleUnchanged = new(
        "FIXTURE_SCHEDULE_UNCHANGED", "The fixture already has this time and venue.", ErrorKind.Unprocessable);

    public static readonly Error FixtureConflict = new(
        "FIXTURE_CONFLICT", "Some fixtures clash, and the organisation's fixture rules don't allow it.", ErrorKind.Conflict);

    public static readonly Error FixtureConflictReviewRequired = new(
        "FIXTURE_CONFLICT_REVIEW_REQUIRED", "Some fixtures have conflicts. Review them and confirm.", ErrorKind.Unprocessable);

    public static readonly Error FixtureNotScheduled = new(
        "FIXTURE_NOT_SCHEDULED", "Some fixtures have no date and time yet.", ErrorKind.Unprocessable);

    public static readonly Error FixtureStructureChanged = new(
        "FIXTURE_STRUCTURE_CHANGED", "The edition's published structure isn't the one its fixtures came from. Publish it if it is open, then generate the fixtures again.", ErrorKind.Conflict);

    public static readonly Error FixtureEntrantInvalid = new(
        "FIXTURE_ENTRANT_INVALID", "A fixture needs two different approved entrants of this edition.", ErrorKind.Unprocessable);

    public static readonly Error FixtureNotManual = new(
        "FIXTURE_NOT_MANUAL", "Only a fixture added by hand can be deleted.", ErrorKind.Conflict);

    public static readonly Error FixturePairingInUse = new(
        "FIXTURE_PAIRING_IN_USE", "A pairing takes a replacement only once all its fixtures are cancelled.", ErrorKind.Conflict);

    public static readonly Error FixturePolicyConcurrencyConflict = new(
        "FIXTURE_POLICY_CONCURRENCY_CONFLICT", "The fixture rules were changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error FixtureStageInvalid = new(
        "FIXTURE_STAGE_INVALID", "Extra fixtures can only be added to a league stage.", ErrorKind.Unprocessable);

    public static readonly Error FixtureCompetitionNotFound = new(
        "FIXTURE_COMPETITION_NOT_FOUND", "The competition was not found.", ErrorKind.NotFound);

    public static readonly Error FixtureEditionNotFound = new(
        "FIXTURE_EDITION_NOT_FOUND", "The edition was not found in this competition.", ErrorKind.NotFound);

    public static readonly Error FixtureEditionStatusInvalid = new(
        "FIXTURE_EDITION_STATUS_INVALID", "The edition's status doesn't allow this change to its fixtures.", ErrorKind.Conflict);

    public static readonly Error FixtureCompetitionArchived = new(
        "FIXTURE_COMPETITION_ARCHIVED", "The competition is archived: unarchive it before changing its fixtures.", ErrorKind.Conflict);

    public static readonly Error FixtureStructureNotPublished = new(
        "FIXTURE_STRUCTURE_NOT_PUBLISHED", "The edition has no published structure: publish it first.", ErrorKind.Conflict);

    public static readonly Error FixturePublicationInvalid = new(
        "FIXTURE_PUBLICATION_INVALID", "Whether the fixture is a draft or published doesn't allow this change.", ErrorKind.Conflict);

    public static readonly Error FixtureRoundNotFound = new(
        "FIXTURE_ROUND_NOT_FOUND", "The edition's published structure has no such stage, round or pairing.", ErrorKind.Unprocessable);

    public static readonly Error FixtureTeamNotFound = new(
        "FIXTURE_TEAM_NOT_FOUND", "The team was not found.", ErrorKind.NotFound);

    public static readonly Error FixtureTimeInvalid = new(
        "FIXTURE_TIME_INVALID", "That time doesn't exist on that day in the fixture's time zone.", ErrorKind.Unprocessable);

    public static readonly Error FixtureVenueNotFound = new(
        "FIXTURE_VENUE_NOT_FOUND", "The venue was not found.", ErrorKind.Unprocessable);

    public static readonly Error FixtureVenueUnavailable = new(
        "FIXTURE_VENUE_UNAVAILABLE", "The venue is closed or archived: choose another.", ErrorKind.Conflict);
}
