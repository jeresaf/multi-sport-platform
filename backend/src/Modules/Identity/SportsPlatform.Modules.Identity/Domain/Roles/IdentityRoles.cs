using SportsPlatform.BuildingBlocks.Actions;
using PlatformRoleCodes = SportsPlatform.Modules.Identity.Domain.PlatformRoles.PlatformRoles;

namespace SportsPlatform.Modules.Identity.Domain.Roles;

/// <summary>
/// The system roles (docs/architecture/authorization.md; S03 D9), defined in code. Each slice that adds actions adds
/// them to the roles here; tenant-custom roles come later. Exported to <c>docs/generated/roles.md</c>.
/// </summary>
public static class IdentityRoles
{
    public const string TenantOwner = "TENANT_OWNER";
    public const string TenantAdmin = "TENANT_ADMIN";
    public const string Registrar = "REGISTRAR";
    public const string CompetitionManager = "COMPETITION_MANAGER";
    public const string ResultsOfficer = "RESULTS_OFFICER";
    public const string Scorer = "SCORER";
    public const string TeamManager = "TEAM_MANAGER";
    public const string DataEntry = "DATA_ENTRY";
    public const string Viewer = "VIEWER";

    /// <summary>
    /// The roles that may work in a <c>PROVISIONING</c> tenant, held tenant-wide (S03 D11); other members get
    /// <c>TENANT_PROVISIONING</c> until it is activated.
    /// </summary>
    public static IReadOnlyList<string> SetupRoles { get; } = [TenantOwner, TenantAdmin];

    private const string _tenantSettingsRead = "tenant.settings.read";
    private const string _tenantSettingsUpdate = "tenant.settings.update";

    private const string _membershipRead = "membership.read";

    // The plan, its limits and their usage (S04 D15): those who run the tenant and its read-only admins.
    private const string _subscriptionRead = "tenant.subscription.read";

    // Every role reads the settings (time zone, locale, currency) its screens need (owner, S03-T3) and what it may do
    // there (S03-T5). Both are also granted to every member holding any role at any scope (S08 D14, Q61), so a member whose
    // roles are all at teams reads them as well.
    private const string _capabilitiesRead = "tenant.capabilities.read";

    // Everyone working in the tenant uses the sport's words (S05 D14): every role holding the settings read.
    private const string _sportRead = "sport.read";

    // Formats and ruleset templates go with the sport's words (S05 D14): the same roles. Both are also granted to every
    // member (S09 D14), so a member whose roles are all at a competition reads them as well.
    private const string _formatRead = "format.read";
    private const string _rulesetRead = "ruleset.read";

    // Which sport variants the tenant has enabled goes with the sport's words (S05 D14): the same roles (owner, S05-T5a2).
    private const string _tenantSportRead = "tenant.sport.read";

    // The people directory and a person's record without private data (S06 D21): every tenant-wide role that works
    // with people. SCORER and TEAM_MANAGER get none: a team manager reads their team's players through the team (Q65).
    private const string _personRead = "person.read";

    // A person's private data, audited per read (S06 D21): those who run the tenant and the registrar.
    private const string _personReadPrivate = "person.read_private";

    // Changing the registry's people, their role profiles and their guardians' consents (S06 D12, D14, D21): those who run the tenant and the registrar. The duplicate check is its
    // own unaudited action (S06-T2a).
    private const string _personDuplicateCheck = "person.duplicate_check";
    private const string _personCreate = "person.create";
    private static readonly string[] _personChanges =
    [
        _personDuplicateCheck, _personCreate, "person.update", "person.deactivate", "person.reactivate", "person.archive",
        "person.unarchive", "person.mark_deceased", "person.alias.add", "person.alias.remove", "person.external_id.add",
        "person.external_id.end", "person.photo.set", "person.photo.remove", "athlete_profile.create", "athlete_profile.update",
        "athlete_profile.status.change", "staff_profile.create", "staff_profile.update", "staff_profile.status.change",
        "official_profile.create", "official_profile.update", "official_profile.status.change", "person.consent.record",
        "person.consent.withdraw", "person.consent_evidence.upload", "person.public_profile.enable",
        "person.public_profile.disable",
    ];

    // Organisations (S07 D20): as venues. Each S07 task adds the actions it builds.
    private const string _organisationRead = "organisation.read";
    private static readonly string[] _organisationChanges =
        [
            "organisation.duplicate_check", "organisation.create", "organisation.update", "organisation.status.change",
            "organisation.parent.set", "organisation.alias.add", "organisation.alias.remove", "organisation.external_id.add",
            "organisation.external_id.end", "organisation.logo.set", "organisation.logo.remove",
        ];

    // Teams (S07 D20): as venues. Each S07 task adds the actions it builds.
    private const string _teamRead = "team.read";
    private static readonly string[] _teamChanges =
        ["team.duplicate_check", "team.create", "team.update", "team.status.change", "team.rename", "team.alias.add", "team.alias.remove",
         "team.external_id.add", "team.external_id.end", "team.logo.set", "team.logo.remove", "team.badge.set", "team.badge.remove"];

    // Player memberships (S08 D13): read by every role holding the team read, changed by those who change teams, and
    // granted to TEAM_MANAGER at its team (Q65). The candidate search goes with the create (D17).
    private const string _playerMembershipRead = "player_membership.read";
    private static readonly string[] _playerMembershipChanges =
        ["player_membership.create", "player_membership.candidates", "player_membership.update", "player_membership.suspend",
         "player_membership.reinstate", "player_membership.end"];

    // Staff assignments (S08 D13): as player memberships.
    private const string _staffAssignmentRead = "staff_assignment.read";
    private static readonly string[] _staffAssignmentChanges =
        ["staff_assignment.create", "staff_assignment.candidates", "staff_assignment.suspend", "staff_assignment.reinstate",
         "staff_assignment.end"];

    // Team rules (S08 D11): read by every role holding the team read, changed by the owner and the admin.
    private const string _teamPolicyRead = "team_policy.read";

    // Fixture rules (S10 D18): as the team rules.
    private const string _fixturePolicyRead = "fixture_policy.read";

    // Venues (S07 D20): read by every role that reads people; changed by those who change people. The duplicate check
    // is its own unaudited action, granted with the create.
    private const string _venueRead = "venue.read";
    private static readonly string[] _venueChanges =
    [
        "venue.duplicate_check", "venue.create", "venue.update", "venue.status.change", "venue.alias.add", "venue.alias.remove",
        "venue.external_id.add", "venue.external_id.end",
    ];

    // An edition's fixtures (S10 D18): every role that reads editions, and the team manager.
    private const string _fixtureRead = "fixture.read";

    // A competition's, its editions' and their registrations' reads and changes (S09 D14): every role that reads
    // competitions gets the reads, a contest's own and its lineups among them (S11 D19); the tenant's administrators and the competition manager hold the changes, all
    // scopable by COMPETITION but the create.
    private static readonly string[] _competitionReads = ["competition.read", "edition.read", "registration.read", "roster.read", "stage.read", _fixtureRead, "contest.read", "lineup.read"];

    // What a scorer does with a contest itself (S11 D19); those who run the competition too.
    private static readonly string[] _contestMoves = ["contest.start", "contest.delay", "contest.interrupt", "contest.resume", "contest.end"];

    // Entering a lineup at the contest's door (S11 D19): who runs the competition, and the contest's scorer, who may have it on paper.
    private static readonly string[] _lineupChanges = ["lineup.candidates", "lineup.late_change", "lineup.submit", "lineup.update"];

    // The team's side of a registration (S09 D14, D15): a team manager applies, submits and withdraws through the team's
    // routes; those who run competitions may do the same for any team.
    private static readonly string[] _teamRegistrationChanges = ["registration.create", "registration.submit"];

    // The team's roster (S09 D9, D10, D14): built and submitted by the team manager through the team's routes, or by those
    // who run competitions through either door; approving, returning, locking and reopening are the competition's.
    private static readonly string[] _rosterEntryChanges =
    [
        "roster.candidates", "roster.entry.add", "roster.entry.update", "roster.entry.remove", "roster.submit",
        "roster.eligibility.recheck",
    ];
    private static readonly string[] _rosterDecisions =
    [
        "roster.approve", "roster.return", "roster.lock", "roster.reopen", "roster.eligibility.override",
        "edition.rosters.lock",
    ];
    private static readonly string[] _competitionChanges =
    [
        "competition.update", "competition.status.change", "competition.logo.set", "competition.logo.remove", "edition.create", "edition.quick_create", "edition.team_candidates",
        "edition.update", "edition.registration.open", "edition.registration.close", "edition.cancel", "edition.start", "edition.rules.amend",
        "registration.enter", "registration.candidates", "registration.approve", "registration.reject", "registration.waitlist",
        "registration.withdraw", "registration.disqualify", .. _teamRegistrationChanges, .. _rosterEntryChanges,
        .. _rosterDecisions, "stage.draw.run", "stage.draw.override", "stage.publish", "stage.reopen",
    ];

    // What those who run a competition do with its fixtures (S10 D18), their officials and lineups (S11 D19), scopable by COMPETITION.
    private static readonly string[] _fixtureChanges =
        ["fixture.generate", "fixture.create", "fixture.discard", "fixture.schedule", "fixture.publish", "fixture.reschedule", "fixture.venue_candidates",
        "contest.postpone", "contest.cancel", "contest.official.candidates", "contest.official.assign", "contest.official.remove", "contest.readiness.override",
        "contest.suspend", "contest.abandon", "contest.reopen", .. _contestMoves, .. _lineupChanges, "lineup.approve", "lineup.return"];

    // What a team manager does at their team (S08 D13, Q65): read it, set and remove its logo and badge, and every
    // player-membership and staff-assignment action on it; not the team's other edits, nor people and profiles.
    private static readonly string[] _teamManagement =
    [
        _teamRead, "team.logo.set", "team.logo.remove", "team.badge.set", "team.badge.remove", _playerMembershipRead,
        .. _playerMembershipChanges, _staffAssignmentRead, .. _staffAssignmentChanges, "registration.read",
        .. _teamRegistrationChanges, "registration.withdraw", "roster.read", .. _rosterEntryChanges, _fixtureRead,
        "lineup.read", "lineup.candidates", "lineup.submit", "lineup.update",
    ];

    private static readonly string[] _tenantAdministration =
    [
        _personRead, _personReadPrivate, .. _personChanges, _organisationRead, .. _organisationChanges, _teamRead, .. _teamChanges, _playerMembershipRead, .. _playerMembershipChanges, _staffAssignmentRead, .. _staffAssignmentChanges, _teamPolicyRead, _fixturePolicyRead, _venueRead, .. _venueChanges,
        .. _competitionReads, "competition.create", .. _competitionChanges, .. _fixtureChanges,
        _tenantSettingsRead, _tenantSettingsUpdate, _capabilitiesRead, _sportRead, _formatRead, _rulesetRead, _tenantSportRead,
        "tenant.sport.enable", "tenant.sport.disable", _membershipRead, "membership.suspend", "membership.restore", "membership.remove", "role.assign", "role.revoke",
        "membership.invite", "invitation.revoke", _subscriptionRead, "team_policy.update", "fixture_policy.update",
    ];

    // Only the owner sees a blocked tenant's status and why (S03 D11): the actions available when blocked.
    private static readonly string[] _tenantOwnership = ["tenant.access.read"];

    private static readonly string[] _tenantContext =
        [_tenantSettingsRead, _capabilitiesRead, _sportRead, _formatRead, _rulesetRead, _tenantSportRead];

    private static readonly string[] _platformReads =
    [
        "plan.read", "platform.audit.read", "platform.capabilities.read", "platform.outbox.read", "platform.sport.read", "subscription.read",
        "tenant.read",
    ];

    public static IReadOnlyList<RoleDefinition> All { get; } =
    [
        new(PlatformRoleCodes.Admin, RoleScope.Platform,
            "Platform staff: tenants and their lifecycle, plans, subscriptions and entitlement overrides, platform administrators, audit, outbox and sport configuration (definitions, formats, templates).",
            [
                .. _platformReads,
                "entitlement.override",
                "entitlement.override.remove",
                "platform.admin.create",
                "platform.outbox.redrive",
                "subscription.assign",
                "subscription.cancel",
                "subscription.change_plan",
                "subscription.renew",
                "tenant.activate",
                "tenant.archive",
                "tenant.create",
                "tenant.owner.invite",
                "tenant.restore",
                "tenant.suspend",
                "tenant.unarchive",
                "tenant.update",
            ]),
        new(PlatformRoleCodes.Support, RoleScope.Platform,
            "Platform staff, read-only: tenants, plans, subscriptions, audit, outbox and sport configuration (definitions, formats, templates; reads of tenants, plans, subscriptions, audit and outbox are audited).",
            _platformReads),

        new(TenantOwner, RoleScope.Tenant,
            "All tenant actions, including members, roles, subscription view and tenant settings.",
            [.. _tenantAdministration, .. _tenantOwnership], [AssignmentScope.Tenant]),
        new(TenantAdmin, RoleScope.Tenant,
            "All tenant actions except ownership transfer.",
            _tenantAdministration, [AssignmentScope.Tenant]),
        new(Registrar, RoleScope.Tenant,
            "People, organisations, teams and venues: create, update, duplicate review; no merges.",
            [.. _tenantContext, _personRead, _personReadPrivate, .. _personChanges, _organisationRead, .. _organisationChanges, _teamRead, .. _teamChanges, _playerMembershipRead, .. _playerMembershipChanges, _staffAssignmentRead, .. _staffAssignmentChanges, _teamPolicyRead, _fixturePolicyRead, _venueRead, .. _venueChanges, .. _competitionReads], [AssignmentScope.Tenant]),
        new(CompetitionManager, RoleScope.Tenant,
            "Competitions, editions, registrations, roster approval, stages, fixtures, officials, contest admin, standings recalculation.",
            [.. _tenantContext, _personRead, _organisationRead, _teamRead, _playerMembershipRead, _staffAssignmentRead, _teamPolicyRead, _fixturePolicyRead, _venueRead, .. _competitionReads, "competition.create", .. _competitionChanges, .. _fixtureChanges], [AssignmentScope.Tenant, AssignmentScope.Competition]),
        new(ResultsOfficer, RoleScope.Tenant,
            "Result approve, reject, reopen and correct; progression overrides with a reason.",
            [.. _tenantContext, _personRead, _organisationRead, _teamRead, _playerMembershipRead, _staffAssignmentRead, _teamPolicyRead, _fixturePolicyRead, _venueRead, .. _competitionReads], [AssignmentScope.Tenant, AssignmentScope.Competition]),
        new(Scorer, RoleScope.Tenant,
            "Contest check-in, start, periods and clock; timeline record and correct; result submit.",
            [.. _tenantContext, .. _competitionReads, .. _contestMoves, .. _lineupChanges], [AssignmentScope.Tenant, AssignmentScope.Competition, AssignmentScope.Contest]),

        // Assigned at a team only: tenant-wide actions such as the settings and the capabilities are not its to grant
        // (owner, S03-T3, T5). It holds its team's actions (S08 D13, Q65); the context reads come from the actions every
        // active member is granted (`grantedToEveryMember`, S08-T3b, Q61), not from this role.
        new(TeamManager, RoleScope.Tenant,
            "Their team's record, logo and badge, player memberships and staff assignments, and its registrations for competitions (apply, submit, withdraw), rosters and lineups (draft, submit).",
            _teamManagement, [AssignmentScope.Team]),
        new(DataEntry, RoleScope.Tenant,
            "Historical results entry and import dry runs (running an import needs COMPETITION_MANAGER or TENANT_ADMIN).",
            [.. _tenantContext, _personRead, _organisationRead, _teamRead, _playerMembershipRead, _staffAssignmentRead, _teamPolicyRead, _fixturePolicyRead, _venueRead, .. _competitionReads], [AssignmentScope.Tenant, AssignmentScope.Competition]),
        new(Viewer, RoleScope.Tenant,
            "Read-only admin.",
            [.. _tenantContext, _membershipRead, _subscriptionRead, _personRead, _organisationRead, _teamRead, _playerMembershipRead, _staffAssignmentRead, _teamPolicyRead, _fixturePolicyRead, _venueRead, .. _competitionReads], [AssignmentScope.Tenant]),
    ];
}
