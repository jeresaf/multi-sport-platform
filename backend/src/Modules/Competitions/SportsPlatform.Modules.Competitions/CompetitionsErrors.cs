using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.Competitions;

/// <summary>The Competitions module's expected failures; exported to docs/generated/errors.md by the CLI.</summary>
public static class CompetitionsErrors
{
    public static readonly Error CompetitionConcurrencyConflict = new(
        "COMPETITION_CONCURRENCY_CONFLICT", "The competition was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error CompetitionNotFound = new(
        "COMPETITION_NOT_FOUND", "The competition was not found.", ErrorKind.NotFound);

    public static readonly Error CompetitionSportNotEnabled = new(
        "COMPETITION_SPORT_NOT_ENABLED", "The sport isn't enabled for this organisation.", ErrorKind.Unprocessable);

    public static readonly Error CompetitionNameInvalid = new(
        "COMPETITION_NAME_INVALID", "A competition's name needs at least one letter or digit.", ErrorKind.Unprocessable);

    public static readonly Error CompetitionNameTaken = new(
        "COMPETITION_NAME_TAKEN",
        "Another competition of this sport that isn't archived already has this name.",
        ErrorKind.Conflict);

    public static readonly Error CompetitionGoverningOrganisationInvalid = new(
        "COMPETITION_GOVERNING_ORGANISATION_INVALID",
        "The governing organisation isn't one of this organisation's, or it is archived.",
        ErrorKind.Unprocessable);

    public static readonly Error CompetitionStatusInvalid = new(
        "COMPETITION_STATUS_INVALID", "The competition can't move to that status from its current one.", ErrorKind.Conflict);

    public static readonly Error CompetitionArchived = new(
        "COMPETITION_ARCHIVED", "The competition is archived: unarchive it before changing it.", ErrorKind.Conflict);

    public static readonly Error CompetitionLogoNotFound = new(
        "COMPETITION_LOGO_NOT_FOUND", "The competition has no logo.", ErrorKind.NotFound);
}
