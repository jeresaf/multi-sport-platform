using System.Net;
using System.Net.Http.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Identity.Features.Account.GetMe;
using SportsPlatform.Modules.Identity.Features.Capabilities.GetTenantCapabilities;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.MemberRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;

namespace SportsPlatform.IntegrationTests.Identity;

/// <summary>
/// A member whose only role is at a team (S08 D14, Q61; T3's third acceptance box): they read <c>me</c>, the tenant's
/// settings, the sports and the capabilities (tenant-wide and for their team), the reads granted to every member; a
/// tenant-wide read such as <c>GET /people</c> stays <c>403</c>, and a suspended member reads none of it.
/// </summary>
public sealed class TeamOnlyMemberTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _settingsPath = "/api/admin/v1/tenant/settings";
    private const string _sportsPath = "/api/admin/v1/sports";
    private const string _tenantSportsPath = "/api/admin/v1/tenant/sports";
    private const string _capabilitiesPath = "/api/admin/v1/me/capabilities";

    [Fact]
    public async Task A_team_only_member_reads_me_and_the_context_but_nothing_tenant_wide_else()
    {
        var (kmsa, _) = await KmsaWithOwnerAsync();
        var kestrels = await SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");
        var joan = await CreateMemberAsync(App.Services, kmsa, "joan.nansubuga@kmsa.example", Ct, AtTeam(IdentityRoles.TeamManager, kestrels.Id));
        using var manager = App.ClientFor(joan.UserId, kmsa);

        var me = (await manager.GetFromJsonAsync<MeResponse>(AccountTestData.MePath, Json, Ct)).ShouldNotBeNull();
        me.Tenants.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            t => t.TenantId.ShouldBe(kmsa),
            t => t.Roles.ShouldBe([IdentityRoles.TeamManager]),
            t => t.Assignments.ShouldBe([new MeAssignmentResponse(IdentityRoles.TeamManager, AssignmentScope.Team, kestrels.Id)]));

        foreach (var path in new[] { _settingsPath, _sportsPath, _tenantSportsPath })
        {
            using var read = await manager.GetAsync(path, Ct);
            read.StatusCode.ShouldBe(HttpStatusCode.OK, $"{path}: {await read.Content.ReadAsStringAsync(Ct)}");
        }

        // Tenant-wide, only what every member reads; for the team, the team manager's actions too (Q65).
        var tenantWide = await CapabilitiesAsync(manager, string.Empty);
        tenantWide.Actions.ShouldBe(
            ["format.read", "ruleset.read", "sport.read", "tenant.capabilities.read", "tenant.settings.read", "tenant.sport.read"], ignoreOrder: true);
        var atTeam = await CapabilitiesAsync(manager, $"?scopeType=TEAM&scopeId={kestrels.Id}");
        atTeam.Actions.ShouldContain("player_membership.create");
        atTeam.Actions.ShouldContain("tenant.settings.read");
        atTeam.Actions.ShouldNotContain("person.read");

        foreach (var path in new[] { "/api/admin/v1/people", MembersPath, "/api/admin/v1/teams" })
        {
            using var refused = await manager.GetAsync(path, Ct);
            await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    [Fact]
    public async Task A_suspended_team_only_member_reads_none_of_the_context()
    {
        var (kmsa, owner) = await KmsaWithOwnerAsync();
        var kestrels = await SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");
        var joan = await CreateMemberAsync(App.Services, kmsa, "joan.nansubuga@kmsa.example", Ct, AtTeam(IdentityRoles.TeamManager, kestrels.Id));
        using var ownerClient = App.ClientFor(owner.UserId, kmsa);
        (await ownerClient.SuspendAsync(joan.MembershipId, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var manager = App.ClientFor(joan.UserId, kmsa);

        foreach (var path in new[] { _settingsPath, _sportsPath, _tenantSportsPath, _capabilitiesPath })
        {
            using var refused = await manager.GetAsync(path, Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, path);
        }

        (await manager.GetFromJsonAsync<MeResponse>(AccountTestData.MePath, Json, Ct)).ShouldNotBeNull().Tenants.ShouldBeEmpty();
    }

    private static async Task<TenantCapabilitiesResponse> CapabilitiesAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"{_capabilitiesPath}{query}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<TenantCapabilitiesResponse>(Json, Ct)).ShouldNotBeNull();
    }

    private async Task<(Guid Tenant, Member Owner)> KmsaWithOwnerAsync()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        return (kmsa, await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner)));
    }
}
