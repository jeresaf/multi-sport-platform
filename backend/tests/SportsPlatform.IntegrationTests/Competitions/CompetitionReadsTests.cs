using System.Net;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The competition reads (S09-T1a; D18): the directory with its search, filters and pages, one competition, another
/// tenant's, and the roles that read.
/// </summary>
public sealed class CompetitionReadsTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    [Fact]
    public async Task The_directory_is_sorted_by_name_and_leaves_archived_competitions_out_by_default()
    {
        var (kmsa, viewer) = await TenantAsync("kmsa", IdentityRoles.Viewer);
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Women's League");
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        await SaveCompetitionAsync(App.Services, kmsa, "Kampala Schools Cup", status: CompetitionStatus.Archived);
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup", status: CompetitionStatus.Inactive);

        var page = await viewer.ReadJsonAsync(CompetitionsPath, Ct);
        var archived = await viewer.ReadJsonAsync($"{CompetitionsPath}?status=ARCHIVED", Ct);
        var inactive = await viewer.ReadJsonAsync($"{CompetitionsPath}?status=INACTIVE", Ct);

        Names(page).ShouldBe(["Metro Football League", "Metro Under-17 Cup", "Metro Women's League"]);
        page.GetProperty("items")[0].EnumerateObject().Select(p => p.Name).ShouldBe(["id", "variant", "name", "shortName", "slug", "status", "currentEdition"]);
        Names(archived).ShouldBe(["Kampala Schools Cup"]);
        Names(inactive).ShouldBe(["Metro Under-17 Cup"]);
    }

    [Fact]
    public async Task Each_competition_has_its_latest_edition_that_isn_t_cancelled_else_its_latest()
    {
        var (kmsa, viewer) = await TenantAsync("kmsa", IdentityRoles.Viewer);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Women's League");
        await SaveEditionAsync(App.Services, kmsa, league.Id, "2026", EditionStatus.RegistrationClosed, startDate: new DateOnly(2026, 2, 7));
        var season2027 = await SaveEditionAsync(App.Services, kmsa, league.Id, "2027", EditionStatus.RegistrationOpen);
        await SaveEditionAsync(App.Services, kmsa, league.Id, "2027 Play-offs", EditionStatus.Cancelled, startDate: new DateOnly(2027, 9, 4));
        await SaveEditionAsync(App.Services, kmsa, cup.Id, "2026", EditionStatus.Cancelled, startDate: new DateOnly(2026, 3, 7));
        var cup2027 = await SaveEditionAsync(App.Services, kmsa, cup.Id, "2027", EditionStatus.Cancelled);
        // Another tenant's edition, later than every KMSA one, is never anyone's current edition here.
        var (elssc, _) = await TenantAsync("elssc", IdentityRoles.Viewer);
        var festival = await SaveCompetitionAsync(App.Services, elssc, "Inter-Schools Football Festival");
        await SaveEditionAsync(App.Services, elssc, festival.Id, "2027", startDate: new DateOnly(2027, 10, 2));

        var items = (await viewer.ReadJsonAsync(CompetitionsPath, Ct)).GetProperty("items");

        var leagueEdition = items[0].GetProperty("currentEdition");
        leagueEdition.GetProperty("id").GetGuid().ShouldBe(season2027.Id);
        leagueEdition.GetProperty("label").GetString().ShouldBe("2027");
        leagueEdition.GetProperty("status").GetString().ShouldBe("REGISTRATION_OPEN");
        leagueEdition.EnumerateObject().Select(p => p.Name).ShouldBe(["id", "label", "status"]);
        var cupEdition = items[1].GetProperty("currentEdition");
        cupEdition.GetProperty("id").GetGuid().ShouldBe(cup2027.Id);
        cupEdition.GetProperty("status").GetString().ShouldBe("CANCELLED");
        items[2].GetProperty("currentEdition").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        items.GetArrayLength().ShouldBe(3);
    }

    [Theory]
    [InlineData("metro", new[] { "Metro Football League", "Metro Under-17 Cup" })]
    [InlineData("foot", new[] { "Metro Football League" })]
    [InlineData("league", new[] { "Metro Football League" })]
    [InlineData("Métro  Under", new[] { "Metro Under-17 Cup" })]
    [InlineData("cup", new[] { "Metro Under-17 Cup" })]
    [InlineData("netball", new string[0])]
    [InlineData("--", new string[0])]
    public async Task The_search_matches_the_name_or_its_words_by_prefix(string q, string[] expected)
    {
        var (kmsa, viewer) = await TenantAsync("kmsa", IdentityRoles.Viewer);
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");

        var page = await viewer.ReadJsonAsync($"{CompetitionsPath}?q={Uri.EscapeDataString(q)}", Ct);

        Names(page).ShouldBe(expected);
    }

    [Fact]
    public async Task The_variant_filter_and_the_pages_follow_one_another()
    {
        var (kmsa, viewer) = await TenantAsync("kmsa", IdentityRoles.Viewer);
        await TenantTestData.EnableSportAsync(App.Services, kmsa, TestballShort, Ct);
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Sevens Series", variant: TestballShort);
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");
        await SaveCompetitionAsync(App.Services, kmsa, "Metro Women's League");

        var sevens = await viewer.ReadJsonAsync($"{CompetitionsPath}?variant={TestballShort}", Ct);
        var first = await viewer.ReadJsonAsync($"{CompetitionsPath}?variant={TestballFull}&limit=2", Ct);
        var cursor = first.GetProperty("page").GetProperty("nextCursor").GetString()!;
        var second = await viewer.ReadJsonAsync($"{CompetitionsPath}?variant={TestballFull}&limit=2&cursor={Uri.EscapeDataString(cursor)}", Ct);

        Names(sevens).ShouldBe(["Metro Sevens Series"]);
        Names(first).ShouldBe(["Metro Football League", "Metro Under-17 Cup"]);
        first.GetProperty("page").GetProperty("hasMore").GetBoolean().ShouldBeTrue();
        Names(second).ShouldBe(["Metro Women's League"]);
        second.GetProperty("page").GetProperty("hasMore").GetBoolean().ShouldBeFalse();
    }

    [Theory]
    [InlineData("status=DRAFT")]
    [InlineData("limit=0")]
    [InlineData("limit=101")]
    [InlineData("cursor=not-a-cursor")]
    public async Task A_bad_query_value_is_refused(string query)
    {
        var (_, viewer) = await TenantAsync("kmsa", IdentityRoles.Viewer);

        using var response = await viewer.GetAsync($"{CompetitionsPath}?{query}", Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
    }

    [Fact]
    public async Task Another_tenant_s_competition_is_neither_listed_nor_found()
    {
        var (_, kmsaViewer) = await TenantAsync("kmsa", IdentityRoles.Viewer);
        var (elssc, _) = await TenantAsync("elssc", IdentityRoles.TenantOwner);
        var festival = await SaveCompetitionAsync(App.Services, elssc, "Inter-Schools Football Festival");

        var page = await kmsaViewer.ReadJsonAsync(CompetitionsPath, Ct);
        using var read = await kmsaViewer.GetAsync(CompetitionPath(festival.Id), Ct);
        using var history = await kmsaViewer.GetAsync(CompetitionStatusChangesPath(festival.Id), Ct);

        Names(page).ShouldBeEmpty();
        await read.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
        await history.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
    }

    // D14: every tenant-wide role reads competitions, the scorer included.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner)]
    [InlineData(IdentityRoles.TenantAdmin)]
    [InlineData(IdentityRoles.Registrar)]
    [InlineData(IdentityRoles.CompetitionManager)]
    [InlineData(IdentityRoles.ResultsOfficer)]
    [InlineData(IdentityRoles.DataEntry)]
    [InlineData(IdentityRoles.Viewer)]
    [InlineData(IdentityRoles.Scorer)]
    public async Task Every_tenant_wide_role_reads_competitions(string role)
    {
        var (kmsa, client) = await TenantAsync("kmsa", role);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");

        using var list = await client.GetAsync(CompetitionsPath, Ct);
        using var read = await client.GetAsync(CompetitionPath(league.Id), Ct);
        using var history = await client.GetAsync(CompetitionStatusChangesPath(league.Id), Ct);

        (list.StatusCode, read.StatusCode, history.StatusCode).ShouldBe((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK));
    }

    // A member whose only role is a team's reads no competition (S08's team manager; T3 gives the team's door).
    [Fact]
    public async Task A_team_manager_reads_no_competition()
    {
        var (kmsa, _) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var team = await TeamRequests.SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");
        var member = await CreateMemberAsync(
            App.Services, kmsa, "joan.nansubuga@kmsa.example", Ct, AtTeam(IdentityRoles.TeamManager, team.Id));
        var manager = App.ClientFor(member.UserId, kmsa);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");

        using var list = await manager.GetAsync(CompetitionsPath, Ct);
        using var read = await manager.GetAsync(CompetitionPath(league.Id), Ct);

        await list.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await read.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }

    private static List<string?> Names(System.Text.Json.JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("name").GetString())];
}
