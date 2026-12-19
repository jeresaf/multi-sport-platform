using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.Competitions;

/// <summary>The Competitions module's expected failures; exported to docs/generated/errors.md by the CLI.</summary>
public static class CompetitionsErrors
{
    public static readonly Error CompetitionConcurrencyConflict = new(
        "COMPETITION_CONCURRENCY_CONFLICT", "The competition was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error CompetitionNotFound = new(
        "COMPETITION_NOT_FOUND", "The competition was not found.", ErrorKind.NotFound);

    /// <summary>The team in a team's route (<c>/teams/{teamId}/…</c>, S09 D15) isn't one of the organisation's.</summary>
    public static readonly Error CompetitionTeamNotFound = new(
        "COMPETITION_TEAM_NOT_FOUND", "The team was not found.", ErrorKind.NotFound);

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

    public static readonly Error CompetitionUnavailable = new(
        "COMPETITION_UNAVAILABLE",
        "The competition is inactive or archived: make it active before adding an edition.",
        ErrorKind.Conflict);

    public static readonly Error EditionConcurrencyConflict = new(
        "EDITION_CONCURRENCY_CONFLICT", "The edition was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error EditionNotFound = new(
        "EDITION_NOT_FOUND", "The edition was not found in this competition.", ErrorKind.NotFound);

    public static readonly Error EditionDatesInvalid = new(
        "EDITION_DATES_INVALID",
        "The edition ends before it starts, a registration day is after the edition's end, or registration closes before it opens.",
        ErrorKind.Unprocessable);

    public static readonly Error EditionLabelTaken = new(
        "EDITION_LABEL_TAKEN",
        "Another edition of this competition that isn't cancelled already has this label.",
        ErrorKind.Conflict);

    public static readonly Error EditionTemplateNotFound = new(
        "EDITION_TEMPLATE_NOT_FOUND", "There is no ruleset template with this code, or no such version of it.", ErrorKind.Unprocessable);

    public static readonly Error EditionTemplateVariantMismatch = new(
        "EDITION_TEMPLATE_VARIANT_MISMATCH",
        "The ruleset template is for another sport than the competition's.",
        ErrorKind.Unprocessable);

    public static readonly Error EditionStatusInvalid = new(
        "EDITION_STATUS_INVALID",
        "The edition's status doesn't allow this: a move its lifecycle doesn't have, a change to a cancelled edition, or a " +
        "change only a draft takes.",
        ErrorKind.Conflict);

    public static readonly Error EditionRulesFrozen = new(
        "EDITION_RULES_FROZEN",
        "The edition's rules are frozen: change them with an amendment and a reason.",
        ErrorKind.Conflict);

    public static readonly Error EditionRulesUnchanged = new(
        "EDITION_RULES_UNCHANGED",
        "The amendment gives the same rules as the current version.",
        ErrorKind.Unprocessable);

    public static readonly Error EditionEntrantsFull = new(
        "EDITION_ENTRANTS_FULL",
        "The edition already has as many entrants as its format takes.",
        ErrorKind.Conflict);

    public static readonly Error EditionRegistrationClosed = new(
        "EDITION_REGISTRATION_CLOSED",
        "The edition's registration isn't open: a team applies and submits only while it is.",
        ErrorKind.Conflict);

    public static readonly Error RegistrationConcurrencyConflict = new(
        "REGISTRATION_CONCURRENCY_CONFLICT", "The registration was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error RegistrationNotFound = new(
        "REGISTRATION_NOT_FOUND", "The registration was not found in this edition.", ErrorKind.NotFound);

    public static readonly Error RegistrationTeamNotFound = new(
        "REGISTRATION_TEAM_NOT_FOUND", "There is no such team in this organisation.", ErrorKind.Unprocessable);

    public static readonly Error RegistrationTeamVariantMismatch = new(
        "REGISTRATION_TEAM_VARIANT_MISMATCH", "The team plays another sport than the competition's.", ErrorKind.Unprocessable);

    public static readonly Error RegistrationTeamUnavailable = new(
        "REGISTRATION_TEAM_UNAVAILABLE",
        "The team is suspended, disbanded or archived: only an active or inactive team can be entered.",
        ErrorKind.Conflict);

    public static readonly Error RegistrationExists = new(
        "REGISTRATION_EXISTS",
        "The team already has a registration for this edition that isn't withdrawn or rejected.",
        ErrorKind.Conflict);

    public static readonly Error RegistrationStatusInvalid = new(
        "REGISTRATION_STATUS_INVALID",
        "The registration's status doesn't allow this move.",
        ErrorKind.Conflict);
}
