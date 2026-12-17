using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The <c>COMPETITION</c> scope (S09-T1b; D17): no ancestors; a role can be held at a competition of the tenant that isn't
/// archived; every competition of the tenant is named, whatever its status; and a competition manager held at one
/// competition works on it alone.
/// </summary>
public sealed class CompetitionScopeChainTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    [Fact]
    public async Task A_competition_of_the_tenant_that_isnt_archived_takes_a_role_and_every_one_of_them_is_named()
    {
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        var metroFootballLeague = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var metroWomensLeague = await SaveCompetitionAsync(App.Services, kmsa, "Metro Women's League", status: CompetitionStatus.Inactive);
        var under17Cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup", status: CompetitionStatus.Archived);
        var festival = await SaveCompetitionAsync(App.Services, elssc, "Inter-Schools Football Festival");
        var unknown = Guid.CreateVersion7();

        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(kmsa);
        var chain = scope.ServiceProvider.GetServices<IScopeChainProvider>().Single(p => p.ResourceType == AssignmentScope.Competition);

        (await chain.GetAncestorsAsync(metroFootballLeague.Id, Ct)).ShouldBeEmpty();
        (await chain.ExistsAsync(metroFootballLeague.Id, Ct)).ShouldBeTrue();
        (await chain.ExistsAsync(metroWomensLeague.Id, Ct)).ShouldBeTrue();
        (await chain.ExistsAsync(under17Cup.Id, Ct)).ShouldBeFalse();
        (await chain.ExistsAsync(festival.Id, Ct)).ShouldBeFalse();
        (await chain.ExistsAsync(unknown, Ct)).ShouldBeFalse();
        (await chain.GetNamesAsync([metroFootballLeague.Id, metroWomensLeague.Id, under17Cup.Id, festival.Id, unknown], Ct)).ShouldBe(
            new Dictionary<Guid, string>
            {
                [metroFootballLeague.Id] = "Metro Football League",
                [metroWomensLeague.Id] = "Metro Women's League",
                [under17Cup.Id] = "Metro Under-17 Cup",
            },
            ignoreOrder: true);
    }

    [Fact]
    public async Task A_competition_manager_held_at_one_competition_works_on_it_alone()
    {
        var (kmsa, _) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var metroFootballLeague = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var metroWomensLeague = await SaveCompetitionAsync(App.Services, kmsa, "Metro Women's League");
        var moses = await CreateMemberAsync(
            App.Services, kmsa, "moses.okello@kmsa.example", Ct,
            (IdentityRoles.CompetitionManager, AssignmentScope.Competition, metroFootballLeague.Id));
        using var manager = App.ClientFor(moses.UserId, kmsa);
        var update = new { name = "Metro Football League", shortName = "MFL" };

        using var own = await manager.GetAsync(CompetitionPath(metroFootballLeague.Id), Ct);
        using var ownUpdate = await manager.PutAsJsonAsync(CompetitionPath(metroFootballLeague.Id), update, Ct);
        using var other = await manager.GetAsync(CompetitionPath(metroWomensLeague.Id), Ct);
        using var otherUpdate = await manager.PutAsJsonAsync(
            CompetitionPath(metroWomensLeague.Id), new { name = "Metro Women's League" }, Ct);
        using var list = await manager.GetAsync(CompetitionsPath, Ct);
        using var create = await manager.PostAsJsonAsync(CompetitionsPath, MetroFootballLeague(), Ct);
        using var formats = await manager.GetAsync("/api/admin/v1/formats", Ct);
        using var templates = await manager.GetAsync("/api/admin/v1/ruleset-templates", Ct);

        own.StatusCode.ShouldBe(HttpStatusCode.OK, await own.Content.ReadAsStringAsync(Ct));
        ownUpdate.StatusCode.ShouldBe(HttpStatusCode.OK, await ownUpdate.Content.ReadAsStringAsync(Ct));
        // Another competition, the tenant-wide directory and a new competition aren't theirs (D14, D24).
        foreach (var refused in new[] { other, otherUpdate, list, create })
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        // Formats and templates are granted to every member (D14): the wizard's choices.
        formats.StatusCode.ShouldBe(HttpStatusCode.OK, await formats.Content.ReadAsStringAsync(Ct));
        templates.StatusCode.ShouldBe(HttpStatusCode.OK, await templates.Content.ReadAsStringAsync(Ct));
    }
}
