using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Competitions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using TeamRequests = SportsPlatform.IntegrationTests.Registry.TeamRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The migration that adds rosters (S09-T4a1) gives every registration approved before it a DRAFT roster, in every
/// tenant, through forced RLS, with the first row of its history as of the approval; a withdrawn registration gets none.
/// It migrates Competitions down (the roster tables go) and up again; the database ends at the latest migration
/// whatever happens.
/// </summary>
public sealed class RostersMigrationTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private const string _before = "20261218195109_AddRegistrations";

    [Fact]
    public async Task Registrations_approved_before_the_migration_get_a_draft_roster_with_its_history()
    {
        var (kmsa, kmsaOwner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var (elssc, elsscOwner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var kmsaLeague = await LeagueAsync(kmsaOwner);
        var elsscLeague = await LeagueAsync(elsscOwner, "Entebbe Lakeside Schools League");
        var kmsaEdition = IdOf(await CreateEditionAsync(kmsaOwner, kmsaLeague, Edition2027()));
        var elsscEdition = IdOf(await CreateEditionAsync(elsscOwner, elsscLeague, Edition2027()));
        var kestrels = await EnterAsync(kmsaOwner, kmsa, kmsaLeague, kmsaEdition, "Kisaasi Kestrels FC");
        var ntinda = await EnterAsync(kmsaOwner, kmsa, kmsaLeague, kmsaEdition, "Ntinda United FC");
        await DecideAsync(kmsaOwner, kmsaLeague, kmsaEdition, ntinda, "withdraw");
        var lakeside = await EnterAsync(elsscOwner, elssc, elsscLeague, elsscEdition, "Lakeside Juniors FC");

        try
        {
            await MigrateAsync(_before);
            (await QueryAsync(
                DatabaseRoles.Migrator,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'competition' AND table_name LIKE 'roster%'",
                r => r.GetInt64(0))).ShouldBe([0L]);
        }
        finally
        {
            await MigrateAsync(target: null);
        }

        (await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT tenant_id, registration_id, status, checked_rules_version IS NULL FROM competition.rosters",
            r => (r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetBoolean(3)))).ShouldBe(
            [(kmsa, kestrels, "DRAFT", true), (elssc, lakeside, "DRAFT", true)],
            ignoreOrder: true);

        // The first row of each history is the approval's: same actor and instant.
        var approvals = await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT registration_id, actor_kind, actor_id, occurred_at FROM competition.registration_status_changes WHERE to_status = 'APPROVED'",
            r => (r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2), r.GetFieldValue<DateTimeOffset>(3)));
        var histories = await QueryAsync(
            DatabaseRoles.Platform,
            """
            SELECT x.registration_id, h.from_status IS NULL, h.to_status, h.actor_kind, h.actor_id, h.occurred_at
            FROM competition.roster_status_changes h
            JOIN competition.rosters x ON x.tenant_id = h.tenant_id AND x.id = h.roster_id
            """,
            r => (r.GetGuid(0), r.GetBoolean(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? (Guid?)null : r.GetGuid(4), r.GetFieldValue<DateTimeOffset>(5)));
        histories.Select(h => h.Item1).ShouldBe([kestrels, lakeside], ignoreOrder: true);
        histories.ShouldBe(
            approvals.Where(a => a.Item1 == kestrels || a.Item1 == lakeside)
                .Select(a => (a.Item1, true, "DRAFT", a.Item2, a.Item3, a.Item4)).ToList(),
            ignoreOrder: true);

        (await QueryAsync(
            DatabaseRoles.Migrator,
            """
            SELECT relname, relforcerowsecurity FROM pg_class
            WHERE oid IN ('competition.registrations'::regclass, 'competition.registration_status_changes'::regclass,
                          'competition.rosters'::regclass,
                          'competition.roster_entries'::regclass, 'competition.roster_status_changes'::regclass)
            """,
            r => (r.GetString(0), r.GetBoolean(1)))).ShouldBe(
            [("registrations", true), ("registration_status_changes", true), ("rosters", true), ("roster_entries", true), ("roster_status_changes", true)],
            ignoreOrder: true);

        // The app reads them back.
        var roster = await RosterRequests.RosterIdAsync(kmsaOwner, kmsaLeague, kmsaEdition, kestrels);
        roster.ShouldNotBe(Guid.Empty);
    }

    private async Task<Guid> EnterAsync(HttpClient owner, Guid tenant, Guid league, Guid edition, string teamName)
    {
        var team = (await TeamRequests.SaveTeamAsync(App.Services, tenant, teamName, Football)).Id;
        return IdOf(await EnterTeamAsync(owner, league, edition, team));
    }

    private async Task MigrateAsync(string? target)
    {
        var database = App.Services.GetServices<ModuleDatabase>().Single(d => d.Schema == CompetitionsModule.SchemaName);
        await using var context = database.CreateContext(Fixture.ConnectionString(DatabaseRoles.Migrator));
        await context.GetService<IMigrator>().MigrateAsync(target, cancellationToken: Ct);
    }
}
