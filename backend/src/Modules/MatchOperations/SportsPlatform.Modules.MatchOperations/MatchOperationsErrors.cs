using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>The Match Operations module's expected failures; exported to docs/generated/errors.md by the CLI.</summary>
public static class MatchOperationsErrors
{
    public static readonly Error ContestConcurrencyConflict = new(
        "CONTEST_CONCURRENCY_CONFLICT", "The fixture was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error ContestNotFound = new(
        "CONTEST_NOT_FOUND", "The fixture was not found.", ErrorKind.NotFound);

    public static readonly Error ContestStatusInvalid = new(
        "CONTEST_STATUS_INVALID", "The fixture's status doesn't allow this change.", ErrorKind.Conflict);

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
