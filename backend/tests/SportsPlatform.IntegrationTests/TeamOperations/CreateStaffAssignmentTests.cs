using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.Registry.Domain.Teams;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.StaffAssignmentRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// Adding a person to a team's staff (S08-T2; D10, D12, D22): the assignment and its history, the role and the
/// capability, who and which team, the dates, several roles and teams, the same role never twice on one day (owner,
/// S08-T2 plan), past assignments, and two creates at once. The test clock starts on 2026-10-17 (Kampala).
/// </summary>
public sealed class CreateStaffAssignmentTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly DateOnly _today = MembershipTenant.Today;

    [Fact]
    public async Task An_assignment_is_created_from_today_and_read_back_with_its_history()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));

        using var response = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), new { personId = charles.Id, role = "TB_COACH" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var assignment = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = assignment.GetProperty("id").GetGuid();
        response.Headers.Location!.ToString().ShouldBe(AssignmentPath(swifts.Id, id));
        response.Headers.ETag!.Tag.ShouldBe($"\"{assignment.GetProperty("version").GetUInt32()}\"");
        assignment.EnumerateObject().Select(property => property.Name).ShouldBe(
        [
            "id", "teamId", "person", "variant", "role", "startDate", "endDate", "status", "endReason", "endNote", "source",
            "statusHistory", "version",
        ]);
        (assignment.GetProperty("teamId").GetGuid(), assignment.GetProperty("person").GetProperty("displayName").GetString())
            .ShouldBe((swifts.Id, "Charles Mwesigwa"));
        (assignment.GetProperty("variant").GetString(), assignment.GetProperty("role").GetString(),
                assignment.GetProperty("startDate").GetString(), assignment.GetProperty("status").GetString(),
                assignment.GetProperty("source").GetString())
            .ShouldBe((TestballFull, "TB_COACH", "2026-10-17", "ACTIVE", "MANUAL"));
        assignment.GetProperty("endDate").ValueKind.ShouldBe(JsonValueKind.Null);
        var history = assignment.GetProperty("statusHistory").EnumerateArray().ShouldHaveSingleItem();
        (history.GetProperty("fromStatus").ValueKind, history.GetProperty("toStatus").GetString()).ShouldBe((JsonValueKind.Null, "ACTIVE"));

        var read = await kmsa.Client.ReadJsonAsync(AssignmentPath(swifts.Id, id), Ct);
        read.GetProperty("version").GetUInt32().ShouldBe(assignment.GetProperty("version").GetUInt32());

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).ShouldHaveSingleItem();
        (entry.ActionCode, entry.EntityType, entry.EntityId, entry.Outcome)
            .ShouldBe(("staff_assignment.create", "StaffAssignment", id, AuditOutcome.Success));
    }

    // Acceptance 1: a role not in the variant's staff_roles, or a person without a capability for it, is refused.
    [Fact]
    public async Task The_role_must_be_the_sports_and_the_person_needs_an_active_capability_for_it()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"), (Testhoop, "TH_STATISTICIAN"));
        var florence = await SaveStaffAsync(App.Services, kmsa.TenantId, FlorenceAkurut, ProfileStatus.Inactive, (TestballFull, "TB_PHYSIO"));
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        async Task<JsonElement> RefusedAsync(Guid personId, string role, string code)
        {
            using var response = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), new { personId, role }, Ct);
            return await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, code);
        }

        // Another sport's role, and an access role's name, are no staff roles of testball.
        Fields(await RefusedAsync(charles.Id, "TH_COACH", "STAFF_ASSIGNMENT_ROLE_UNKNOWN")).ShouldBe([("role", "STAFF_ASSIGNMENT_ROLE_UNKNOWN")]);
        await RefusedAsync(charles.Id, "TEAM_MANAGER", "STAFF_ASSIGNMENT_ROLE_UNKNOWN");

        // A capability for another role, one for the role in another variant only, an inactive profile, and no profile.
        Fields(await RefusedAsync(charles.Id, "TB_PHYSIO", "STAFF_ASSIGNMENT_CAPABILITY_REQUIRED"))
            .ShouldBe([("personId", "STAFF_ASSIGNMENT_CAPABILITY_REQUIRED")]);
        await RefusedAsync(florence.Id, "TB_PHYSIO", "STAFF_ASSIGNMENT_CAPABILITY_REQUIRED");
        await RefusedAsync(john.Id, "TB_COACH", "STAFF_ASSIGNMENT_CAPABILITY_REQUIRED");

        (await StoredAssignmentsAsync(App.Services, kmsa.TenantId)).ShouldBeEmpty();
        await AddStaffAsync(kmsa.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH" });
    }

    [Fact]
    public async Task Who_and_which_team_and_when_are_checked()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var disbanded = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bunga Breakers FC", status: TeamStatus.Disbanded);
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var denis = await SaveStaffAsync(App.Services, kmsa.TenantId, DenisOpoka, (TestballFull, "TB_COACH"));
        await ChangeStatusAsync(App.Services, kmsa.TenantId, denis.Id, PersonTransition.Deactivate, Ct);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Registrar);
        var otherTenantsTeam = await SaveTeamAsync(App.Services, elssc.TenantId, "Kisaasi College FC");

        async Task<JsonElement> RefusedAsync(Guid teamId, object body, HttpStatusCode status, string code)
        {
            using var response = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(teamId), body, Ct);
            return await response.ShouldBeProblemAsync(status, code);
        }

        var coach = new { personId = charles.Id, role = "TB_COACH" };
        await RefusedAsync(Guid.CreateVersion7(), coach, HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_TEAM_NOT_FOUND");
        await RefusedAsync(otherTenantsTeam.Id, coach, HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_TEAM_NOT_FOUND");
        await RefusedAsync(disbanded.Id, coach, HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_TEAM_UNAVAILABLE");
        Fields(await RefusedAsync(swifts.Id, new { personId = denis.Id, role = "TB_COACH" }, HttpStatusCode.UnprocessableEntity,
                "STAFF_ASSIGNMENT_PERSON_UNAVAILABLE"))
            .ShouldBe([("personId", "STAFF_ASSIGNMENT_PERSON_UNAVAILABLE")]);
        await RefusedAsync(
            swifts.Id, new { personId = Guid.CreateVersion7(), role = "TB_COACH" }, HttpStatusCode.UnprocessableEntity,
            "STAFF_ASSIGNMENT_PERSON_UNAVAILABLE");
        Fields(await RefusedAsync(
                swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate = _today.AddDays(1) }, HttpStatusCode.UnprocessableEntity,
                "STAFF_ASSIGNMENT_START_IN_FUTURE"))
            .ShouldBe([("startDate", "STAFF_ASSIGNMENT_START_IN_FUTURE")]);

        var late = await AddStaffAsync(kmsa.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-02-01" });
        late.GetProperty("startDate").GetString().ShouldBe("2026-02-01");
    }

    // As players (pre-review #2): history may name a team that has since disbanded or been archived; a current assignment may not (review #151 R2).
    [Fact]
    public async Task A_past_assignment_may_name_a_disbanded_or_archived_team_but_a_current_one_may_not()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var disbanded = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bunga Breakers FC", status: TeamStatus.Disbanded);
        var archived = await SaveTeamAsync(App.Services, kmsa.TenantId, "Seeta Sparrows FC", status: TeamStatus.Archived);
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var past = new { personId = charles.Id, role = "TB_COACH", startDate = "2023-01-01", endDate = "2023-12-31", endReason = "RELEASED" };

        var inDisbanded = await AddStaffAsync(kmsa.Client, disbanded.Id, past);
        var inArchived = await AddStaffAsync(kmsa.Client, archived.Id, past);
        using var current = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(archived.Id), new { personId = charles.Id, role = "TB_COACH" }, Ct);

        (inDisbanded.GetProperty("status").GetString(), inArchived.GetProperty("status").GetString()).ShouldBe(("ENDED", "ENDED"));
        await current.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_TEAM_UNAVAILABLE");
    }

    // Acceptance 2.
    [Fact]
    public async Task One_person_holds_two_roles_in_one_team_and_a_role_in_another_but_not_the_same_open_role_twice()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var nomads = await SaveTeamAsync(App.Services, kmsa.TenantId, "Nakawa Nomads FC");
        var denis = await SaveStaffAsync(App.Services, kmsa.TenantId, DenisOpoka, (TestballFull, "TB_COACH"), (TestballFull, "TB_KIT_MANAGER"));

        var coach = await AddStaffAsync(kmsa.Client, harriers.Id, new { personId = denis.Id, role = "TB_COACH", startDate = "2026-03-01" });
        await AddStaffAsync(kmsa.Client, harriers.Id, new { personId = denis.Id, role = "TB_KIT_MANAGER" });
        await AddStaffAsync(kmsa.Client, nomads.Id, new { personId = denis.Id, role = "TB_COACH" });
        using var twice = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(harriers.Id), new { personId = denis.Id, role = "TB_COACH" }, Ct);

        var problem = await twice.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_EXISTS");
        Fields(problem).ShouldBe([("role", "STAFF_ASSIGNMENT_EXISTS")]);
        var current = problem.GetProperty("current");
        (current.GetProperty("id").GetGuid(), current.GetProperty("role").GetString(), current.GetProperty("startDate").GetString(),
                current.GetProperty("endDate").ValueKind)
            .ShouldBe((coach.GetProperty("id").GetGuid(), "TB_COACH", "2026-03-01", JsonValueKind.Null));
        (await StoredAssignmentsAsync(App.Services, kmsa.TenantId)).Count.ShouldBe(3);
    }

    // Owner (S08-T2 plan): as Q66 for players, the same role in one team never shares a day, open or past; a void one counts in no rule.
    [Fact]
    public async Task A_past_assignment_is_stored_ended_and_its_days_count_in_the_same_role_rule()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var ivan = await SavePersonAsync(App.Services, kmsa.TenantId, IvanMukasa, Ct);
        await ChangeStatusAsync(App.Services, kmsa.TenantId, ivan.Id, PersonTransition.Deactivate, Ct);

        var past = await AddStaffAsync(kmsa.Client, swifts.Id, new
        {
            personId = charles.Id,
            role = "TB_COACH",
            startDate = "2024-01-15",
            endDate = "2025-06-30",
            endReason = "CONTRACT_EXPIRED",
        });
        using var overlapping = await kmsa.Client.PostAsJsonAsync(
            AssignmentsPath(swifts.Id), new { personId = charles.Id, role = "TB_COACH", startDate = "2025-06-30" }, Ct);
        var after = await AddStaffAsync(kmsa.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2025-07-01" });

        // A past assignment needs only that the person exists, whatever their status, and no capability.
        await AddStaffAsync(kmsa.Client, swifts.Id, new
        {
            personId = ivan.Id,
            role = "TB_PHYSIO",
            startDate = "2023-01-01",
            endDate = "2023-12-31",
            endReason = "OTHER",
            endNote = "Left the club",
        });

        (past.GetProperty("status").GetString(), past.GetProperty("endDate").GetString(), past.GetProperty("endReason").GetString())
            .ShouldBe(("ENDED", "2025-06-30", "CONTRACT_EXPIRED"));
        var row = past.GetProperty("statusHistory").EnumerateArray().ShouldHaveSingleItem();
        (row.GetProperty("fromStatus").ValueKind, row.GetProperty("toStatus").GetString()).ShouldBe((JsonValueKind.Null, "ENDED"));
        var current = (await overlapping.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_EXISTS")).GetProperty("current");
        (current.GetProperty("id").GetGuid(), current.GetProperty("endDate").GetString()).ShouldBe((past.GetProperty("id").GetGuid(), "2025-06-30"));
        after.GetProperty("status").GetString().ShouldBe("ACTIVE");

        // And the other way round: a past assignment inside the open one's days (review #151 R5).
        using var inside = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), new
        {
            personId = charles.Id,
            role = "TB_COACH",
            startDate = "2026-01-01",
            endDate = "2026-03-31",
            endReason = "RELEASED",
        }, Ct);
        var open = (await inside.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_EXISTS")).GetProperty("current");
        (open.GetProperty("id").GetGuid(), open.GetProperty("endDate").ValueKind).ShouldBe((after.GetProperty("id").GetGuid(), JsonValueKind.Null));
    }

    [Fact]
    public async Task A_voided_assignment_frees_its_days_for_the_corrected_one()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var wrong = await AddStaffAsync(kmsa.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-09-01" });

        using var ended = await kmsa.Client.PostAsJsonAsync(
            AssignmentPath(swifts.Id, wrong.GetProperty("id").GetGuid()) + "/end", new { endReason = "ADDED_IN_ERROR" }, Ct);
        ended.StatusCode.ShouldBe(HttpStatusCode.OK);
        var voided = await ended.Content.ReadFromJsonAsync<JsonElement>(Ct);
        (voided.GetProperty("status").GetString(), voided.GetProperty("endDate").GetString(), voided.GetProperty("endReason").GetString())
            .ShouldBe(("ENDED", "2026-10-17", "ADDED_IN_ERROR"));
        var row = voided.GetProperty("statusHistory")[0];
        (row.GetProperty("fromStatus").GetString(), row.GetProperty("toStatus").GetString()).ShouldBe(("ACTIVE", "ENDED"));
        var corrected = await AddStaffAsync(kmsa.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-08-01" });

        corrected.GetProperty("startDate").GetString().ShouldBe("2026-08-01");
    }

    [Theory]
    [InlineData("{\"role\":\"TB_COACH\"}", "personId")]
    [InlineData("{\"personId\":\"0192d6a0-0000-7000-8000-000000000001\"}", "role")]
    [InlineData("{\"personId\":\"0192d6a0-0000-7000-8000-000000000001\",\"role\":\"  \"}", "role")]
    [InlineData("{\"personId\":\"0192d6a0-0000-7000-8000-000000000001\",\"role\":\"TB_COACH\",\"endDate\":\"2025-01-01\"}", "endReason")]
    [InlineData("{\"personId\":\"0192d6a0-0000-7000-8000-000000000001\",\"role\":\"TB_COACH\",\"endReason\":\"RELEASED\"}", "endDate")]
    [InlineData("{\"personId\":\"0192d6a0-0000-7000-8000-000000000001\",\"role\":\"TB_COACH\",\"startDate\":\"2024-01-01\",\"endDate\":\"2025-01-01\",\"endReason\":\"LOAN_RETURNED\"}", "endReason")]
    [InlineData("{\"personId\":\"0192d6a0-0000-7000-8000-000000000001\",\"role\":\"TB_COACH\",\"startDate\":\"2024-01-01\",\"endDate\":\"2025-01-01\",\"endReason\":\"ADDED_IN_ERROR\"}", "endReason")]
    [InlineData("{\"personId\":\"0192d6a0-0000-7000-8000-000000000001\",\"role\":\"TB_COACH\",\"startDate\":\"2024-01-01\",\"endDate\":\"2025-01-01\",\"endReason\":\"OTHER\"}", "endNote")]
    public async Task The_requests_shape_is_checked(string body, string field)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");

        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var response = await kmsa.Client.PostAsync(AssignmentsPath(swifts.Id), content, Ct);

        Fields(await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldContain((field, "VALIDATION_INVALID_REQUEST"));
    }

    [Fact]
    public async Task A_past_assignments_dates_are_in_order_and_not_after_today()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));

        using var reversed = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), new
        {
            personId = charles.Id,
            role = "TB_COACH",
            startDate = "2025-01-10",
            endDate = "2025-01-09",
            endReason = "RELEASED",
        }, Ct);
        using var future = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), new
        {
            personId = charles.Id,
            role = "TB_COACH",
            startDate = "2025-01-10",
            endDate = _today.AddDays(1),
            endReason = "RELEASED",
        }, Ct);

        Fields(await reversed.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "STAFF_ASSIGNMENT_DATES_INVALID"))
            .ShouldBe([("endDate", "STAFF_ASSIGNMENT_DATES_INVALID")]);
        await future.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "STAFF_ASSIGNMENT_DATES_INVALID");
    }

    // D22: both check after teamops.staff:<tenant>, so the second sees the first's assignment.
    [Fact]
    public async Task Two_creates_of_one_role_at_once_queue_on_the_lock_and_only_one_passes()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var body = new { personId = charles.Id, role = "TB_COACH" };

        var responses = await AllUnderLockAsync(
            App.Services,
            kmsa.TenantId,
            $"teamops.staff:{kmsa.TenantId}",
            () => kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), body, Ct),
            () => kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), body, Ct));
        try
        {
            responses.Select(r => r.StatusCode).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], ignoreOrder: true);
            await responses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_EXISTS");
            (await StoredAssignmentsAsync(App.Services, kmsa.TenantId)).ShouldHaveSingleItem();
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    // D13: the registry's changers add staff; the other roles don't.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, true)]
    [InlineData(IdentityRoles.CompetitionManager, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Those_who_change_teams_add_staff(string role, bool allowed)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", role);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));

        using var response = await kmsa.Client.PostAsJsonAsync(AssignmentsPath(swifts.Id), new { personId = charles.Id, role = "TB_COACH" }, Ct);

        if (allowed)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        else
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }
}
