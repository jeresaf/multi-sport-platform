using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.StaffAssignmentRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// A staff assignment's lifecycle (S08-T2; D10 as D5, D12): suspend and reinstate, end with its reasons and dates, the
/// void of an ended one, the version, another team's route, and who may change and read. The test clock starts on
/// 2026-10-17 (Kampala).
/// </summary>
public sealed class StaffAssignmentLifecycleTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task Suspend_and_reinstate_write_the_history_and_the_audit_entries()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await CoachAsync(kmsa);

        var suspended = await ChangeAsync(kmsa.Client, team, id, "suspend", new { reason = "Coaching licence lapsed" });
        using var again = await kmsa.Client.PostAsJsonAsync(AssignmentPath(team, id) + "/suspend", new { reason = "Again" }, Ct);
        using var noReason = await kmsa.Client.PostAsJsonAsync(AssignmentPath(team, id) + "/suspend", new { }, Ct);
        var reinstated = await ChangeAsync(kmsa.Client, team, id, "reinstate", new { reason = "Licence renewed" });
        using var reinstateActive = await kmsa.Client.PostAsJsonAsync(AssignmentPath(team, id) + "/reinstate", new { }, Ct);

        (suspended.GetProperty("status").GetString(), suspended.GetProperty("endDate").ValueKind).ShouldBe(("SUSPENDED", JsonValueKind.Null));
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_STATUS_INVALID");
        await noReason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        await reinstateActive.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_STATUS_INVALID");
        reinstated.GetProperty("statusHistory").EnumerateArray()
            .Select(c => (c.GetProperty("fromStatus").GetString(), c.GetProperty("toStatus").GetString(), c.GetProperty("reason").GetString()))
            .ShouldBe([("SUSPENDED", "ACTIVE", "Licence renewed"), ("ACTIVE", "SUSPENDED", "Coaching licence lapsed"), (null, "ACTIVE", null)]);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.EntityId == id && e.Outcome == AuditOutcome.Success).ToList();
        entries.Select(e => (e.ActionCode, e.EntityType, e.Reason)).ShouldBe(
        [
            ("staff_assignment.create", "StaffAssignment", null), ("staff_assignment.suspend", "StaffAssignment", "Coaching licence lapsed"),
            ("staff_assignment.reinstate", "StaffAssignment", "Licence renewed"),
        ],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Ending_defaults_to_today_keeps_the_last_day_and_puts_the_reason_in_the_audit_entry()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await CoachAsync(kmsa, startDate: "2025-01-10");
        var person = (await kmsa.Client.ReadJsonAsync(AssignmentPath(team, id), Ct)).GetProperty("person").GetProperty("id").GetGuid();

        using var beforeStart = await kmsa.Client.PostAsJsonAsync(
            AssignmentPath(team, id) + "/end", new { endReason = "RELEASED", endDate = "2025-01-09" }, Ct);
        using var afterToday = await kmsa.Client.PostAsJsonAsync(
            AssignmentPath(team, id) + "/end", new { endReason = "RELEASED", endDate = "2026-10-18" }, Ct);
        using var loan = await kmsa.Client.PostAsJsonAsync(AssignmentPath(team, id) + "/end", new { endReason = "LOAN_RETURNED" }, Ct);
        var ended = await ChangeAsync(kmsa.Client, team, id, "end", new { endReason = "OTHER", note = "Moved to the academy" });
        using var again = await kmsa.Client.PostAsJsonAsync(AssignmentPath(team, id) + "/end", new { endReason = "RELEASED" }, Ct);
        using var reinstate = await kmsa.Client.PostAsJsonAsync(AssignmentPath(team, id) + "/reinstate", new { }, Ct);
        using var sameDay = await kmsa.Client.PostAsJsonAsync(
            AssignmentsPath(team), new { personId = person, role = "TB_COACH", startDate = "2026-10-17" }, Ct);

        Fields(await beforeStart.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "STAFF_ASSIGNMENT_DATES_INVALID"))
            .ShouldBe([("endDate", "STAFF_ASSIGNMENT_DATES_INVALID")]);
        await afterToday.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "STAFF_ASSIGNMENT_DATES_INVALID");
        Fields(await loan.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("endReason", "VALIDATION_INVALID_REQUEST")]);
        (ended.GetProperty("status").GetString(), ended.GetProperty("endDate").GetString(), ended.GetProperty("endReason").GetString(),
                ended.GetProperty("endNote").GetString())
            .ShouldBe(("ENDED", "2026-10-17", "OTHER", "Moved to the academy"));
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_STATUS_INVALID");
        await reinstate.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_STATUS_INVALID");

        // Today was the last day: the same role in the same team can't start again on it.
        await sameDay.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_EXISTS");
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "staff_assignment.end" && e.Outcome == AuditOutcome.Success);
        (entry.EntityType, entry.EntityId, entry.Reason).ShouldBe(("StaffAssignment", id, "Moved to the academy"));
        var metadata = JsonDocument.Parse(entry.Metadata!).RootElement;
        (metadata.GetProperty("endReason").GetString(), metadata.GetProperty("endDate").GetString()).ShouldBe(("OTHER", "2026-10-17"));
    }

    [Fact]
    public async Task An_ended_assignment_recorded_by_mistake_is_voided_keeping_its_last_day()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var id = (await AddStaffAsync(kmsa.Client, swifts.Id, new
        {
            personId = charles.Id,
            role = "TB_COACH",
            startDate = "2024-01-15",
            endDate = "2025-06-30",
            endReason = "RELEASED",
        })).GetProperty("id").GetGuid();

        using var otherDay = await kmsa.Client.PostAsJsonAsync(
            AssignmentPath(swifts.Id, id) + "/end", new { endReason = "ADDED_IN_ERROR", endDate = "2025-07-01" }, Ct);
        var voided = await ChangeAsync(kmsa.Client, swifts.Id, id, "end", new { endReason = "ADDED_IN_ERROR", note = "Wrong club" });
        using var twice = await kmsa.Client.PostAsJsonAsync(AssignmentPath(swifts.Id, id) + "/end", new { endReason = "ADDED_IN_ERROR" }, Ct);

        await otherDay.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "STAFF_ASSIGNMENT_DATES_INVALID");
        (voided.GetProperty("status").GetString(), voided.GetProperty("endDate").GetString(), voided.GetProperty("endReason").GetString(),
                voided.GetProperty("endNote").GetString())
            .ShouldBe(("ENDED", "2025-06-30", "ADDED_IN_ERROR", "Wrong club"));
        var row = voided.GetProperty("statusHistory")[0];
        (row.GetProperty("fromStatus").GetString(), row.GetProperty("toStatus").GetString()).ShouldBe(("ENDED", "ENDED"));
        await twice.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_STATUS_INVALID");

        // The void's audit entry keeps the last day (review #151 R3).
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Single(e => e.ActionCode == "staff_assignment.end" && e.Outcome == AuditOutcome.Success);
        (entry.EntityId, entry.Reason).ShouldBe((id, "Wrong club"));
        var metadata = JsonDocument.Parse(entry.Metadata!).RootElement;
        (metadata.GetProperty("endReason").GetString(), metadata.GetProperty("endDate").GetString()).ShouldBe(("ADDED_IN_ERROR", "2025-06-30"));
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_another_teams_route_finds_nothing()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await CoachAsync(kmsa);
        var other = await SaveTeamAsync(App.Services, kmsa.TenantId, "Nakawa Nomads FC");
        var version = (await kmsa.Client.ReadJsonAsync(AssignmentPath(team, id), Ct)).GetProperty("version").GetUInt32();
        await ChangeAsync(kmsa.Client, team, id, "suspend", new { reason = "Coaching licence lapsed" });

        using var header = new HttpRequestMessage(HttpMethod.Post, AssignmentPath(team, id) + "/reinstate");
        header.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        using var staleHeader = await kmsa.Client.SendAsync(header, Ct);
        using var staleBody = await kmsa.Client.PostAsJsonAsync(AssignmentPath(team, id) + "/end", new { endReason = "RELEASED", version }, Ct);
        using var wrongTeam = await kmsa.Client.PostAsJsonAsync(AssignmentPath(other.Id, id) + "/reinstate", new { }, Ct);
        using var wrongTeamRead = await kmsa.Client.GetAsync(AssignmentPath(other.Id, id), Ct);

        await staleHeader.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_CONCURRENCY_CONFLICT");
        await staleBody.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAFF_ASSIGNMENT_CONCURRENCY_CONFLICT");
        await wrongTeam.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_NOT_FOUND");
        await wrongTeamRead.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_NOT_FOUND");
        (await kmsa.Client.ReadJsonAsync(AssignmentPath(team, id), Ct)).GetProperty("status").GetString().ShouldBe("SUSPENDED");
    }

    // AR-04: another tenant's assignment is not found, under a team of the caller's own tenant.
    [Fact]
    public async Task Another_tenants_assignment_is_not_found()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (_, id) = await CoachAsync(kmsa);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Registrar);
        var elsscTeam = await SaveTeamAsync(App.Services, elssc.TenantId, "Kisaasi College FC");

        using var read = await elssc.Client.GetAsync(AssignmentPath(elsscTeam.Id, id), Ct);
        using var end = await elssc.Client.PostAsJsonAsync(AssignmentPath(elsscTeam.Id, id) + "/end", new { endReason = "RELEASED" }, Ct);

        await read.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_NOT_FOUND");
        await end.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_NOT_FOUND");
    }

    // D13: every role with the team read reads staff; only those who change teams suspend, reinstate and end.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, true)]
    [InlineData(IdentityRoles.CompetitionManager, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Every_reader_of_teams_reads_staff_and_those_who_change_teams_change_them(string role, bool changes)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await CoachAsync(kmsa);
        using var member = await kmsa.MemberAsync(App.Services, role, "staffroles");

        using var list = await member.GetAsync(AssignmentsPath(team), Ct);
        using var one = await member.GetAsync(AssignmentPath(team, id), Ct);
        using var suspend = await member.PostAsJsonAsync(AssignmentPath(team, id) + "/suspend", new { reason = "Coaching licence lapsed" }, Ct);
        using var reinstate = await member.PostAsJsonAsync(AssignmentPath(team, id) + "/reinstate", new { }, Ct);
        using var end = await member.PostAsJsonAsync(AssignmentPath(team, id) + "/end", new { endReason = "RELEASED" }, Ct);

        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        one.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (var change in new[] { suspend, reinstate, end })
        {
            if (changes)
            {
                change.StatusCode.ShouldBe(HttpStatusCode.OK, await change.Content.ReadAsStringAsync(Ct));
            }
            else
            {
                await change.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            }
        }
    }

    private async Task<(Guid Team, Guid Id)> CoachAsync(MembershipTenant tenant, string? startDate = null)
    {
        var swifts = await SaveTeamAsync(App.Services, tenant.TenantId, "Ntinda Swifts FC");
        var charles = await SaveStaffAsync(App.Services, tenant.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var assignment = await AddStaffAsync(tenant.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate });
        return (swifts.Id, assignment.GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> ChangeAsync(HttpClient client, Guid teamId, Guid assignmentId, string change, object? body)
    {
        using var response = await client.PostAsJsonAsync($"{AssignmentPath(teamId, assignmentId)}/{change}", body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Headers.ETag.ShouldNotBeNull();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
