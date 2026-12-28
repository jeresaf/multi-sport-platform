using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// <see cref="ICompetitionDirectory"/> (S10 D3): editions with their competition, by ID or by slugs, whatever their status,
/// and the archived competitions; other tenants' are never answered.
/// </summary>
public sealed class CompetitionDirectoryContractTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    [Fact]
    public async Task Editions_read_by_id_with_their_competition_s_names_slug_and_whether_it_is_archived()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Challenge Cup");
        var draft = IdOf(await CreateEditionAsync(owner, league, Edition2027()));
        var cancelled = IdOf(await CreateEditionAsync(owner, league, Edition2027("2028")));
        await CancelEditionAsync(owner, league, cancelled, "No season");
        var archived = IdOf(await CreateEditionAsync(owner, cup, Edition2027()));
        await MoveCompetitionAsync(owner, cup, "ARCHIVED", "No longer played");
        var logo = Guid.CreateVersion7();
        await using (var scope = ScopeFor(App.Services, kmsa, out var context))
        {
            (await context.Set<Competition>().SingleAsync(c => c.Id == league, Ct)).SetLogo(logo).IsSuccess.ShouldBeTrue();
            await context.SaveChangesAsync(Ct);
        }

        var (elssc, otherOwner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var other = IdOf(await CreateEditionAsync(otherOwner, await LeagueAsync(otherOwner), Edition2027()));
        Guid[] asked = [draft, cancelled, archived, archived, other, Guid.CreateVersion7()];

        var found = await ReadAsync(kmsa, directory => directory.GetEditionsAsync(asked, Ct));

        // As created over HTTP: the slugs and short name are the admin read's.
        var stored = await owner.ReadJsonAsync(CompetitionPath(league), Ct);
        var metro = new CompetitionSummary(
            league, "Metro Football League", stored.GetProperty("shortName").GetString(), stored.GetProperty("slug").GetString()!, Football, logo, false);
        found.Count.ShouldBe(3);
        found.Single(e => e.Id == draft).ShouldBe(new EditionSummary(
            draft, "2027", "2027", new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), EditionState.Draft, metro));
        var second = found.Single(e => e.Id == cancelled);
        (second.Label, second.Status, second.Competition).ShouldBe(("2028", EditionState.Cancelled, metro));
        var third = found.Single(e => e.Id == archived).Competition;
        (third.Id, third.Name, third.IsArchived).ShouldBe((cup, "Metro Challenge Cup", true));
        (await ReadAsync(kmsa, directory => directory.GetEditionsAsync([], Ct))).ShouldBeEmpty();
        (await ReadAsync(elssc, directory => directory.GetEditionsAsync(asked, Ct))).Select(e => e.Id).ShouldBe([other]);
    }

    [Fact]
    public async Task An_edition_is_found_by_its_competition_s_slug_and_its_own()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Challenge Cup");
        var leagueEdition = IdOf(await CreateEditionAsync(owner, league, Edition2027()));
        var cupEdition = IdOf(await CreateEditionAsync(owner, cup, Edition2027()));
        await CreateEditionAsync(owner, cup, Edition2027("2028"));
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        (await FindAsync(kmsa, "metro-football-league", "2027"))!.Id.ShouldBe(leagueEdition);
        (await FindAsync(kmsa, "metro-challenge-cup", "2027"))!.Id.ShouldBe(cupEdition);
        (await FindAsync(kmsa, "metro-football-league", "2028")).ShouldBeNull();
        (await FindAsync(kmsa, "metro-shield", "2027")).ShouldBeNull();
        (await FindAsync(elssc, "metro-football-league", "2027")).ShouldBeNull();
    }

    [Fact]
    public async Task Only_the_scope_s_tenant_s_archived_competitions_are_listed()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        await LeagueAsync(owner);
        var inactive = await LeagueAsync(owner, "Metro Shield");
        var archived = await LeagueAsync(owner, "Metro Challenge Cup");
        await MoveCompetitionAsync(owner, inactive, "INACTIVE", "Paused");
        await MoveCompetitionAsync(owner, archived, "ARCHIVED", "No longer played");
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        (await ReadAsync(kmsa, directory => directory.ListArchivedIdsAsync(Ct))).ShouldBe([archived]);
        (await ReadAsync(elssc, directory => directory.ListArchivedIdsAsync(Ct))).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_competition_exists_in_its_own_tenant_whatever_its_status()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var archived = await LeagueAsync(owner, "Metro Challenge Cup");
        await MoveCompetitionAsync(owner, archived, "ARCHIVED", "No longer played");
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        (await ReadAsync(kmsa, directory => directory.ExistsAsync(archived, Ct))).ShouldBeTrue();
        (await ReadAsync(kmsa, directory => directory.ExistsAsync(Guid.CreateVersion7(), Ct))).ShouldBeFalse();
        (await ReadAsync(elssc, directory => directory.ExistsAsync(archived, Ct))).ShouldBeFalse();
    }

    // The mapping is written by hand; S13 adds statuses.
    [Fact]
    public void Every_edition_status_has_a_contract_state_of_its_name() =>
        Enum.GetNames<EditionState>().ShouldBe(Enum.GetNames<EditionStatus>());

    private Task<EditionSummary?> FindAsync(Guid tenantId, string competitionSlug, string editionSlug) =>
        ReadAsync(tenantId, directory => directory.FindEditionAsync(competitionSlug, editionSlug, Ct));

    private async Task<T> ReadAsync<T>(Guid tenantId, Func<ICompetitionDirectory, Task<T>> read)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await read(scope.ServiceProvider.GetRequiredService<ICompetitionDirectory>());
    }
}
