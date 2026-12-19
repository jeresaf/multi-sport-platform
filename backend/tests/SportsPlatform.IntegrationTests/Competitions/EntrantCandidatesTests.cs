using System.Net;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;
using RegistryTeamStatus = SportsPlatform.Modules.Registry.Domain.Teams.TeamStatus;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The direct entry's team search (S09-T3b; D16, D18): <c>GET …/editions/{editionId}/entrant-candidates</c>, the
/// competition's variant only, each team with its registration that holds its place, the query's refusals and the roles.
/// </summary>
public sealed class EntrantCandidatesTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    private async Task<Guid> TeamAsync(
        Guid tenant, string name, string variant = TestballFull, RegistryTeamStatus status = RegistryTeamStatus.Active) =>
        (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, variant, status: status)).Id;

    private static string Query(string q, int? limit = null) =>
        "?q=" + Uri.EscapeDataString(q) + (limit is { } l ? $"&limit={l}" : string.Empty);

    [Fact]
    public async Task Candidates_are_the_competition_s_sport_s_teams_with_their_place_in_the_edition()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var edition = await SaveEditionAsync(App.Services, kmsa, league.Id, "2027", EditionStatus.RegistrationOpen);
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var kawempe = await TeamAsync(kmsa, "Kawempe Kites FC", status: RegistryTeamStatus.Suspended);
        var kyebando = await TeamAsync(kmsa, "Kyebando Ravens FC");
        await TeamAsync(kmsa, "Kireka Hoopers", TestballShort);
        await TeamAsync(kmsa, "Kira Old Boys FC", status: RegistryTeamStatus.Archived);
        var entered = await EnterTeamAsync(owner, league.Id, edition.Id, kestrels);
        await DecideAsync(owner, league.Id, edition.Id, (await EnterTeamAsync(owner, league.Id, edition.Id, kyebando)).GetProperty("id").GetGuid(), "withdraw");

        var answer = await owner.ReadJsonAsync(EntrantCandidatesPath(league.Id, edition.Id) + Query("k"), Ct);

        var items = answer.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("id").GetGuid()).ShouldBe([kawempe, kestrels, kyebando]);
        answer.GetProperty("hasMore").GetBoolean().ShouldBeFalse();
        (items[0].GetProperty("status").GetString(), items[0].GetProperty("registration").ValueKind)
            .ShouldBe(("SUSPENDED", JsonValueKind.Null));
        (items[1].GetProperty("registration").GetProperty("id").GetGuid(), items[1].GetProperty("registration").GetProperty("status").GetString())
            .ShouldBe((entered.GetProperty("id").GetGuid(), "APPROVED"));
        items[1].GetProperty("name").GetString().ShouldBe("Kisaasi Kestrels FC");
        items[2].GetProperty("registration").ValueKind.ShouldBe(JsonValueKind.Null);

        var page = await owner.ReadJsonAsync(EntrantCandidatesPath(league.Id, edition.Id) + Query("k", 2), Ct);
        (page.GetProperty("items").GetArrayLength(), page.GetProperty("hasMore").GetBoolean()).ShouldBe((2, true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=%20")]
    [InlineData("?q=kisaasi&limit=0")]
    [InlineData("?q=kisaasi&limit=51")]
    [InlineData("?q=kisaasi&limit=ten")]
    [InlineData("?q=kis%00aasi")]
    public async Task A_bad_query_is_refused(string query)
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var edition = await SaveEditionAsync(App.Services, kmsa, league.Id, "2027");

        using var response = await owner.GetAsync(EntrantCandidatesPath(league.Id, edition.Id) + query, Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
    }

    [Fact]
    public async Task Another_competition_s_edition_is_not_found_and_only_those_who_enter_teams_search()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var cup = await SaveCompetitionAsync(App.Services, kmsa, "Kampala Football Cup");
        var edition = await SaveEditionAsync(App.Services, kmsa, league.Id, "2027");
        var manager = App.ClientFor((await CreateMemberAsync(
            App.Services, kmsa, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, league.Id))).UserId, kmsa);
        var registrar = await MemberAsync(kmsa, "kmsa", IdentityRoles.Registrar);

        using var wrongCompetition = await owner.GetAsync(EntrantCandidatesPath(cup.Id, edition.Id) + Query("kisaasi"), Ct);
        using var registrarSearches = await registrar.GetAsync(EntrantCandidatesPath(league.Id, edition.Id) + Query("kisaasi"), Ct);
        using var managerSearches = await manager.GetAsync(EntrantCandidatesPath(league.Id, edition.Id) + Query("kisaasi"), Ct);

        await wrongCompetition.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        await registrarSearches.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        managerSearches.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
