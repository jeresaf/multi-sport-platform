using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.Modules.Competitions;

/// <summary>
/// The Competitions module's actions; exported to docs/generated/actions.md by the CLI. Every action on one competition
/// is scopable by <c>COMPETITION</c> as well as the tenant (S09 D14): its routes carry <c>{competitionId}</c> and are
/// scoped by it. Creating a competition is the tenant's only. A change answers the competition as
/// <c>competition.read</c> does, so the read is granted with it.
/// </summary>
public static class CompetitionsActions
{
    private static readonly AssignmentScope[] _competitionScopes = [AssignmentScope.Tenant, AssignmentScope.Competition];

    // A registration's actions that both doors take (S09 D15): the competition's routes and the team's.
    private static readonly AssignmentScope[] _registrationScopes =
        [AssignmentScope.Tenant, AssignmentScope.Competition, AssignmentScope.Team];

    // The team's side of a registration (S09 D14): applying and submitting, through the team's routes only.
    private static readonly AssignmentScope[] _teamScopes = [AssignmentScope.Tenant, AssignmentScope.Team];

    public static readonly ActionDefinition CompetitionRead = new(
        "competition.read",
        "View the competitions: name, sport, slug, governing organisation, description, logo and status, with each one's status history.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _competitionScopes,
        availableWhenReadOnly: true);

    public static readonly ActionDefinition CompetitionCreate = new(
        "competition.create",
        "Add a competition in one of the organisation's sports: its name, short name, governing organisation and description.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: [AssignmentScope.Tenant],
        grantedWith: ["competition.read"]);

    public static readonly ActionDefinition CompetitionUpdate = new(
        "competition.update",
        "Change a competition's name, short name, governing organisation and description; its sport and slug never change.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["competition.read"]);

    public static readonly ActionDefinition CompetitionStatusChange = new(
        "competition.status.change",
        "Mark a competition inactive or active again, archive it or unarchive it, with a reason; its editions keep running.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["competition.read"]);

    public static readonly ActionDefinition CompetitionLogoSet = new(
        "competition.logo.set",
        "Upload a competition's logo (JPEG, PNG or WebP up to 2 MB, at least 64 px), shown on the public site, replacing " +
        "the one it had; not for an archived competition.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        entitlement: "STORAGE_GB",
        grantedWith: ["competition.read"]);

    public static readonly ActionDefinition CompetitionLogoRemove = new(
        "competition.logo.remove",
        "Remove a competition's logo, whatever its status.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["competition.read"]);

    public static readonly ActionDefinition EditionRead = new(
        "edition.read",
        "View a competition's editions: label, slug, dates, registration days, entry mode, status and the rules asked for, " +
        "with the snapshot's hash, and every frozen version of the rules with its snapshot and reason.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _competitionScopes,
        availableWhenReadOnly: true);

    public static readonly ActionDefinition EditionCreate = new(
        "edition.create",
        "Add a draft edition to an active competition: its label, dates, registration days, entry mode and rules (a ruleset " +
        "template of the competition's sport, a format and the changes the template allows).",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        entitlement: "MAX_ACTIVE_EDITIONS",
        grantedWith: ["edition.read"]);

    public static readonly ActionDefinition EditionQuickCreate = new(
        "edition.quick_create",
        "Add a started edition of one contest to an active competition: its day, the two teams, entered and drawn home and " +
        "away, and a ruleset template of the competition's sport.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes,
        entitlement: "MAX_ACTIVE_EDITIONS",
        grantedWith: ["edition.read", "edition.team_candidates"]);

    /// <summary>The quick match's team search (S10 D20): granted with <c>edition.quick_create</c>.</summary>
    public static readonly ActionDefinition EditionTeamCandidates = new(
        "edition.team_candidates",
        "Search the organisation's teams of a competition's sport, before there is an edition to enter them in.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S10",
        scopableBy: _competitionScopes);

    public static readonly ActionDefinition EditionUpdate = new(
        "edition.update",
        "Change an edition's label, dates and registration days, and while it is a draft its entry mode and rules (resolved " +
        "again); a cancelled edition takes no change.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["edition.read"]);

    public static readonly ActionDefinition EditionRegistrationOpen = new(
        "edition.registration.open",
        "Open registration for a draft edition that teams register for; its rules freeze as version 1.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["edition.read"]);

    public static readonly ActionDefinition EditionRegistrationClose = new(
        "edition.registration.close",
        "Close an edition's open registration.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["edition.read"]);

    public static readonly ActionDefinition EditionCancel = new(
        "edition.cancel",
        "Cancel an edition that isn't cancelled, with a reason; it keeps everything it had and frees its place among the " +
        "active editions. A draft's rules freeze as version 1.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["edition.read"]);

    public static readonly ActionDefinition EditionStart = new(
        "edition.start",
        "Start an edition whose registration is closed (or a direct-entry draft): it needs two approved entrants and a " +
        "published structure. A draft's rules freeze as version 1.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["edition.read"]);

    public static readonly ActionDefinition EditionRulesAmend = new(
        "edition.rules.amend",
        "Amend an edition's frozen rules with a reason: new changes to the template's editable rules, stored as the next " +
        "version, effective from now; earlier versions are kept.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["edition.read"]);

    public static readonly ActionDefinition RegistrationRead = new(
        "registration.read",
        "View an edition's registrations (entrants among them): the team, status, how it began, its dates, note and " +
        "decision reason, with each one's status history.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _registrationScopes,
        availableWhenReadOnly: true);

    public static readonly ActionDefinition RegistrationEnter = new(
        "registration.enter",
        "Enter a team in an edition directly, as an entrant (approved at once), within the format's entrant limit; only " +
        "while the edition is a draft or its registration is open or closed.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["registration.candidates", "registration.read"]);

    /// <summary>The direct entry's team search (S09 D16, D18): granted with <c>registration.enter</c>.</summary>
    public static readonly ActionDefinition RegistrationCandidates = new(
        "registration.candidates",
        "Search the organisation's teams of an edition's sport that could be entered, each with its registration for the " +
        "edition if it has one.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _competitionScopes);

    /// <summary>The created registration is answered as <c>registration.read</c> does: the read is granted with it.</summary>
    public static readonly ActionDefinition RegistrationCreate = new(
        "registration.create",
        "Apply for a team to an edition whose registration is open: a draft registration the team submits later.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _teamScopes,
        grantedWith: ["registration.read"]);

    public static readonly ActionDefinition RegistrationSubmit = new(
        "registration.submit",
        "Submit a team's draft registration for the competition's decision, while the edition's registration is open.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _teamScopes,
        grantedWith: ["registration.read"]);

    public static readonly ActionDefinition RegistrationApprove = new(
        "registration.approve",
        "Approve a submitted or waitlisted registration: the team becomes an entrant, within the format's entrant limit.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["registration.read"]);

    public static readonly ActionDefinition RegistrationReject = new(
        "registration.reject",
        "Reject a submitted registration, with a reason.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["registration.read"]);

    public static readonly ActionDefinition RegistrationWaitlist = new(
        "registration.waitlist",
        "Put a submitted registration on the waiting list; it can be approved later.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["registration.read"]);

    public static readonly ActionDefinition RegistrationWithdraw = new(
        "registration.withdraw",
        "Withdraw a registration that is a draft, submitted, waitlisted or approved (an entrant leaves the edition).",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _registrationScopes,
        grantedWith: ["registration.read"]);

    public static readonly ActionDefinition RegistrationDisqualify = new(
        "registration.disqualify",
        "Disqualify an entrant, with a reason; it leaves the edition.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["registration.read"]);

    public static readonly ActionDefinition RosterRead = new(
        "roster.read",
        "View an edition's rosters: each entrant's players with their numbers and positions, removed entries, the status " +
        "and its history.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _registrationScopes,
        availableWhenReadOnly: true);

    /// <summary>The roster's candidates (S09 D10): granted with <c>roster.entry.add</c>, so the list writes no audit entry.</summary>
    public static readonly ActionDefinition RosterCandidates = new(
        "roster.candidates",
        "List the team's players on the roster's day who could be added to its roster, with their membership's number and " +
        "position and whether they are already on it.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _registrationScopes);

    public static readonly ActionDefinition RosterEntryAdd = new(
        "roster.entry.add",
        "Add one of the team's players to its roster, with a shirt number and a position, while the roster is a draft or " +
        "reopened and within the edition's roster limit.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _registrationScopes,
        grantedWith: ["roster.candidates", "roster.read"]);

    public static readonly ActionDefinition RosterEntryUpdate = new(
        "roster.entry.update",
        "Change a roster entry's shirt number and position while the roster is a draft or reopened.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _registrationScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition RosterEntryRemove = new(
        "roster.entry.remove",
        "Remove a player from a roster, with a reason, while the roster is a draft or reopened; the entry stays in its history.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _registrationScopes,
        grantedWith: ["roster.read"]);

    /// <summary>Submitting a roster (S09 D9, D14): through either door, so a team manager holds it.</summary>
    public static readonly ActionDefinition RosterSubmit = new(
        "roster.submit",
        "Submit a draft or reopened roster for approval (straight to approved when the edition's rules don't require it); " +
        "refused below the rules' minimum.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _registrationScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition RosterEligibilityRecheck = new(
        "roster.eligibility.recheck",
        "Check the eligibility of a roster's active entries again (membership, age and minors' consent on the roster's day) " +
        "and record the results; decides nothing.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _registrationScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition RosterEligibilityOverride = new(
        "roster.eligibility.override",
        "Override an entry's INELIGIBLE or CONDITIONAL evaluation with a reason and an optional last day; a missing consent " +
        "under REQUIRED can't be overridden.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition RosterApprove = new(
        "roster.approve",
        "Approve a submitted roster.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition RosterReturn = new(
        "roster.return",
        "Return a submitted roster to the team as a draft, with notes saying what to change.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition EditionRostersLock = new(
        "edition.rosters.lock",
        "Lock every approved roster of an edition at once: each takes no change until reopened.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition RosterLock = new(
        "roster.lock",
        "Lock an approved roster: it takes no change until reopened.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition RosterReopen = new(
        "roster.reopen",
        "Reopen a locked roster, with a reason: its entries change again until it is submitted.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["roster.read"]);

    public static readonly ActionDefinition StageRead = new(
        "stage.read",
        "View an edition's structure (its stages, rounds and pairings, whether the draw is stale) and every draw with its " +
        "inputs, seed and hash.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S09",
        scopableBy: _competitionScopes,
        availableWhenReadOnly: true);

    public static readonly ActionDefinition StageDrawRun = new(
        "stage.draw.run",
        "Run the draw for an edition's approved entrants with the format of its rules: at random with a stored seed, or in " +
        "the seeded or manual order given; replaces an unpublished structure.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["stage.read"]);

    public static readonly ActionDefinition StageDrawOverride = new(
        "stage.draw.override",
        "Draw an edition's structure from a manual order given by hand, with a reason, when the format's draw would seed or " +
        "draw at random; replaces an unpublished structure.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["stage.read"]);

    public static readonly ActionDefinition StagePublish = new(
        "stage.publish",
        "Publish an edition's draft structure when its draw still matches the edition; a draft's rules freeze as version 1.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["stage.read"]);

    public static readonly ActionDefinition StageReopen = new(
        "stage.reopen",
        "Reopen an edition's published structure, with a reason, so it can be drawn again; the rules stay frozen. Not while a " +
        "published fixture isn't cancelled.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["stage.read"]);
}
