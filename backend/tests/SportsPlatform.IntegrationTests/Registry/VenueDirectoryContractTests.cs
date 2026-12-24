using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Registry.VenueRequests;
using AliasKind = SportsPlatform.Modules.Registry.Domain.People.AliasKind;
using DomainStatus = SportsPlatform.Modules.Registry.Domain.Venues.VenueStatus;
using VenueStatus = SportsPlatform.Modules.Registry.Contracts.Venues.VenueStatus;

namespace SportsPlatform.IntegrationTests.Registry;

/// <summary>
/// <see cref="IVenueDirectory"/> (S07 D18, S10 D3): summaries of the scope's tenant's venues, whatever their status;
/// unknown IDs and other tenants' venues are left out. The search finds those a contest can be planned at.
/// </summary>
public sealed class VenueDirectoryContractTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task The_venue_directory_answers_summaries_of_the_scopes_tenant()
    {
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        var bukoto = await SaveVenueAsync(App.Services, kmsa, "Bukoto Community Stadium", supportedVariants: [TestSportDefinitions.TestballFull]);
        var kisaasi = await SaveVenueAsync(App.Services, kmsa, "Kisaasi Recreation Ground", status: DomainStatus.Closed);
        var seeta = await SaveVenueAsync(App.Services, elssc, "Seeta Hill Sports Field");

        var summaries = await DirectoryAsync(kmsa, bukoto.Id, kisaasi.Id, kisaasi.Id, seeta.Id, Guid.CreateVersion7());

        summaries.Select(s => (s.Id, s.Name, s.ShortName, s.TimeZone, s.City, s.Country, string.Join(',', s.SupportedVariants), s.Status, s.Slug)).ShouldBe(
        [
            (bukoto.Id, "Bukoto Community Stadium", (string?)null, "Africa/Kampala", "Kampala", "UG", TestSportDefinitions.TestballFull, VenueStatus.Active, bukoto.Slug),
            (kisaasi.Id, "Kisaasi Recreation Ground", (string?)null, "Africa/Kampala", "Kampala", "UG", "", VenueStatus.Closed, kisaasi.Slug),
        ], ignoreOrder: true);
        (await DirectoryAsync(kmsa)).ShouldBeEmpty();
        (await DirectoryAsync(elssc, bukoto.Id, seeta.Id)).Select(s => s.Id).ShouldBe([seeta.Id]);
    }

    // S10 D3: a fixture's venue candidates, matched as the Venues directory's q.
    [Fact]
    public async Task The_search_finds_open_venues_those_that_list_the_variant_first()
    {
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        var arena = await SaveVenueAsync(App.Services, kmsa, "Bukoto Arena", supportedVariants: [TestSportDefinitions.Testhoop]);
        var stadium = await SaveVenueAsync(App.Services, kmsa, "Bukoto Community Stadium", supportedVariants: [TestSportDefinitions.TestballFull]);
        var ground = await SaveVenueAsync(
            App.Services, kmsa, "Kiwatule Meadow Ground", status: DomainStatus.TemporarilyUnavailable,
            supportedVariants: [TestSportDefinitions.Testhoop, TestSportDefinitions.TestballFull],
            alias: ("Bukoto Meadow", AliasKind.Nickname), identifier: ("UFA", "UFA-PL-88"));
        await SaveVenueAsync(App.Services, kmsa, "Bukoto Old Ground", status: DomainStatus.Closed, supportedVariants: [TestSportDefinitions.TestballFull]);
        await SaveVenueAsync(App.Services, kmsa, "Bukoto Yard", status: DomainStatus.Archived, supportedVariants: [TestSportDefinitions.TestballFull]);
        await SaveVenueAsync(App.Services, elssc, "Bukoto School Field", supportedVariants: [TestSportDefinitions.TestballFull]);

        var all = await SearchAsync(kmsa, " bukoto ", 10);
        all.Items.Select(v => v.Id).ShouldBe([stadium.Id, ground.Id, arena.Id]);
        all.HasMore.ShouldBeFalse();
        all.Items[1].Status.ShouldBe(VenueStatus.TemporarilyUnavailable);

        // The variant decides before the limit does.
        var page = await SearchAsync(kmsa, "bukoto", 2);
        page.Items.Select(v => v.Id).ShouldBe([stadium.Id, ground.Id]);
        page.HasMore.ShouldBeTrue();

        (await SearchAsync(kmsa, "UFA-PL-88", 5)).Items.Select(v => v.Id).ShouldBe([ground.Id]);
        (await SearchAsync(kmsa, "Bukoto Comunity Stadum", 5)).Items[0].Id.ShouldBe(stadium.Id);
        (await SearchAsync(kmsa, "seeta", 5)).Items.ShouldBeEmpty();
    }

    // Every domain status has a contract status of the same name (the mapping is written by hand).
    [Theory]
    [InlineData(DomainStatus.Active)]
    [InlineData(DomainStatus.TemporarilyUnavailable)]
    [InlineData(DomainStatus.Closed)]
    [InlineData(DomainStatus.Archived)]
    public async Task Every_status_maps_to_the_contract_status_of_its_name(DomainStatus status)
    {
        Enum.GetValues<DomainStatus>().Length.ShouldBe(4, "a new venue status needs a row here and a contract value");
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var venue = await SaveVenueAsync(App.Services, kmsa, "Kiwatule Meadow Ground", status: status);

        var summary = (await DirectoryAsync(kmsa, venue.Id)).ShouldHaveSingleItem();

        summary.Status.ToString().ShouldBe(status.ToString());
    }

    private async Task<VenueSearchResult> SearchAsync(Guid tenantId, string text, int limit)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<IVenueDirectory>().SearchAsync(text, TestSportDefinitions.TestballFull, limit, Ct);
    }

    private async Task<IReadOnlyList<VenueSummary>> DirectoryAsync(Guid tenantId, params Guid[] venueIds)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<IVenueDirectory>().GetSummariesAsync(venueIds, Ct);
    }
}
