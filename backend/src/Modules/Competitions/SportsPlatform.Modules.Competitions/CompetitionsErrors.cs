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

    public static readonly Error RosterConcurrencyConflict = new(
        "ROSTER_CONCURRENCY_CONFLICT", "The roster was changed by someone else. Reload and try again.", ErrorKind.Conflict);

    public static readonly Error RosterNotFound = new(
        "ROSTER_NOT_FOUND", "The roster was not found.", ErrorKind.NotFound);

    public static readonly Error RosterEntryNotFound = new(
        "ROSTER_ENTRY_NOT_FOUND", "The entry was not found on this roster.", ErrorKind.NotFound);

    public static readonly Error RosterStatusInvalid = new(
        "ROSTER_STATUS_INVALID",
        "The roster's status doesn't allow this: entries change only while it is a draft or reopened.",
        ErrorKind.Conflict);

    /// <summary>The roster's registration was withdrawn or disqualified: the roster stays as it was (S09-T4a plan).</summary>
    public static readonly Error RosterEntrantRemoved = new(
        "ROSTER_ENTRANT_REMOVED",
        "The team is no longer an entrant of the edition: its roster takes no change.",
        ErrorKind.Conflict);

    public static readonly Error RosterEntryRemoved = new(
        "ROSTER_ENTRY_REMOVED", "The entry was removed: add the person again instead.", ErrorKind.Conflict);

    public static readonly Error RosterPersonNotAMember = new(
        "ROSTER_PERSON_NOT_A_MEMBER",
        "The person isn't one of the team's players on the roster's day.",
        ErrorKind.Unprocessable);

    public static readonly Error RosterPersonAlreadyAdded = new(
        "ROSTER_PERSON_ALREADY_ADDED", "The person is already on this roster.", ErrorKind.Conflict);

    public static readonly Error RosterPersonOnAnotherRoster = new(
        "ROSTER_PERSON_ON_ANOTHER_ROSTER",
        "The person is already on another team's roster in this edition.",
        ErrorKind.Conflict);

    public static readonly Error RosterShirtNumberTaken = new(
        "ROSTER_SHIRT_NUMBER_TAKEN", "Another player on the roster wears this number.", ErrorKind.Conflict);

    public static readonly Error RosterFull = new(
        "ROSTER_FULL", "The roster already has as many players as the edition's rules allow.", ErrorKind.Conflict);

    public static readonly Error RosterTooSmall = new(
        "ROSTER_TOO_SMALL", "The roster has fewer players than the edition's rules require.", ErrorKind.Unprocessable);

    /// <summary>At submit: an amendment lowered <c>roster.max</c> after the players were added.</summary>
    public static readonly Error RosterTooLarge = new(
        "ROSTER_TOO_LARGE", "The roster has more players than the edition's rules allow.", ErrorKind.Unprocessable);

    public static readonly Error RosterIneligibleEntries = new(
        "ROSTER_INELIGIBLE_ENTRIES", "Some players on the roster aren't eligible.", ErrorKind.Unprocessable);

    public static readonly Error EligibilityOverrideNotAllowed = new(
        "ELIGIBILITY_OVERRIDE_NOT_ALLOWED", "This entry's eligibility can't be overridden.", ErrorKind.Unprocessable);

    public static readonly Error RosterPositionUnknown = new(
        "ROSTER_POSITION_UNKNOWN", "The position isn't one of the sport's.", ErrorKind.Unprocessable);

    /// <summary>The draw's <c>order</c> (S09 D13): required, refused, or not exactly the approved entrants (detail says which).</summary>
    public static readonly Error StageDrawOrderInvalid = new(
        "STAGE_DRAW_ORDER_INVALID", "The draw's order must name each of the edition's entrants once.", ErrorKind.Unprocessable);

    public static readonly Error StageDrawOverrideNotAllowed = new(
        "STAGE_DRAW_OVERRIDE_NOT_ALLOWED",
        "The format's draw already takes a manual order, or takes no order at all: run the draw instead.",
        ErrorKind.Unprocessable);

    public static readonly Error StageStructureStatusInvalid = new(
        "STAGE_STRUCTURE_STATUS_INVALID", "The edition's structure can't do that in its current status.", ErrorKind.Conflict);

    /// <summary>Reopen (S10 D15): a new draw would leave published fixtures that match nothing.</summary>
    public static readonly Error StageStructureInUse = new(
        "STAGE_STRUCTURE_IN_USE",
        "The structure has published fixtures: cancel them before reopening it.",
        ErrorKind.Conflict);

    /// <summary>Publish (S09 D13): the draft structure's draw no longer matches the edition (<c>staleReasons</c> says why).</summary>
    public static readonly Error StageDrawStale = new(
        "STAGE_DRAW_STALE", "The entrants or the format's rules changed since the draw: run the draw again.", ErrorKind.Conflict);

    /// <summary>Publish (owner, S09-T5b plan): the <c>drawId</c> sent isn't the structure's current draw.</summary>
    public static readonly Error StageDrawNotCurrent = new(
        "STAGE_DRAW_NOT_CURRENT", "Another draw has replaced that one: read the structure again.", ErrorKind.Conflict);

    /// <summary>Start (S09 D4): fewer than two approved entrants or no published structure (<c>missing</c> says which).</summary>
    public static readonly Error EditionNotReady = new(
        "EDITION_NOT_READY", "The edition can't start yet.", ErrorKind.Unprocessable);
}
