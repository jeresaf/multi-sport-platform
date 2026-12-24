using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Infrastructure;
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

    /// <summary>The 2027 edition with registration (teams apply) instead of direct entry.</summary>
    protected static Dictionary<string, object?> RegistrationEdition(string label = "2027")
    {
        var body = Edition2027(label);
        body["entryMode"] = "REGISTRATION";
        return body;
    }

    /// <summary>The tenant's edition rules events in the Competitions outbox, in order.</summary>
    protected async Task<List<OutboxMessage>> RulesEventsAsync(Guid tenantId) =>
        [.. (await EditionEventsAsync(tenantId)).Where(m => m.EventName != "EditionCancelled")];

    /// <summary>The tenant's edition events (rules and cancelling) in the Competitions outbox, in order.</summary>
    protected async Task<List<OutboxMessage>> EditionEventsAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.EventName == "EditionRulesFrozen" || m.EventName == "EditionRulesAmended" || m.EventName == "EditionCancelled")
            .OrderBy(m => m.Sequence)
            .ToListAsync(Ct);
    }

    protected static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();
}
