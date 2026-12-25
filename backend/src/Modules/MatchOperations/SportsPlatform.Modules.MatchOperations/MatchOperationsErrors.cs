using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>The Match Operations module's expected failures; exported to docs/generated/errors.md by the CLI.</summary>
public static class MatchOperationsErrors
{
    public static readonly Error ContestConcurrencyConflict = new(
        "CONTEST_CONCURRENCY_CONFLICT", "The fixture was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error ContestNotFound = new(
        "CONTEST_NOT_FOUND", "The fixture was not found in this edition.", ErrorKind.NotFound);

    public static readonly Error FixtureEditionNotFound = new(
        "FIXTURE_EDITION_NOT_FOUND", "The edition was not found in this competition.", ErrorKind.NotFound);

    public static readonly Error FixtureEditionStatusInvalid = new(
        "FIXTURE_EDITION_STATUS_INVALID", "The edition's status doesn't allow this change to its fixtures.", ErrorKind.Conflict);

    public static readonly Error FixtureCompetitionArchived = new(
        "FIXTURE_COMPETITION_ARCHIVED", "The competition is archived: unarchive it before changing its fixtures.", ErrorKind.Conflict);

    public static readonly Error FixtureStructureNotPublished = new(
        "FIXTURE_STRUCTURE_NOT_PUBLISHED", "The edition has no published structure: publish it before generating fixtures.", ErrorKind.Conflict);
}
