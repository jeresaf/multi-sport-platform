using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.StaffAssignmentRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// A team's staff (S08-T2; D17): open by default, by status, on a day, sorted by the definition's role order then name.
/// The test clock starts on 2026-10-17 (Kampala).
/// </summary>
public sealed class StaffAssignmentReadsTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task The_list_keeps_the_open_assignments_sorted_by_role_order_then_name_and_filters_by_status_and_day()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Viewer);
        using var registrar = await kmsa.MemberAsync(App.Services, IdentityRoles.Registrar, "staffreads");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var florence = await SaveStaffAsync(App.Services, kmsa.TenantId, FlorenceAkurut, (TestballFull, "TB_PHYSIO"), (TestballFull, "TB_COACH"));
        var denis = await SaveStaffAsync(App.Services, kmsa.TenantId, DenisOpoka, (TestballFull, "TB_KIT_MANAGER"));

        // Added out of order: kit manager, physio, both coaches; one past and one void assignment.
        await AddStaffAsync(registrar, swifts.Id, new { personId = denis.Id, role = "TB_KIT_MANAGER", startDate = "2026-05-01" });
        await AddStaffAsync(registrar, swifts.Id, new { personId = florence.Id, role = "TB_PHYSIO", startDate = "2026-09-01" });
        await AddStaffAsync(registrar, swifts.Id, new { personId = florence.Id, role = "TB_COACH", startDate = "2026-09-01" });
        await AddStaffAsync(registrar, swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-01-01" });
        await AddStaffAsync(registrar, swifts.Id, new
        {
            personId = charles.Id,
            role = "TB_PHYSIO",
            startDate = "2025-01-01",
            endDate = "2025-12-31",
            endReason = "RELEASED",
        });
        var wrong = await AddStaffAsync(registrar, swifts.Id, new
        {
            personId = denis.Id,
            role = "TB_COACH",
            startDate = "2026-06-01",
            endDate = "2026-06-30",
            endReason = "RELEASED",
        });
        using var voided = await registrar.PostAsJsonAsync(
            AssignmentPath(swifts.Id, wrong.GetProperty("id").GetGuid()) + "/end", new { endReason = "ADDED_IN_ERROR" }, Ct);
        voided.StatusCode.ShouldBe(HttpStatusCode.OK);

        static IEnumerable<(string?, string?)> Rows(JsonElement list) => list.GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("role").GetString(), i.GetProperty("person").GetProperty("displayName").GetString()));

        var open = await kmsa.Client.ReadJsonAsync(AssignmentsPath(swifts.Id), Ct);
        Rows(open).ShouldBe(
        [
            ("TB_COACH", "Charles Mwesigwa"), ("TB_COACH", "Florence Akurut"), ("TB_PHYSIO", "Florence Akurut"),
            ("TB_KIT_MANAGER", "Denis Opoka"),
        ]);
        open.GetProperty("items")[0].EnumerateObject().Select(p => p.Name)
            .ShouldBe(["id", "person", "role", "startDate", "endDate", "status", "endReason", "version"]);

        var ended = await kmsa.Client.ReadJsonAsync(AssignmentsPath(swifts.Id) + "?status=ENDED", Ct);
        Rows(ended).ShouldBe([("TB_COACH", "Denis Opoka"), ("TB_PHYSIO", "Charles Mwesigwa")]);

        // On 2025-06-01 Charles was the physio; on 2026-06-15 the void coaching was no one's.
        Rows(await kmsa.Client.ReadJsonAsync(AssignmentsPath(swifts.Id) + "?onDate=2025-06-01", Ct)).ShouldBe([("TB_PHYSIO", "Charles Mwesigwa")]);
        Rows(await kmsa.Client.ReadJsonAsync(AssignmentsPath(swifts.Id) + "?onDate=2026-06-15", Ct))
            .ShouldBe([("TB_COACH", "Charles Mwesigwa"), ("TB_KIT_MANAGER", "Denis Opoka")]);
    }

    [Theory]
    [InlineData("?status=PENDING")]
    [InlineData("?onDate=15-06-2026")]
    public async Task A_bad_filter_is_an_invalid_query(string query)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Viewer);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");

        using var response = await kmsa.Client.GetAsync(AssignmentsPath(swifts.Id) + query, Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
    }

    [Fact]
    public async Task An_unknown_or_another_tenants_team_is_not_found()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Viewer);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Viewer);
        var elsscTeam = await SaveTeamAsync(App.Services, elssc.TenantId, "Kisaasi College FC");

        using var unknown = await kmsa.Client.GetAsync(AssignmentsPath(Guid.CreateVersion7()), Ct);
        using var other = await kmsa.Client.GetAsync(AssignmentsPath(elsscTeam.Id), Ct);

        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_TEAM_NOT_FOUND");
        await other.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_TEAM_NOT_FOUND");
    }
}
