using System.Net;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;
using RegistryTeamStatus = SportsPlatform.Modules.Registry.Domain.Teams.TeamStatus;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The quick match's team search (S10-T4b; D20): <c>GET …/competitions/{competitionId}/team-candidates</c>, the
/// competition's sport and tenant only, the query's refusals and who may search.
/// </summary>
public sealed class TeamCandidatesTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    [Fact]
    public async Task Candidates_are_the_tenant_s_teams_of_the_competition_s_sport_with_their_status()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var (elssc, _) = await TenantAsync("elssc", IdentityRoles.TenantOwner);
        var friendlies = (await SaveCompetitionAsync(App.Services, kmsa, "Friendlies")).Id;
        var kawempe = await TeamAsync(kmsa, "Kawempe Kites FC", status: RegistryTeamStatus.Suspended);
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC", shortName: "Kestrels");
        var kyebando = await TeamAsync(kmsa, "Kyebando Ravens FC", status: RegistryTeamStatus.Inactive);
        await TeamAsync(kmsa, "Kireka Hoopers", TestballShort);
        await TeamAsync(kmsa, "Kira Old Boys FC", status: RegistryTeamStatus.Archived);
        await TeamAsync(elssc, "Kololo School FC");

        var answer = await owner.ReadJsonAsync(PathOf(friendlies, "k"), Ct);

        var items = answer.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => (i.GetProperty("id").GetGuid(), i.GetProperty("status").GetString()))
            .ShouldBe([(kawempe, "SUSPENDED"), (kestrels, "ACTIVE"), (kyebando, "INACTIVE")]);
        items[1].EnumerateObject().Select(p => p.Name)
            .ShouldBe(["id", "name", "shortName", "code", "genderCategory", "ageGroup", "level", "status"]);
        (items[1].GetProperty("name").GetString(), items[1].GetProperty("shortName").GetString()).ShouldBe(("Kisaasi Kestrels FC", "Kestrels"));
        answer.GetProperty("hasMore").GetBoolean().ShouldBeFalse();

        var page = await owner.ReadJsonAsync(PathOf(friendlies, "k") + "&limit=2", Ct);
        (page.GetProperty("items").GetArrayLength(), page.GetProperty("hasMore").GetBoolean()).ShouldBe((2, true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=%20")]
    [InlineData("?q=kisaasi&limit=0")]
    [InlineData("?q=kisaasi&limit=51")]
    [InlineData("?q=kis%00aasi")]
    public async Task A_bad_query_is_refused(string query)
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var friendlies = (await SaveCompetitionAsync(App.Services, kmsa, "Friendlies")).Id;

        using var response = await owner.GetAsync($"{CompetitionPath(friendlies)}/team-candidates{query}", Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
    }

    // T4's acceptance: a manager of one competition holds no team.read, and finds the teams through this search.
    [Fact]
    public async Task A_competition_manager_searches_for_their_competition_alone()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var (_, stranger) = await TenantAsync("elssc", IdentityRoles.TenantOwner);
        var friendlies = (await SaveCompetitionAsync(App.Services, kmsa, "Friendlies")).Id;
        var cup = (await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup")).Id;
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        using var manager = App.ClientFor((await CreateMemberAsync(
            App.Services, kmsa, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, friendlies))).UserId, kmsa);

        (await manager.ReadJsonAsync(PathOf(friendlies, "kisaasi"), Ct)).GetProperty("items").EnumerateArray()
            .ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(kestrels);
        await RefusedAsync(manager, PathOf(cup, "kisaasi"), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(manager, "/api/admin/v1/teams?q=kisaasi", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        foreach (var role in new[] { IdentityRoles.Registrar, IdentityRoles.Viewer })
        {
            await RefusedAsync(await MemberAsync(kmsa, "kmsa", role), PathOf(friendlies, "kisaasi"), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        await RefusedAsync(stranger, PathOf(friendlies, "kisaasi"), HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
        await RefusedAsync(owner, PathOf(Guid.CreateVersion7(), "kisaasi"), HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
    }

    private static string PathOf(Guid competitionId, string q) => $"{CompetitionPath(competitionId)}/team-candidates?q={Uri.EscapeDataString(q)}";

    private static async Task RefusedAsync(HttpClient client, string path, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(path, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }

    private async Task<Guid> TeamAsync(
        Guid tenant, string name, string variant = TestballFull, RegistryTeamStatus status = RegistryTeamStatus.Active, string? shortName = null) =>
        (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, variant, status: status, shortName: shortName)).Id;
}
