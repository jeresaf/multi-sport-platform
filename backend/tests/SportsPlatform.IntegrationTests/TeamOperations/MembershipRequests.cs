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
using SportsPlatform.Modules.Identity.Domain.Roles;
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

    public const string TeamPolicyPath = "/api/admin/v1/team-policies";

    /// <summary>Corrects a membership and answers it (200 expected).</summary>
    public static async Task<JsonElement> UpdatePlayerAsync(HttpClient client, Guid teamId, Guid membershipId, object body)
    {
        using var response = await client.PutAsJsonAsync(MembershipPath(teamId, membershipId), body, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        response.Headers.ETag.ShouldNotBeNull();
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Holds <c>teamops.memberships:&lt;tenantId&gt;</c> until every request waits on it (S08 D22), then lets them run and
    /// answers their responses (the caller disposes them).
    /// </summary>
    public static Task<HttpResponseMessage[]> AllUnderTheLockAsync(
        IServiceProvider services, Guid tenantId, params Func<Task<HttpResponseMessage>>[] requests) =>
        AllUnderLockAsync(services, tenantId, $"teamops.memberships:{tenantId}", requests);

    /// <summary>As <see cref="AllUnderTheLockAsync"/>, holding the advisory lock <paramref name="key"/> (S08 D22).</summary>
    public static async Task<HttpResponseMessage[]> AllUnderLockAsync(
        IServiceProvider services, Guid tenantId, string key, params Func<Task<HttpResponseMessage>>[] requests)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var holding = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        await using var held = await holding.Database.BeginTransactionAsync(ct);
        await holding.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);

        var running = requests.Select(request => request()).ToArray();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (await WaitingOnAdvisoryLocksAsync(holding) < running.Length)
        {
            running.ShouldAllBe(request => !request.IsCompleted, $"A request finished without waiting for {key}.");
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, $"The requests never all waited on {key}.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
        }

        await held.CommitAsync(ct);
        return await Task.WhenAll(running);
    }

    private static Task<int> WaitingOnAdvisoryLocksAsync(TeamOperationsDbContext context) =>
        context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())")
            .SingleAsync(TestContext.Current.CancellationToken);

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

    private int _policyChanges;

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

    /// <summary>Sets the tenant's team rules (S08 D11) through the API, as its admin.</summary>
    public async Task UsePolicyAsync(IServiceProvider services, string membershipConcurrency, string shirtNumberClash)
    {
        // A new admin each time: a test may change the rules more than once.
        using var admin = await MemberAsync(services, IdentityRoles.TenantAdmin, $"rules{++_policyChanges}");
        using var current = await admin.GetAsync(MembershipRequests.TeamPolicyPath, TestContext.Current.CancellationToken);
        var version = (await current.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("version").GetUInt32();
        using var response = await admin.PutAsJsonAsync(
            MembershipRequests.TeamPolicyPath, new { membershipConcurrency, shirtNumberClash, version }, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A client of another member of the tenant, holding <paramref name="role"/> tenant-wide.</summary>
    public Task<HttpClient> MemberAsync(IServiceProvider services, string role, string domain) =>
        ClientAsync(App, services, TenantId, role, domain);

    /// <summary>A client of another member of the tenant, holding <c>TEAM_MANAGER</c> at <paramref name="teamIds"/> only (S08 D14).</summary>
    public async Task<HttpClient> TeamManagerAsync(IServiceProvider services, string email, params Guid[] teamIds)
    {
        var member = await CreateMemberAsync(
            services, TenantId, email, TestContext.Current.CancellationToken, [.. teamIds.Select(team => AtTeam(IdentityRoles.TeamManager, team))]);
        var client = App.CreateClient().AsUser(member.UserId);
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantId.ToString());
        return client;
    }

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
