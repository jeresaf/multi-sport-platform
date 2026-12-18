using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Tenancy.Features.Access;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// <c>MAX_ACTIVE_EDITIONS</c> (S09 D4; T2 acceptance 3): every edition that isn't cancelled takes a place, whatever its
/// competition; a create at the limit is <c>403 ENTITLEMENT_QUOTA_EXCEEDED</c> ("The limit is N active editions.")
/// under <c>competition.editions:&lt;tenantId&gt;</c>, so two creates at the limit don't both pass; a cancelled edition
/// frees its place. STANDARD allows eight; ELSSC's event pass is an override of one (pilot-customer.md).
/// </summary>
public sealed class EditionQuotaTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    [Fact]
    public async Task The_ninth_active_edition_is_refused_on_standard_and_a_cancelled_one_frees_a_place()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Under-17 Cup");
        for (var year = 2020; year < 2027; year++)
        {
            await SaveEditionAsync(App.Services, kmsa, year % 2 == 0 ? league : cup, $"{year}");
        }

        var eighth = await CreateEditionAsync(owner, league, Edition2027());
        using var ninth = await owner.PostAsJsonAsync(EditionsPath(cup), Edition2027(), Ct);

        var problem = await ninth.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "ENTITLEMENT_QUOTA_EXCEEDED");
        problem.GetProperty("detail").GetString().ShouldBe("The limit is 8 active editions.");
        (await CountAsync(kmsa)).ShouldBe(8);

        await CancelEditionAsync(owner, league, IdOf(eighth), "Season moved to 2028");
        await CreateEditionAsync(owner, cup, Edition2027());
        (await CountAsync(kmsa)).ShouldBe(9);
    }

    [Fact]
    public async Task Elssc_s_event_pass_allows_one_active_edition()
    {
        var (elssc, owner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await OverrideAsync(elssc, limit: 1);
        var festival = await LeagueAsync(owner, "Inter-Schools Football Festival");

        await CreateEditionAsync(owner, festival, Edition2027());
        using var second = await owner.PostAsJsonAsync(EditionsPath(festival), Edition2027("2028"), Ct);

        var problem = await second.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "ENTITLEMENT_QUOTA_EXCEEDED");
        problem.GetProperty("detail").GetString().ShouldBe("The limit is 1 active edition.");
    }

    // D22: the count and the save happen under the editions' lock, so the second create sees the first's edition.
    [Fact]
    public async Task Two_creates_at_the_limit_do_not_both_pass()
    {
        var (elssc, owner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await OverrideAsync(elssc, limit: 1);
        var festival = await LeagueAsync(owner, "Inter-Schools Football Festival");

        var responses = await Task.WhenAll(
            owner.PostAsJsonAsync(EditionsPath(festival), Edition2027(), Ct),
            owner.PostAsJsonAsync(EditionsPath(festival), Edition2027("2028"), Ct));

        responses.Select(r => r.StatusCode).OrderBy(s => s).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Forbidden]);
        foreach (var response in responses)
        {
            response.Dispose();
        }

        (await CountAsync(elssc)).ShouldBe(1);
    }

    private async Task<int> CountAsync(Guid tenantId)
    {
        await using var scope = ScopeFor(App.Services, tenantId, out var context);
        return await context.Set<Edition>().CountAsync(Ct);
    }

    private async Task OverrideAsync(Guid tenantId, int limit)
    {
        await ExecuteAsync(
            DatabaseRoles.App,
            $"SELECT set_config('app.tenant_id', '{tenantId}', false); " +
            "INSERT INTO tenancy.tenant_entitlement_overrides (id, tenant_id, entitlement_code, value, reason, " +
            "created_at, created_by, updated_at, updated_by) " +
            $"VALUES ('{Guid.CreateVersion7()}', '{tenantId}', 'MAX_ACTIVE_EDITIONS', '{{\"limit\": {limit}}}', " +
            "'Event pass: one active edition', " +
            $"now(), '{TenantTestData.StaffId}', now(), '{TenantTestData.StaffId}')");
        App.Services.GetRequiredService<TenantAccessCache>().Clear(tenantId);
    }
}
