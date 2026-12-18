using System.Text.Json;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>What the edition tests share: a tenant with football enabled beside the test sport, and a football league.</summary>
public abstract class EditionsTest(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    /// <summary><see cref="CompetitionsTest.TenantAsync"/> with the seeded football variant enabled too.</summary>
    protected async Task<(Guid Tenant, HttpClient Client)> FootballTenantAsync(string slug, string role)
    {
        var (tenant, client) = await TenantAsync(slug, role);
        await TenantTestData.EnableSportAsync(App.Services, tenant, Football, Ct);
        return (tenant, client);
    }

    /// <summary>Metro Football League in football, created over HTTP; its ID.</summary>
    protected static async Task<Guid> LeagueAsync(HttpClient client, string name = "Metro Football League")
    {
        var body = MetroFootballLeague();
        body["variant"] = Football;
        body["name"] = name;
        var competition = await CreateCompetitionAsync(client, body);
        return competition.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Marks an edition cancelled in the database: the lifecycle comes with S09-T2c, and a cancelled edition is what the
    /// label and quota rules look past.
    /// </summary>
    protected Task<int> CancelDirectlyAsync(Guid tenantId, Guid editionId) => ExecuteAsync(
        DatabaseRoles.App,
        $"SELECT set_config('app.tenant_id', '{tenantId}', false); " +
        $"UPDATE competition.editions SET status = 'CANCELLED' WHERE id = '{editionId}'");

    protected static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();
}
