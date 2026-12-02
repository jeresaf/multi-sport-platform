using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// A team's players (S08-T1a; D17): the list (open by default, by status, on a day) in shirt-number order, one membership
/// under its team's route only, the roles that read them and the read-only tenant.
/// </summary>
public sealed class PlayerMembershipReadsTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task The_list_holds_the_open_members_by_shirt_number_then_name()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var brenda = await SavePlayerAsync(App.Services, kmsa.TenantId, BrendaAkello);
        var ivan = await SavePlayerAsync(App.Services, kmsa.TenantId, IvanMukasa);
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"));
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "10", position = "TB_STRIKER" });
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id, shirtNumber = "9", startDate = "2025-02-01" });
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = brenda.Id });
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = peter.Id, shirtNumber = "09" });
        await AddPlayerAsync(kmsa.Client, swifts.Id, new
        {
            personId = ivan.Id,
            startDate = "2024-01-01",
            endDate = "2025-01-31",
            endReason = "RELEASED",
            shirtNumber = "1",
        });

        var open = (await kmsa.Client.ReadJsonAsync(MembershipsPath(swifts.Id), Ct)).GetProperty("items");

        open.EnumerateArray().Select(m => (m.GetProperty("person").GetProperty("displayName").GetString(), m.GetProperty("shirtNumber").GetString()))
            .ShouldBe([("Denis Opoka", "9"), ("Peter Ochieng", "09"), ("John Ssekandi", "10"), ("Brenda Akello", null)]);
        var first = open[0];
        first.EnumerateObject().Select(property => property.Name).ShouldBe(
        [
            "id", "person", "startDate", "endDate", "status", "endReason", "position", "shirtNumber", "isLoan", "version",
        ]);
        open.EnumerateArray().Single(m => m.GetProperty("person").GetProperty("id").GetGuid() == brenda.Id)
            .GetProperty("person").GetProperty("ageStatus").GetString().ShouldBe("MINOR");
    }

    [Fact]
    public async Task The_list_filters_by_status_or_by_day()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var ivan = await SavePlayerAsync(App.Services, kmsa.TenantId, IvanMukasa);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2025-06-01" });
        await AddPlayerAsync(kmsa.Client, swifts.Id, new
        {
            personId = ivan.Id,
            startDate = "2024-01-01",
            endDate = "2025-01-31",
            endReason = "RELEASED",
        });

        async Task<List<string?>> NamesAsync(string query) =>
        [
            .. (await kmsa.Client.ReadJsonAsync(MembershipsPath(swifts.Id) + query, Ct)).GetProperty("items").EnumerateArray()
                .Select(m => m.GetProperty("person").GetProperty("displayName").GetString()),
        ];

        (await NamesAsync("?status=ENDED")).ShouldBe(["Ivan Mukasa"]);
        (await NamesAsync("?status=ACTIVE")).ShouldBe(["John Ssekandi"]);
        (await NamesAsync("?onDate=2025-01-31")).ShouldBe(["Ivan Mukasa"]);
        (await NamesAsync("?onDate=2025-03-01")).ShouldBeEmpty();
        (await NamesAsync("?onDate=2025-06-01")).ShouldBe(["John Ssekandi"]);
        (await NamesAsync("?onDate=2024-06-01&status=ENDED")).ShouldBe(["Ivan Mukasa"]);
        var ended = (await kmsa.Client.ReadJsonAsync(MembershipsPath(swifts.Id) + "?status=ENDED", Ct)).GetProperty("items")[0];
        (ended.GetProperty("endDate").GetString(), ended.GetProperty("endReason").GetString()).ShouldBe(("2025-01-31", "RELEASED"));
    }

    [Theory]
    [InlineData("?status=OPEN")]
    [InlineData("?status=ended")]
    [InlineData("?onDate=31-01-2025")]
    [InlineData("?onDate=2025-02-30")]
    public async Task A_bad_filter_is_refused(string query)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");

        using var response = await kmsa.Client.GetAsync(MembershipsPath(swifts.Id) + query, Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
    }

    [Fact]
    public async Task An_unknown_or_another_tenants_team_has_no_list()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Registrar);
        var college = await SaveTeamAsync(App.Services, elssc.TenantId, "Kisaasi College FC");

        using var unknown = await kmsa.Client.GetAsync(MembershipsPath(Guid.CreateVersion7()), Ct);
        using var others = await kmsa.Client.GetAsync(MembershipsPath(college.Id), Ct);

        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND");
        await others.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND");
    }

    [Fact]
    public async Task A_membership_is_read_under_its_own_teams_route_only()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var id = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id })).GetProperty("id").GetGuid();

        using var own = await kmsa.Client.GetAsync(MembershipPath(swifts.Id, id), Ct);
        using var other = await kmsa.Client.GetAsync(MembershipPath(harriers.Id, id), Ct);
        using var unknown = await kmsa.Client.GetAsync(MembershipPath(swifts.Id, Guid.CreateVersion7()), Ct);

        own.StatusCode.ShouldBe(HttpStatusCode.OK);
        var read = await own.Content.ReadFromJsonAsync<JsonElement>(Ct);
        own.Headers.ETag!.Tag.ShouldBe($"\"{read.GetProperty("version").GetUInt32()}\"");
        await other.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_NOT_FOUND");
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_NOT_FOUND");
    }

    // D13: every role that reads teams reads their players; the scorer reads neither.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, true)]
    [InlineData(IdentityRoles.CompetitionManager, true)]
    [InlineData(IdentityRoles.ResultsOfficer, true)]
    [InlineData(IdentityRoles.DataEntry, true)]
    [InlineData(IdentityRoles.Viewer, true)]
    [InlineData(IdentityRoles.Scorer, false)]
    public async Task Every_role_that_reads_teams_reads_their_players(string role, bool allowed)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", role);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");

        using var response = await kmsa.Client.GetAsync(MembershipsPath(swifts.Id), Ct);

        if (allowed)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    [Fact]
    public async Task A_read_only_tenant_reads_its_players_but_adds_none()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(
            App.Services, "kmsa", TenantStatus.Active, publicEnabled: false, withDomain: true, withSubscription: false, Ct);
        await TenantTestData.SavePeriodAsync(App.Services, kmsa, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), Ct, cancelReason: "Pilot paused");
        await TenantTestData.EnableSportAsync(App.Services, kmsa, TestballFull, Ct);
        var member = await CreateMemberAsync(App.Services, kmsa, "brian.ssemakula@kmsa.example", Ct, TenantWide(IdentityRoles.Registrar));
        var registrar = App.ClientFor(member.UserId, kmsa);
        var swifts = await SaveTeamAsync(App.Services, kmsa, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa, JohnSsekandi);

        using var create = await registrar.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = john.Id }, Ct);
        using var read = await registrar.GetAsync(MembershipsPath(swifts.Id), Ct);

        await create.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
