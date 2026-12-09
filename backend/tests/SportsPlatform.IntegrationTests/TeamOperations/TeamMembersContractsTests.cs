using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.StaffAssignmentRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// Team Operations' Contracts (S08-T4a, D16): <see cref="ITeamMembers"/> answers the members on a date (a move, a
/// suspension, a void membership, staff, another tenant), and every change publishes one
/// <c>TeamMembershipChanged.V1</c> with IDs and codes only (a move two). The test clock starts on 2026-10-17 (Kampala).
/// </summary>
public sealed class TeamMembersContractsTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly DateOnly _yesterday = MembershipTenant.Today.AddDays(-1);

    [Fact]
    public async Task The_members_on_a_date_follow_a_move_count_a_suspended_member_and_leave_out_a_void_one()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng Okot"));
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var ivan = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Ivan", "Mukasa"));
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Denis", "Opoka"));
        var moses = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Moses", "Kato"));
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var atComets = (await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2026-01-10", shirtNumber = "15" }))
            .GetProperty("id").GetGuid();
        var mosesId = (await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = moses.Id, startDate = "2026-03-01", shirtNumber = "10" }))
            .GetProperty("id").GetGuid();
        var johnId = (await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = john.Id, startDate = "2026-03-01", position = "TB_STRIKER", shirtNumber = "9" }))
            .GetProperty("id").GetGuid();
        var denisId = (await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = denis.Id, startDate = "2026-03-01", shirtNumber = "07" }))
            .GetProperty("id").GetGuid();
        await ChangeAsync(kmsa.Client, MembershipPath(kestrels.Id, johnId) + "/suspend", new { reason = "Registration fee unpaid" });
        var ivanId = (await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = ivan.Id, startDate = "2026-03-01" }))
            .GetProperty("id").GetGuid();
        await ChangeAsync(kmsa.Client, MembershipPath(kestrels.Id, ivanId) + "/end", new { endReason = "ADDED_IN_ERROR" });
        var charlesId = (await AddStaffAsync(kmsa.Client, kestrels.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-02-01" }))
            .GetProperty("id").GetGuid();
        var atKestrels = (await AddPlayerAsync(kmsa.Client, kestrels.Id, new
        {
            personId = peter.Id,
            endCurrent = new { membershipId = atComets, endReason = "TRANSFERRED_OUT" },
        })).GetProperty("id").GetGuid();

        await using var scope = ScopeFor(kmsa.App.Services, kmsa.TenantId, out var members);

        (await members.GetPlayersAsync(comets.Id, _yesterday, Ct)).Select(p => (p.MembershipId, p.Status, p.EndDate))
            .ShouldBe([(atComets, MembershipStatus.Ended, (DateOnly?)_yesterday)]);
        (await members.GetPlayersAsync(comets.Id, MembershipTenant.Today, Ct)).ShouldBeEmpty();
        (await members.GetPlayersAsync(kestrels.Id, _yesterday, Ct)).Select(p => p.MembershipId).ShouldBe([denisId, johnId, mosesId]);
        var today = await members.GetPlayersAsync(kestrels.Id, MembershipTenant.Today, Ct);

        // By shirt number as a number (07, 9, 10, not "07", "10", "9"), the member without one last (review #154 R3).
        today.Select(p => p.MembershipId).ShouldBe([denisId, johnId, mosesId, atKestrels]);
        today[1].ShouldBe(new TeamPlayer(
            johnId, kestrels.Id, john.Id, TestballFull, MembershipStatus.Suspended, new DateOnly(2026, 3, 1), null, "TB_STRIKER", "9", false));
        (await members.GetPlayersAsync(kestrels.Id, new DateOnly(2026, 2, 28), Ct)).ShouldBeEmpty();

        (await members.GetStaffAsync(kestrels.Id, MembershipTenant.Today, Ct)).ShouldBe(
            [new TeamStaffMember(charlesId, kestrels.Id, charles.Id, TestballFull, "TB_COACH", MembershipStatus.Active, new DateOnly(2026, 2, 1), null)]);
        (await members.GetStaffAsync(kestrels.Id, new DateOnly(2026, 1, 31), Ct)).ShouldBeEmpty();

        var history = await members.GetHistoryAsync(peter.Id, Ct);
        history.Players.Select(p => (p.TeamId, p.StartDate, p.EndDate))
            .ShouldBe([(kestrels.Id, MembershipTenant.Today, (DateOnly?)null), (comets.Id, new DateOnly(2026, 1, 10), _yesterday)]);
        history.Staff.ShouldBeEmpty();
        (await members.GetHistoryAsync(ivan.Id, Ct)).Players.ShouldBeEmpty();
        (await members.GetHistoryAsync(charles.Id, Ct)).Staff.Select(s => s.AssignmentId).ShouldBe([charlesId]);
    }

    [Fact]
    public async Task Another_tenant_reads_no_members_and_no_history()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = john.Id, startDate = "2026-03-01" });
        await AddStaffAsync(kmsa.Client, kestrels.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-02-01" });
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);

        await using (ScopeFor(kmsa.App.Services, kmsa.TenantId, out var own))
        {
            (await own.GetPlayersAsync(kestrels.Id, MembershipTenant.Today, Ct)).Count.ShouldBe(1);
            (await own.GetStaffAsync(kestrels.Id, MembershipTenant.Today, Ct)).Count.ShouldBe(1);
        }

        await using var scope = ScopeFor(kmsa.App.Services, elssc, out var members);

        (await members.GetPlayersAsync(kestrels.Id, MembershipTenant.Today, Ct)).ShouldBeEmpty();
        (await members.GetStaffAsync(kestrels.Id, MembershipTenant.Today, Ct)).ShouldBeEmpty();
        (await members.GetHistoryAsync(john.Id, Ct)).Players.ShouldBeEmpty();
        (await members.GetHistoryAsync(charles.Id, Ct)).Staff.ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_change_publishes_one_event_with_ids_and_codes_and_a_move_publishes_two()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng Okot"));
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var events = new EventLog(kmsa.App.Services, kmsa.TenantId);

        var created = (await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2026-01-10" })).GetProperty("id").GetGuid();
        (await events.NewAsync()).ShouldHaveSingleItem().ShouldBe(new TeamMembershipChanged.V1(
            kmsa.TenantId, created, MembershipKind.Player, comets.Id, peter.Id, TestballFull, MembershipStatus.Active,
            new DateOnly(2026, 1, 10), null, MembershipChange.Created));

        await UpdatePlayerAsync(kmsa.Client, comets.Id, created, new { startDate = "2026-01-10", shirtNumber = "15" });
        (await events.NewAsync()).Select(e => (e.MembershipId, e.Change)).ShouldBe([(created, MembershipChange.Updated)]);
        await UpdatePlayerAsync(kmsa.Client, comets.Id, created, new { startDate = "2026-01-10", shirtNumber = "15" });
        (await events.NewAsync()).ShouldBeEmpty();

        await ChangeAsync(kmsa.Client, MembershipPath(comets.Id, created) + "/suspend", new { reason = "Registration fee unpaid" });
        (await events.NewAsync()).Select(e => (e.Change, e.Status)).ShouldBe([(MembershipChange.Suspended, MembershipStatus.Suspended)]);
        await ChangeAsync(kmsa.Client, MembershipPath(comets.Id, created) + "/reinstate", new { });
        (await events.NewAsync()).Select(e => (e.Change, e.Status)).ShouldBe([(MembershipChange.Reinstated, MembershipStatus.Active)]);

        // A refused change publishes nothing: a move without endCurrent, one starting on the current one's start, a
        // second reinstatement (review #154 R1).
        using (var conflict = await kmsa.Client.PostAsJsonAsync(MembershipsPath(kestrels.Id), new { personId = peter.Id }, Ct))
        {
            await conflict.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        }

        using (var early = await kmsa.Client.PostAsJsonAsync(MembershipsPath(kestrels.Id), new
        {
            personId = peter.Id,
            startDate = "2026-01-10",
            endCurrent = new { membershipId = created, endReason = "TRANSFERRED_OUT" },
        }, Ct))
        {
            await early.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_DATES_INVALID");
        }

        using (var again = await kmsa.Client.PostAsJsonAsync(MembershipPath(comets.Id, created) + "/reinstate", new { }, Ct))
        {
            await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
        }

        (await events.NewAsync()).ShouldBeEmpty();

        var moved = (await AddPlayerAsync(kmsa.Client, kestrels.Id, new
        {
            personId = peter.Id,
            endCurrent = new { membershipId = created, endReason = "TRANSFERRED_OUT" },
        })).GetProperty("id").GetGuid();
        (await events.NewAsync()).Select(e => (e.MembershipId, e.TeamId, e.Status, e.EndDate, e.Change)).ShouldBe(
        [
            (created, comets.Id, MembershipStatus.Ended, (DateOnly?)_yesterday, MembershipChange.Ended),
            (moved, kestrels.Id, MembershipStatus.Active, null, MembershipChange.Created),
        ], ignoreOrder: true);

        await ChangeAsync(kmsa.Client, MembershipPath(kestrels.Id, moved) + "/end", new { endReason = "RELEASED" });
        (await events.NewAsync()).Select(e => (e.Change, e.EndDate)).ShouldBe([(MembershipChange.Ended, (DateOnly?)MembershipTenant.Today)]);
        await ChangeAsync(kmsa.Client, MembershipPath(kestrels.Id, moved) + "/end", new { endReason = "ADDED_IN_ERROR", note = "Recorded on the wrong team" });
        (await events.NewAsync()).Select(e => (e.MembershipId, e.Change, e.Status)).ShouldBe([(moved, MembershipChange.Voided, MembershipStatus.Ended)]);

        var past = (await AddPlayerAsync(kmsa.Client, kestrels.Id, new
        {
            personId = john.Id,
            startDate = "2024-01-15",
            endDate = "2025-06-30",
            endReason = "RELEASED",
        })).GetProperty("id").GetGuid();
        (await events.NewAsync()).Select(e => (e.MembershipId, e.Change, e.Status, e.EndDate))
            .ShouldBe([(past, MembershipChange.Created, MembershipStatus.Ended, (DateOnly?)new DateOnly(2025, 6, 30))]);

        // An open membership ended as added in error is voided at once (review #154 R2).
        var mistaken = (await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = john.Id, startDate = "2026-03-01" })).GetProperty("id").GetGuid();
        await ChangeAsync(kmsa.Client, MembershipPath(comets.Id, mistaken) + "/end", new { endReason = "ADDED_IN_ERROR" });
        (await events.NewAsync()).Select(e => (e.MembershipId, e.Change, e.Status, e.EndDate)).ShouldBe(
        [
            (mistaken, MembershipChange.Created, MembershipStatus.Active, (DateOnly?)null),
            (mistaken, MembershipChange.Voided, MembershipStatus.Ended, MembershipTenant.Today),
        ]);

        var coach = (await AddStaffAsync(kmsa.Client, kestrels.Id, new { personId = charles.Id, role = "TB_COACH" })).GetProperty("id").GetGuid();
        await ChangeAsync(kmsa.Client, AssignmentPath(kestrels.Id, coach) + "/suspend", new { reason = "Licence lapsed" });
        await ChangeAsync(kmsa.Client, AssignmentPath(kestrels.Id, coach) + "/reinstate", new { });
        await ChangeAsync(kmsa.Client, AssignmentPath(kestrels.Id, coach) + "/end", new { endReason = "CONTRACT_EXPIRED" });
        var staff = await events.NewAsync();
        staff.Select(e => e.Change).ShouldBe(
            [MembershipChange.Created, MembershipChange.Suspended, MembershipChange.Reinstated, MembershipChange.Ended]);
        staff.ShouldAllBe(e => e.MembershipId == coach && e.Kind == MembershipKind.Staff && e.PersonId == charles.Id
            && e.TeamId == kestrels.Id && e.Variant == TestballFull);

        // A past assignment, voided once ended; an open one voided at once (review #154 R2).
        var pastCoach = (await AddStaffAsync(kmsa.Client, kestrels.Id, new
        {
            personId = charles.Id,
            role = "TB_COACH",
            startDate = "2024-01-01",
            endDate = "2024-12-31",
            endReason = "CONTRACT_EXPIRED",
        })).GetProperty("id").GetGuid();
        await ChangeAsync(kmsa.Client, AssignmentPath(kestrels.Id, pastCoach) + "/end", new { endReason = "ADDED_IN_ERROR" });
        var cometsCoach = (await AddStaffAsync(kmsa.Client, comets.Id, new { personId = charles.Id, role = "TB_COACH" })).GetProperty("id").GetGuid();
        await ChangeAsync(kmsa.Client, AssignmentPath(comets.Id, cometsCoach) + "/end", new { endReason = "ADDED_IN_ERROR" });
        (await events.NewAsync()).Select(e => (e.MembershipId, e.Kind, e.Change, e.Status, e.EndDate)).ShouldBe(
        [
            (pastCoach, MembershipKind.Staff, MembershipChange.Created, MembershipStatus.Ended, (DateOnly?)new DateOnly(2024, 12, 31)),
            (pastCoach, MembershipKind.Staff, MembershipChange.Voided, MembershipStatus.Ended, new DateOnly(2024, 12, 31)),
            (cometsCoach, MembershipKind.Staff, MembershipChange.Created, MembershipStatus.Active, null),
            (cometsCoach, MembershipKind.Staff, MembershipChange.Voided, MembershipStatus.Ended, MembershipTenant.Today),
        ]);

        var staffIds = new[] { coach, pastCoach, cometsCoach };
        var messages = await events.AllAsync();
        messages.ShouldAllBe(m => m.TenantId == kmsa.TenantId && m.EventVersion == 1);
        messages.ShouldAllBe(m => m.AggregateType == (staffIds.Contains(m.AggregateId) ? "StaffAssignment" : "PlayerMembership"));

        // IDs and codes only: exactly the record's fields, whatever was sent with the change (review #154 R5).
        string[] fields = ["tenantId", "membershipId", "kind", "teamId", "personId", "variant", "status", "startDate", "endDate", "change"];
        foreach (var message in messages)
        {
            using var payload = JsonDocument.Parse(message.Payload);
            payload.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(fields, ignoreOrder: true);
        }
    }

    private static AsyncServiceScope ScopeFor(IServiceProvider services, Guid tenantId, out ITeamMembers members)
    {
        var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        members = scope.ServiceProvider.GetRequiredService<ITeamMembers>();
        return scope;
    }

    private static async Task ChangeAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The tenant's <c>TeamMembershipChanged</c> messages in the Team Operations outbox, in order.</summary>
    private sealed class EventLog(IServiceProvider services, Guid tenantId)
    {
        private long _seen;

        public async Task<List<OutboxMessage>> AllAsync()
        {
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
            return await scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>().Set<OutboxMessage>().AsNoTracking()
                .Where(m => m.EventName == "TeamMembershipChanged")
                .OrderBy(m => m.Sequence)
                .ToListAsync(Ct);
        }

        /// <summary>The events published since the last call.</summary>
        public async Task<List<TeamMembershipChanged.V1>> NewAsync()
        {
            var fresh = (await AllAsync()).Where(m => m.Sequence > _seen).ToList();
            if (fresh.Count > 0)
            {
                _seen = fresh[^1].Sequence;
            }

            return [.. fresh.Select(m => JsonSerializer.Deserialize<TeamMembershipChanged.V1>(m.Payload, MessageSerialization.Options)!)];
        }
    }
}
