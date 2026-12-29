using SportsPlatform.BuildingBlocks.Persistence;

namespace SportsPlatform.IntegrationTests.Persistence;

/// <summary>What the runtime roles (<c>sp_app</c>, <c>sp_platform</c>) may do with a table.</summary>
public enum TableAccess
{
    /// <summary>The default grants from <c>01-roles.sh</c>: SELECT, INSERT, UPDATE, DELETE.</summary>
    ReadWrite,

    /// <summary>Reference and global tables: SELECT only (<c>ReadOnlyForRuntimeRoles</c>).</summary>
    ReadOnly,

    /// <summary>Audit and timeline tables: SELECT and INSERT, plus the triggers (<c>AppendOnly</c>).</summary>
    AppendOnly,

    /// <summary>Each schema's migrations history: no access (revoked by <c>MigrationRunner</c>).</summary>
    NoAccess,
}

/// <summary>
/// The declared access policy of every table. <see cref="TableGrantsTests"/> compares it with the database, so a new
/// table fails until it is added here, and a table whose grants drift from its policy fails too.
/// </summary>
public static class TableAccessPolicies
{
    /// <summary>Every table except the migrations history tables (those are always <see cref="TableAccess.NoAccess"/>).</summary>
    public static IReadOnlyDictionary<string, TableAccess> Tables { get; } = new Dictionary<string, TableAccess>
    {
        // Every module schema gets an outbox and an inbox (ModuleDbContext); the processor updates and S01-T5b re-drives.
        // Audit entries (S01-T6, AR-19).
        ["audit.audit_entries"] = TableAccess.AppendOnly,

        // Seed bookkeeping (S01-T7): written by the seed runner as the owner, never changed.
        ["platform.seed_runs"] = TableAccess.AppendOnly,

        // Reference data (S01-T7b): global, written only by the REFERENCE seeders as the owner.
        ["platform.countries"] = TableAccess.ReadOnly,
        ["platform.currencies"] = TableAccess.ReadOnly,
        ["platform.languages"] = TableAccess.ReadOnly,
        ["platform.time_zones"] = TableAccess.ReadOnly,
        ["platform.media_assets"] = TableAccess.ReadWrite,

        // Tenants (S02-T1): platform-managed; the status history is kept for ever.
        ["tenancy.tenants"] = TableAccess.ReadWrite,
        ["tenancy.tenant_status_history"] = TableAccess.AppendOnly,
        ["tenancy.tenant_domains"] = TableAccess.ReadWrite,
        ["tenancy.tenant_settings"] = TableAccess.ReadWrite,

        // Subscription periods (S04-T2a): a row changes only to be cancelled; never deleted.
        ["tenancy.subscription_periods"] = TableAccess.ReadWrite,

        // Entitlement overrides (S04-T3a1): a row changes only to be removed; never deleted.
        ["tenancy.tenant_entitlement_overrides"] = TableAccess.ReadWrite,
        ["tenancy.tenant_sports"] = TableAccess.ReadWrite,

        // Plans (S04-T1b): configuration data, global, written only by the CONFIGURATION seeder as the owner.
        ["tenancy.plans"] = TableAccess.ReadOnly,
        ["tenancy.plan_entitlements"] = TableAccess.ReadOnly,

        // Sport definitions (S05-T1b): configuration data, global, written only by the CONFIGURATION seeder as the owner.
        ["config.sport_definitions"] = TableAccess.ReadOnly,

        // Format definitions (S05-T3a): configuration data, global, written only by the CONFIGURATION seeder as the owner.
        ["config.format_definitions"] = TableAccess.ReadOnly,
        ["config.ruleset_templates"] = TableAccess.ReadOnly,

        // Identity (S03-T1): global users with Identity's satellite tables, platform roles (revoked rows are kept), and the
        // data protection key ring (the repository only inserts).
        ["identity.users"] = TableAccess.ReadWrite,
        ["identity.user_claims"] = TableAccess.ReadWrite,
        ["identity.user_logins"] = TableAccess.ReadWrite,
        ["identity.user_tokens"] = TableAccess.ReadWrite,
        ["identity.platform_role_assignments"] = TableAccess.ReadWrite,
        ["identity.data_protection_keys"] = TableAccess.AppendOnly,

        // Tenant memberships and their role assignments (S03-T4a, RLS): statuses change, revoked rows are kept.
        ["identity.tenant_memberships"] = TableAccess.ReadWrite,
        ["identity.role_assignments"] = TableAccess.ReadWrite,

        // Invitations (S03-T4c, RLS): pending ones are revoked or accepted, and their token hash replaced.
        ["identity.invitations"] = TableAccess.ReadWrite,
        ["identity.invitation_roles"] = TableAccess.AppendOnly,

        // People (S06-T1a, RLS): removed aliases and ended identifiers are kept; the status history is kept for ever.
        ["registry.persons"] = TableAccess.ReadWrite,
        ["registry.person_aliases"] = TableAccess.ReadWrite,
        ["registry.person_status_changes"] = TableAccess.AppendOnly,
        ["registry.external_identifiers"] = TableAccess.ReadWrite,

        // Duplicate decisions (S06-T2a, RLS): written by a create or an update past candidates; undone with merges (S25).
        ["registry.duplicate_decisions"] = TableAccess.ReadWrite,

        // Role profiles (S06-T4a, T4b1, T4b2, RLS): profiles change status and are archived, never deleted (a staff or official capability left out of an update is); their history is kept for ever.
        ["registry.athlete_profiles"] = TableAccess.ReadWrite,
        ["registry.profile_status_changes"] = TableAccess.AppendOnly,
        ["registry.staff_profiles"] = TableAccess.ReadWrite,
        ["registry.staff_capabilities"] = TableAccess.ReadWrite,
        ["registry.official_profiles"] = TableAccess.ReadWrite,
        ["registry.official_capabilities"] = TableAccess.ReadWrite,
        ["registry.guardian_consents"] = TableAccess.ReadWrite,

        // Venues (S07-T1a, RLS): changed and archived, never deleted; the status history is kept for ever.
        ["registry.venues"] = TableAccess.ReadWrite,
        ["registry.venue_status_changes"] = TableAccess.AppendOnly,

        // Venue aliases (S07-T1c, RLS): removed with a reason, never deleted.
        ["registry.venue_aliases"] = TableAccess.ReadWrite,

        // Organisations (S07-T2a, RLS): changed and archived, never deleted; the status history is kept for ever.
        ["registry.organisations"] = TableAccess.ReadWrite,
        ["registry.organisation_status_changes"] = TableAccess.AppendOnly,

        // Organisation parent links (S07-T2c, RLS): ended by setting valid_to, never deleted.
        ["registry.organisation_parent_links"] = TableAccess.ReadWrite,

        // Organisation aliases (S07-T2d, RLS): removed with a reason, never deleted.
        ["registry.organisation_aliases"] = TableAccess.ReadWrite,

        // Teams (S07-T3a, RLS): changed, disbanded and archived, never deleted; the status history is kept for ever.
        ["registry.teams"] = TableAccess.ReadWrite,
        ["registry.team_status_changes"] = TableAccess.AppendOnly,

        // Team aliases (S07-T3c, RLS): former names are kept for ever, nicknames and spellings removed with a reason; never deleted.
        ["registry.team_aliases"] = TableAccess.ReadWrite,

        // Player memberships (S08-T1a, RLS): ended, never deleted; the status history is kept for ever.
        ["teamops.player_memberships"] = TableAccess.ReadWrite,
        ["teamops.player_membership_status_changes"] = TableAccess.AppendOnly,
        ["teamops.staff_assignments"] = TableAccess.ReadWrite,
        ["teamops.staff_assignment_status_changes"] = TableAccess.AppendOnly,
        ["teamops.team_policies"] = TableAccess.ReadWrite,

        // Competitions (S09-T1a, RLS): inactive and archived, never deleted; the status history is kept for ever.
        ["competition.competitions"] = TableAccess.ReadWrite,
        ["competition.competition_status_changes"] = TableAccess.AppendOnly,

        // Editions (S09-T2b, RLS): cancelled, never deleted; the status history is kept for ever.
        ["competition.editions"] = TableAccess.ReadWrite,
        ["competition.edition_status_changes"] = TableAccess.AppendOnly,

        // Edition rules versions (S09-T2c, RLS; ADR-0006): frozen and amended rules are never changed or removed.
        ["competition.edition_rules"] = TableAccess.AppendOnly,

        // Registrations (S09-T3a, RLS): withdrawn, rejected or disqualified, never deleted; the status history is kept for ever.
        ["competition.registrations"] = TableAccess.ReadWrite,
        ["competition.registration_status_changes"] = TableAccess.AppendOnly,

        // S09-T4a: rosters (D9). Rosters and their entries change; the status history is append-only.
        ["competition.rosters"] = TableAccess.ReadWrite,
        ["competition.roster_entries"] = TableAccess.ReadWrite,
        ["competition.roster_status_changes"] = TableAccess.AppendOnly,

        // S09-T4b1: eligibility evaluations (D11), one row each time an entry is evaluated; the latest is current.
        ["competition.eligibility_evaluations"] = TableAccess.AppendOnly,
        ["competition.eligibility_overrides"] = TableAccess.AppendOnly,

        // S09-T5a: draws and the structure each made, written once with the draw (D13); the edition names the current one.
        ["competition.draws"] = TableAccess.AppendOnly,
        ["competition.stages"] = TableAccess.AppendOnly,
        ["competition.rounds"] = TableAccess.AppendOnly,
        ["competition.pairings"] = TableAccess.AppendOnly,

        // S09-T5b: the structure's history (draws, publishes, reopens with their reasons).
        ["competition.structure_status_changes"] = TableAccess.AppendOnly,

        // Contests and their sides (S10-T1b1, RLS): a draft may be deleted, a published one never; the generation runs are kept for ever.
        ["operations.contests"] = TableAccess.ReadWrite,
        ["operations.contest_participants"] = TableAccess.ReadWrite,
        ["operations.contest_schedule_versions"] = TableAccess.AppendOnly,
        ["operations.contest_status_changes"] = TableAccess.AppendOnly,

        // Officials' assignments (S11-T3a, RLS): removed, never deleted.
        ["operations.contest_officials"] = TableAccess.ReadWrite,

        // Lineups (S11-T4a1, RLS): a save replaces the draft's players and staff.
        ["operations.contest_lineups"] = TableAccess.ReadWrite,
        ["operations.contest_lineup_players"] = TableAccess.ReadWrite,
        ["operations.contest_lineup_staff"] = TableAccess.ReadWrite,
        ["operations.contest_lineup_revisions"] = TableAccess.AppendOnly,
        ["operations.contest_lineup_status_changes"] = TableAccess.AppendOnly,
        ["operations.contest_readiness_overrides"] = TableAccess.AppendOnly,
        ["operations.fixture_policies"] = TableAccess.ReadWrite,
        ["operations.fixture_generation_runs"] = TableAccess.AppendOnly,

        ["identity.outbox_messages"] = TableAccess.ReadWrite,
        ["registry.outbox_messages"] = TableAccess.ReadWrite,
        ["registry.inbox_messages"] = TableAccess.ReadWrite,
        ["teamops.outbox_messages"] = TableAccess.ReadWrite,
        ["teamops.inbox_messages"] = TableAccess.ReadWrite,
        ["competition.outbox_messages"] = TableAccess.ReadWrite,
        ["competition.inbox_messages"] = TableAccess.ReadWrite,
        ["operations.outbox_messages"] = TableAccess.ReadWrite,
        ["operations.inbox_messages"] = TableAccess.ReadWrite,
        ["identity.inbox_messages"] = TableAccess.ReadWrite,
        ["platform.outbox_messages"] = TableAccess.ReadWrite,
        ["platform.inbox_messages"] = TableAccess.ReadWrite,
        ["config.outbox_messages"] = TableAccess.ReadWrite,
        ["config.inbox_messages"] = TableAccess.ReadWrite,
        ["tenancy.outbox_messages"] = TableAccess.ReadWrite,
        ["tenancy.inbox_messages"] = TableAccess.ReadWrite,
        ["conventions_test.outbox_messages"] = TableAccess.ReadWrite,
        ["conventions_test.inbox_messages"] = TableAccess.ReadWrite,
        ["messaging_test.outbox_messages"] = TableAccess.ReadWrite,
        ["messaging_test.inbox_messages"] = TableAccess.ReadWrite,
        ["messaging_test.probes"] = TableAccess.ReadWrite,
        ["messaging_test.received_probes"] = TableAccess.ReadWrite,
        ["conventions_test.convention_probes"] = TableAccess.ReadWrite,
        ["conventions_test.reference_probes"] = TableAccess.ReadOnly,
        ["conventions_test.append_only_probes"] = TableAccess.AppendOnly,

        // Tenant-owned test tables (S02-T2, RLS): the isolation harness and consumers under RLS.
        ["conventions_test.tenant_probes"] = TableAccess.ReadWrite,
        ["conventions_test.tenant_probe_notes"] = TableAccess.ReadWrite,
        ["conventions_test.tenant_probe_note_marks"] = TableAccess.ReadWrite,
        ["messaging_test.consumed_notes"] = TableAccess.AppendOnly,
    };

    /// <summary>
    /// Deliberate departures from a table's policy for one role, e.g. a platform service that must write a global
    /// table. Key: (table, role); value: the role's privileges on that table and why.
    /// </summary>
    public static IReadOnlyDictionary<(string Table, string Role), (string[] Privileges, string Reason)> Exceptions { get; } =
        new Dictionary<(string Table, string Role), (string[] Privileges, string Reason)>();

    public static string[] Privileges(TableAccess access) => access switch
    {
        TableAccess.ReadWrite => ["SELECT", "INSERT", "UPDATE", "DELETE"],
        TableAccess.ReadOnly => ["SELECT"],
        TableAccess.AppendOnly => ["SELECT", "INSERT"],
        TableAccess.NoAccess => [],
        _ => throw new ArgumentOutOfRangeException(nameof(access), access, null),
    };

    public static string[] RuntimeRoles { get; } = [DatabaseRoles.App, DatabaseRoles.Platform];
}
