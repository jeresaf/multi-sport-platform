using System.Net;
using System.Net.Http.Json;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.StaffAssignmentRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// A team manager (S08 D13, D14, Q65) works on their own team only: they read it and change its players and staff, and
/// another team's routes, the team's other edits and tenant-wide reads are <c>403 AUTH_FORBIDDEN</c>. Every scoped
/// endpoint is covered by <c>AuthorizationMatrixTests</c>; this is the flow through the handlers.
/// </summary>
public sealed class TeamManagerTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly PersonBiodata _peterOchieng = new("Peter", "Ochieng");

    [Fact]
    public async Task A_team_manager_changes_their_teams_players_and_staff_and_nothing_of_another_team()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, _peterOchieng);
        var florence = await SaveStaffAsync(App.Services, kmsa.TenantId, FlorenceAkurut, (TestballFull, "TB_PHYSIO"));
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var swiftsCoach = (await AddStaffAsync(kmsa.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH" })).GetProperty("id").GetGuid();
        using var joan = await kmsa.TeamManagerAsync(App.Services, "joan.nansubuga@kmsa.example", kestrels.Id);

        var player = (await AddPlayerAsync(joan, kestrels.Id, new { personId = peter.Id, shirtNumber = "15" })).GetProperty("id").GetGuid();
        using var suspended = await joan.PostAsJsonAsync(MembershipPath(kestrels.Id, player) + "/suspend", new { reason = "Registration fee unpaid" }, Ct);
        var physio = (await AddStaffAsync(joan, kestrels.Id, new { personId = florence.Id, role = "TB_PHYSIO" })).GetProperty("id").GetGuid();
        using var ended = await joan.PostAsJsonAsync(AssignmentPath(kestrels.Id, physio) + "/end", new { endReason = "RELEASED" }, Ct);
        using var team = await joan.GetAsync(TeamPath(kestrels.Id), Ct);
        using var players = await joan.GetAsync(MembershipsPath(kestrels.Id), Ct);

        suspended.StatusCode.ShouldBe(HttpStatusCode.OK, await suspended.Content.ReadAsStringAsync(Ct));
        ended.StatusCode.ShouldBe(HttpStatusCode.OK, await ended.Content.ReadAsStringAsync(Ct));
        team.StatusCode.ShouldBe(HttpStatusCode.OK);
        players.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Another team, the team's own edits (the registrar's, Q65) and tenant-wide reads.
        using var otherTeam = await joan.GetAsync(TeamPath(swifts.Id), Ct);
        using var otherStaff = await joan.GetAsync(AssignmentsPath(swifts.Id), Ct);
        using var otherAdd = await joan.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = peter.Id }, Ct);
        using var otherEnd = await joan.PostAsJsonAsync(AssignmentPath(swifts.Id, swiftsCoach) + "/end", new { endReason = "RELEASED" }, Ct);
        using var update = await joan.PutAsJsonAsync(TeamPath(kestrels.Id), new { }, Ct);
        using var rename = await joan.PostAsJsonAsync(TeamRenamePath(kestrels.Id), new { }, Ct);
        using var teams = await joan.GetAsync(TeamsPath, Ct);
        using var people = await joan.GetAsync("/api/admin/v1/people", Ct);
        using var policies = await joan.GetAsync(TeamPolicyPath, Ct);

        foreach (var refused in new[] { otherTeam, otherStaff, otherAdd, otherEnd, update, rename, teams, people, policies })
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        (await StoredAssignmentsAsync(App.Services, kmsa.TenantId)).Single(a => a.Id == swiftsCoach).EndDate.ShouldBeNull();
    }

    // Review #152 R1 (owner): a move ends the player's membership in their other team, so it needs player_membership.end
    // there too. A manager of the new team only is refused and the other team keeps the player; a manager of both moves them.
    [Fact]
    public async Task A_team_manager_moves_a_player_only_from_a_team_they_also_manage()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, _peterOchieng);
        var atComets = (await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2026-01-10" }))
            .GetProperty("id").GetGuid();
        using var joan = await kmsa.TeamManagerAsync(App.Services, "joan.nansubuga@kmsa.example", kestrels.Id);
        using var esther = await kmsa.TeamManagerAsync(App.Services, "esther.nabirye@kmsa.example", kestrels.Id, comets.Id);
        var move = new { personId = peter.Id, endCurrent = new { membershipId = atComets, endReason = "TRANSFERRED_OUT" } };

        using var conflict = await joan.PostAsJsonAsync(MembershipsPath(kestrels.Id), new { personId = peter.Id }, Ct);
        using var refused = await joan.PostAsJsonAsync(MembershipsPath(kestrels.Id), move, Ct);

        await conflict.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        var stored = await StoredMembershipsAsync(App.Services, kmsa.TenantId);
        stored.ShouldHaveSingleItem().ShouldSatisfyAllConditions(m => m.Id.ShouldBe(atComets), m => m.EndDate.ShouldBeNull());

        var moved = await AddPlayerAsync(esther, kestrels.Id, move);

        moved.GetProperty("status").GetString().ShouldBe("ACTIVE");
        (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).Single(m => m.Id == atComets).EndDate
            .ShouldBe(MembershipTenant.Today.AddDays(-1));
    }
}
