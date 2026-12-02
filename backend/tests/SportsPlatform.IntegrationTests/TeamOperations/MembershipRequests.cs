using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>Paths and requests of player memberships (S08 D17), and the data the tests start from.</summary>
public static class MembershipRequests
{
    public static string MembershipsPath(Guid teamId) => $"/api/admin/v1/teams/{teamId}/player-memberships";

    public static string MembershipPath(Guid teamId, Guid membershipId) => $"{MembershipsPath(teamId)}/{membershipId}";

    /// <summary>Adds a membership and answers it (201 expected).</summary>
    public static async Task<JsonElement> AddPlayerAsync(HttpClient client, Guid teamId, object body)
    {
        using var response = await client.PostAsJsonAsync(MembershipsPath(teamId), body, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A person of <paramref name="tenantId"/> with an <c>ACTIVE</c> athlete profile in each of <paramref name="variants"/>
    /// (primary position <c>TB_STRIKER</c> in testball), saved directly (the test's starting point).
    /// </summary>
    public static async Task<Person> SavePlayerAsync(
        IServiceProvider services, Guid tenantId, PersonBiodata biodata, params string[] variants)
    {
        await using var scope = RegistryTestData.ScopeFor(services, tenantId, out var context);
        var person = RegistryTestData.NewPerson(biodata);
        foreach (var variant in variants.Length == 0 ? [TestballFull] : variants)
        {
            var position = variant == Testhoop ? "TH_FORWARD" : "TB_STRIKER";
            person.AddAthleteProfile(variant, new AthleteProfileDetails(position, [], null, null), SystemActor.Instance, RegistryTestData.Now)
                .IsSuccess.ShouldBeTrue();
        }

        context.Add(person);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return person;
    }

    /// <summary>The memberships of <paramref name="tenantId"/> as stored, with their histories.</summary>
    public static async Task<List<PlayerMembership>> StoredMembershipsAsync(IServiceProvider services, Guid tenantId)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        return await context.Set<PlayerMembership>().AsNoTracking().Include(m => m.StatusHistory)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}

/// <summary>
/// A tenant of the tests (active, Africa/Kampala, <see cref="TestballFull"/> and <see cref="Testhoop"/> enabled) on an app
/// with the test sports' definitions, and a client of a member holding a role tenant-wide.
/// </summary>
public sealed class MembershipTenant : IAsyncDisposable
{
    private MembershipTenant(WebApplicationFactory<Program> app, Guid tenantId, HttpClient client)
    {
        App = app;
        TenantId = tenantId;
        Client = client;
    }

    public WebApplicationFactory<Program> App { get; }

    public Guid TenantId { get; }

    public HttpClient Client { get; }

    /// <summary>The tenant's today when the test clock starts (2026-10-17, 12:00 in Kampala).</summary>
    public static DateOnly Today { get; } = new(2026, 10, 17);

    public static async Task<MembershipTenant> CreateAsync(TestApp testApp, string slug, string role)
    {
        ArgumentNullException.ThrowIfNull(testApp);
        var ct = TestContext.Current.CancellationToken;
        testApp.Authorization.UseIdentityRoles();
        var tenant = await TenantTestData.SaveTenantAsync(testApp.Services, slug, TenantStatus.Active, ct);
        await TenantTestData.EnableSportAsync(testApp.Services, tenant, TestballFull, ct);
        await TenantTestData.EnableSportAsync(testApp.Services, tenant, Testhoop, ct);
        var app = AppWithTestSports(testApp);
        return new(app, tenant, await ClientAsync(app, testApp.Services, tenant, role, slug));
    }

    /// <summary>A client of another member of the tenant, holding <paramref name="role"/> tenant-wide.</summary>
    public Task<HttpClient> MemberAsync(IServiceProvider services, string role, string domain) =>
        ClientAsync(App, services, TenantId, role, domain);

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
    }

    private static async Task<HttpClient> ClientAsync(
        WebApplicationFactory<Program> app, IServiceProvider services, Guid tenantId, string role, string domain)
    {
        var member = await CreateMemberAsync(services, tenantId, MailboxOf(role, $"{domain}.example"), TestContext.Current.CancellationToken, TenantWide(role));
        var client = app.CreateClient().AsUser(member.UserId);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantId.ToString());
        return client;
    }
}
