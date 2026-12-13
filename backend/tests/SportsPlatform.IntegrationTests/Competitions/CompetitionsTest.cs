using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>What the competition tests share: a tenant with the test sport and members with real roles.</summary>
public abstract class CompetitionsTest(PostgresFixture fixture) : DatabaseTest(fixture)
{
    /// <summary>An active tenant with the test sport enabled, and a client of a member with <paramref name="role"/> tenant-wide.</summary>
    protected async Task<(Guid Tenant, HttpClient Client)> TenantAsync(string slug, string role)
    {
        App.Authorization.UseIdentityRoles();
        var tenant = await TenantTestData.SaveTenantAsync(App.Services, slug, TenantStatus.Active, Ct);
        await TenantTestData.EnableSportAsync(App.Services, tenant, TestballFull, Ct);
        return (tenant, await MemberAsync(tenant, slug, role));
    }

    /// <summary>A client of another member of <paramref name="tenant"/> with <paramref name="role"/> tenant-wide.</summary>
    protected async Task<HttpClient> MemberAsync(Guid tenant, string slug, string role)
    {
        var member = await CreateMemberAsync(App.Services, tenant, MailboxOf(role, $"{slug}.example"), Ct, TenantWide(role));
        return App.ClientFor(member.UserId, tenant);
    }
}
