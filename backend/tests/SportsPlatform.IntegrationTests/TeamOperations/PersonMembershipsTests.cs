using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.StaffAssignmentRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// A person's memberships and staff assignments in every team (S08-T4b; D17): all of them, voided ones included, newest
/// first, each team named as it was on the start date. Tenant-wide reads: a team manager is refused (matrix).
/// </summary>
public sealed class PersonMembershipsTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly PersonBiodata _peterOchieng = new("Peter", "Ochieng", DateOfBirth: new DateOnly(1998, 2, 14));

    private static string PlayerMembershipsOf(Guid personId) => $"/api/admin/v1/people/{personId}/player-memberships";

    private static string StaffAssignmentsOf(Guid personId) => $"/api/admin/v1/people/{personId}/staff-assignments";

    [Fact]
    public async Task A_persons_memberships_are_all_listed_newest_first_with_the_team_named_as_on_the_start_date()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var comets = await SaveTeamAsync(
            App.Services, kmsa.TenantId, "Bukoto Comets FC", renamedTo: ("Bukoto Lakers FC", new DateOnly(2026, 1, 1)));
        var hoopers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Hoopers", variant: Testhoop);
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, _peterOchieng, TestballFull, Testhoop);
        var other = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochola"));

        var atComets = await AddPlayerAsync(kmsa.Client, comets.Id, new
        {
            personId = peter.Id,
            startDate = "2025-03-01",
            endDate = "2025-12-31",
            endReason = "RELEASED",
        });
        var atKestrels = await AddPlayerAsync(kmsa.Client, kestrels.Id, new
        {
            personId = peter.Id,
            startDate = "2026-02-01",
            shirtNumber = "9",
            position = "TB_STRIKER",
        });
        var wrong = await AddPlayerAsync(kmsa.Client, comets.Id, new
        {
            personId = peter.Id,
            startDate = "2026-01-15",
            endDate = "2026-01-20",
            endReason = "RELEASED",
        });
        using var voided = await kmsa.Client.PostAsJsonAsync(
            MembershipPath(comets.Id, wrong.GetProperty("id").GetGuid()) + "/end", new { endReason = "ADDED_IN_ERROR" }, Ct);
        voided.StatusCode.ShouldBe(HttpStatusCode.OK, await voided.Content.ReadAsStringAsync(Ct));
        var atHoopers = await AddPlayerAsync(kmsa.Client, hoopers.Id, new { personId = peter.Id, startDate = "2026-02-01" });
        await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = other.Id });

        var list = await kmsa.Client.ReadJsonAsync(PlayerMembershipsOf(peter.Id), Ct);

        var items = list.GetProperty("items").EnumerateArray().ToList();
        // Both 2026-02-01 memberships: the later-added (greater version 7 ID) first.
        items.Select(i => i.GetProperty("id").GetGuid()).ShouldBe(
            [.. new[] { atHoopers, atKestrels, wrong, atComets }.Select(m => m.GetProperty("id").GetGuid())]);
        items[0].EnumerateObject().Select(p => p.Name).ShouldBe(
            ["id", "team", "variant", "startDate", "endDate", "status", "endReason", "position", "shirtNumber", "isLoan", "version"]);

        var kestrelsRow = items.Single(i => i.GetProperty("id").GetGuid() == atKestrels.GetProperty("id").GetGuid());
        kestrelsRow.GetProperty("team").GetProperty("name").GetString().ShouldBe("Kisaasi Kestrels FC");
        kestrelsRow.GetProperty("variant").GetString().ShouldBe(TestballFull);
        kestrelsRow.GetProperty("status").GetString().ShouldBe("ACTIVE");
        kestrelsRow.GetProperty("shirtNumber").GetString().ShouldBe("9");
        kestrelsRow.GetProperty("position").GetString().ShouldBe("TB_STRIKER");
        items.Single(i => i.GetProperty("id").GetGuid() == atHoopers.GetProperty("id").GetGuid())
            .GetProperty("variant").GetString().ShouldBe(Testhoop);

        // Comets were renamed on 2026-01-01: the 2025 membership names the old team, the void one of 2026 the new name.
        items[2].GetProperty("team").GetProperty("name").GetString().ShouldBe("Bukoto Lakers FC");
        items[2].GetProperty("endReason").GetString().ShouldBe("ADDED_IN_ERROR");
        items[3].GetProperty("team").GetProperty("name").GetString().ShouldBe("Bukoto Comets FC");
        items[3].GetProperty("endDate").GetString().ShouldBe("2025-12-31");
        items[3].GetProperty("endReason").GetString().ShouldBe("RELEASED");
    }

    [Fact]
    public async Task A_persons_staff_assignments_are_all_listed_newest_first()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(
            App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"), (TestballFull, "TB_PHYSIO"));
        var florence = await SaveStaffAsync(App.Services, kmsa.TenantId, FlorenceAkurut, (TestballFull, "TB_PHYSIO"));

        var past = await AddStaffAsync(kmsa.Client, swifts.Id, new
        {
            personId = charles.Id,
            role = "TB_PHYSIO",
            startDate = "2025-01-01",
            endDate = "2025-12-31",
            endReason = "RELEASED",
        });
        var coaching = await AddStaffAsync(kmsa.Client, kestrels.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-03-01" });
        await AddStaffAsync(kmsa.Client, kestrels.Id, new { personId = florence.Id, role = "TB_PHYSIO" });

        var list = await kmsa.Client.ReadJsonAsync(StaffAssignmentsOf(charles.Id), Ct);

        var items = list.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("id").GetGuid()).ShouldBe([coaching.GetProperty("id").GetGuid(), past.GetProperty("id").GetGuid()]);
        items[0].EnumerateObject().Select(p => p.Name).ShouldBe(
            ["id", "team", "variant", "role", "startDate", "endDate", "status", "endReason", "version"]);
        items[0].GetProperty("team").GetProperty("name").GetString().ShouldBe("Kisaasi Kestrels FC");
        items[0].GetProperty("role").GetString().ShouldBe("TB_COACH");
        items[0].GetProperty("endDate").ValueKind.ShouldBe(JsonValueKind.Null);
        items[1].GetProperty("team").GetProperty("name").GetString().ShouldBe("Ntinda Swifts FC");
        items[1].GetProperty("role").GetString().ShouldBe("TB_PHYSIO");
        items[1].GetProperty("endReason").GetString().ShouldBe("RELEASED");
    }

    [Fact]
    public async Task A_person_without_memberships_has_empty_lists()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Viewer);
        var peter = await SavePersonAsync(App.Services, kmsa.TenantId, _peterOchieng, Ct);

        var players = await kmsa.Client.ReadJsonAsync(PlayerMembershipsOf(peter.Id), Ct);
        var staff = await kmsa.Client.ReadJsonAsync(StaffAssignmentsOf(peter.Id), Ct);

        players.GetProperty("items").GetArrayLength().ShouldBe(0);
        staff.GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task An_unknown_or_another_tenants_person_is_not_found()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Viewer);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Viewer);
        var elsscPerson = await SavePersonAsync(App.Services, elssc.TenantId, _peterOchieng, Ct);

        foreach (var personId in new[] { Guid.CreateVersion7(), elsscPerson.Id })
        {
            using var players = await kmsa.Client.GetAsync(PlayerMembershipsOf(personId), Ct);
            using var staff = await kmsa.Client.GetAsync(StaffAssignmentsOf(personId), Ct);

            await players.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_PERSON_NOT_FOUND");
            await staff.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_PERSON_NOT_FOUND");
        }
    }

    [Fact]
    public async Task A_team_manager_cannot_read_a_persons_memberships()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, _peterOchieng);
        await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = peter.Id });
        using var joan = await kmsa.TeamManagerAsync(App.Services, "joan.nansubuga@kmsa.example", kestrels.Id);

        using var players = await joan.GetAsync(PlayerMembershipsOf(peter.Id), Ct);
        using var staff = await joan.GetAsync(StaffAssignmentsOf(peter.Id), Ct);

        await players.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await staff.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }
}
