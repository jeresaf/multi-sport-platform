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
        "with the snapshot's hash.",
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

    public static readonly ActionDefinition EditionUpdate = new(
        "edition.update",
        "Change a draft edition's label, dates, registration days, entry mode and rules; the rules are resolved again.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S09",
        scopableBy: _competitionScopes,
        grantedWith: ["edition.read"]);
}
