using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
/// The migration that adds the structure's history (S09-T5b) gives every draw made before it a row, in every tenant,
/// through forced RLS: from <c>NONE</c> for an edition's first draw and <c>DRAFT</c> for a later one, by whoever drew it,
/// in the order drawn. It migrates Competitions down (the table goes) and up again; the database ends at the latest
/// migration whatever happens.
/// </summary>
public sealed class StructureHistoryMigrationTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private const string _before = "20261222042833_AddStructure";

    [Fact]
    public async Task Draws_made_before_the_migration_get_their_rows_in_the_order_drawn()
    {
        var (kmsa, kmsaOwner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var (elssc, elsscOwner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var kmsaLeague = await LeagueAsync(kmsaOwner);
        var elsscLeague = await LeagueAsync(elsscOwner, "Entebbe Lakeside Schools League");
        var kmsaEdition = await EditionWithEntrantsAsync(kmsaOwner, kmsa, kmsaLeague, "Kisaasi Kestrels FC", "Ntinda Swifts FC");
        var elsscEdition = await EditionWithEntrantsAsync(elsscOwner, elssc, elsscLeague, "Lakeside Juniors FC", "Kigungu Gulls FC");
        var kmsaFirst = await DrawAsync(kmsaOwner, kmsaLeague, kmsaEdition);
        var kmsaSecond = await DrawAsync(kmsaOwner, kmsaLeague, kmsaEdition);
        var elsscDraw = await DrawAsync(elsscOwner, elsscLeague, elsscEdition);

        try
        {
            await MigrateAsync(_before);
            (await QueryAsync(
                DatabaseRoles.Migrator,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'competition' AND table_name = 'structure_status_changes'",
                r => r.GetInt64(0))).ShouldBe([0L]);
        }
        finally
        {
            await MigrateAsync(target: null);
        }

        var rows = await QueryAsync(
            DatabaseRoles.Platform,
            """
            SELECT h.tenant_id, h.edition_id, h.draw_id, h.from_status, h.to_status, h.reason IS NULL, h.actor_kind,
                   h.actor_id = d.drawn_by, h.occurred_at = d.drawn_at
            FROM competition.structure_status_changes h
            JOIN competition.draws d ON d.tenant_id = h.tenant_id AND d.id = h.draw_id
            ORDER BY h.sequence
            """,
            r => (r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetString(6),
                r.GetBoolean(7), r.GetBoolean(8)));
        rows.Where(r => r.Item1 == kmsa).Select(r => (r.Item2, r.Item3, r.Item4, r.Item5)).ShouldBe(
        [
            (kmsaEdition, kmsaFirst, "NONE", "DRAFT"),
            (kmsaEdition, kmsaSecond, "DRAFT", "DRAFT"),
        ]);
        rows.Where(r => r.Item1 == elssc).Select(r => (r.Item2, r.Item3, r.Item4, r.Item5))
            .ShouldBe([(elsscEdition, elsscDraw, "NONE", "DRAFT")]);
        rows.ShouldAllBe(r => r.Item6 && r.Item7 == "USER" && r.Item8 && r.Item9);

        (await QueryAsync(
            DatabaseRoles.Migrator,
            """
            SELECT relname, relforcerowsecurity FROM pg_class
            WHERE oid IN ('competition.draws'::regclass, 'competition.structure_status_changes'::regclass)
            """,
            r => (r.GetString(0), r.GetBoolean(1)))).ShouldBe([("draws", true), ("structure_status_changes", true)], ignoreOrder: true);

        // The app publishes on top of the copied history.
        using var publish = await kmsaOwner.PostAsJsonAsync($"{EditionPath(kmsaLeague, kmsaEdition)}/structure/publish", new { }, Ct);
        publish.StatusCode.ShouldBe(HttpStatusCode.OK, await publish.Content.ReadAsStringAsync(Ct));
    }

    private async Task<Guid> EditionWithEntrantsAsync(HttpClient owner, Guid tenant, Guid league, params string[] teamNames)
    {
        var edition = IdOf(await CreateEditionAsync(owner, league, Edition2027()));
        foreach (var name in teamNames)
        {
            var team = (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, Football)).Id;
            await EnterTeamAsync(owner, league, edition, team);
        }

        return edition;
    }

    private static async Task<Guid> DrawAsync(HttpClient owner, Guid league, Guid edition)
    {
        using var response = await owner.PostAsJsonAsync($"{EditionPath(league, edition)}/structure/draw", new { }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("draw").GetProperty("id").GetGuid();
    }

    private async Task MigrateAsync(string? target)
    {
        var database = App.Services.GetServices<ModuleDatabase>().Single(d => d.Schema == CompetitionsModule.SchemaName);
        await using var context = database.CreateContext(Fixture.ConnectionString(DatabaseRoles.Migrator));
        await context.GetService<IMigrator>().MigrateAsync(target, cancellationToken: Ct);
    }
}
