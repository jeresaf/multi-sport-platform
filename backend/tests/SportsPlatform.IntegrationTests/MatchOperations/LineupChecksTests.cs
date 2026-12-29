using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Competitions;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.TeamOperations;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Domain.People;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>Whom a side can pick, and a draft's problems against the roster, the staff and the rules (S11-T4a2; D7, D9).</summary>
public sealed class LineupChecksTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    private static readonly string[] _firstNames =
        ["John", "Brian", "Isaac", "Samuel", "Patrick", "Daniel", "Moses", "Joseph", "Emmanuel", "Ronald", "Ivan", "Henry"];

    [Fact]
    public async Task A_draft_s_problems_follow_the_roster_the_people_and_the_rules()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var home = SideOf(setup, contest);
        var players = new List<Guid>();
        foreach (var (index, name) in _firstNames.Index())
        {
            players.Add(await PlayerAsync(home, name, "Okello", $"{index + 1}", new DateOnly(1998, 4, 2)));
        }

        var charles = await StaffAssignmentRequests.SaveStaffAsync(
            App.Services, setup.Tenant, new PersonBiodata("Charles", "Mwesigwa"), (Football, "HEAD_COACH"));
        var assignment = Id(await StaffAssignmentRequests.AddStaffAsync(
            setup.Owner, home.Team, new { personId = charles.Id, role = "HEAD_COACH", startDate = "2026-01-01" }));
        object[] staff = [new { personId = charles.Id, role = "HEAD_COACH" }];
        var path = LineupPath(contest.Id);
        Problems(await setup.Owner.ReadJsonAsync(path, Ct)).ShouldBeNull("nobody has saved one");
        var empty = await SavedAsync(setup.Owner, path, Selection());
        Codes(empty).ShouldBe(["LINEUP_ROSTER_NOT_APPROVED", "LINEUP_STARTERS_TOO_FEW", "LINEUP_POSITION_COUNT", "LINEUP_SPECIAL_ROLE_NOT_ONE"]);
        var goalkeepers = Problems(empty)![2];
        goalkeepers.EnumerateObject().Select(p => p.Name).ShouldBe(["code", "field", "personId", "subject", "count", "min", "max"]);
        (Text(goalkeepers, "field"), Text(goalkeepers, "subject"), goalkeepers.GetProperty("count").GetInt32()).ShouldBe(("starters", "GK", 0));

        await RosterRequests.LowerRosterMinimumAsync(App.Services, setup.Tenant, setup.Edition);
        await ApproveRosterAsync(home);
        object[] starters = [Player(players[0], "1", "GK", "CAPTAIN"), .. players[1..11].Select(p => Player(p))];
        var full = await SavedAsync(setup.Owner, path, Selection(starters, [Player(players[11])], staff, VersionOf(empty)));
        Codes(full).ShouldBeEmpty();

        var shortTeam = await SavedAsync(setup.Owner, path, Selection(starters[..7], [Player(players[11])], version: VersionOf(full)));
        Codes(shortTeam).ShouldBe(["LINEUP_SHORT"]);
        var saved = await SavedAsync(setup.Owner, path, Selection(starters, [Player(players[11])], staff, VersionOf(shortTeam)));

        // Changes elsewhere show at the next read, and nothing of the lineup changes.
        await EndMembershipAsync(home, players[1]);
        await PostOkAsync(
            setup.Owner, $"{StaffAssignmentRequests.AssignmentPath(home.Team, assignment)}/end", new { endReason = "RELEASED", endDate = "2026-10-01" });
        await PostOkAsync(setup.Owner, $"/api/admin/v1/people/{players[11]}/deactivate", new { reason = "Moved abroad" });
        await AmendRulesAsync(setup.Owner, setup.League, setup.Edition, benchMax: 0, "Board decision, 12 October");
        var later = await setup.Owner.ReadJsonAsync(path, Ct);
        Problems(later)!.Select(p => (Text(p, "code"), Text(p, "field"))).ShouldBe(
        [
            ("LINEUP_BENCH_TOO_MANY", "bench"), ("LINEUP_PLAYER_INELIGIBLE", "starters[1].personId"), ("LINEUP_PLAYER_NOT_ACTIVE", "bench[0].personId"),
            ("LINEUP_STAFF_NOT_AT_TEAM", "staff[0]"),
        ]);
        VersionOf(later).ShouldBe(VersionOf(saved));

        var candidates = await setup.Owner.ReadJsonAsync(path + "/candidates", Ct);
        Items(candidates, "players").Select(p => (Text(p, "eligibility"), Text(p, "status"))).Distinct()
            .ShouldBe([("ELIGIBLE", "ACTIVE"), ("INELIGIBLE", "ACTIVE"), ("ELIGIBLE", "INACTIVE")], ignoreOrder: true);

        // Not a draft, or not to be played as planned: nothing to say.
        await PublishContestAsync(setup, contest.Id, "LIVE");
        Problems(await setup.Owner.ReadJsonAsync(path, Ct)).ShouldBeNull();
        await PublishContestAsync(setup, contest.Id, "DELAYED");
        Problems(await setup.Owner.ReadJsonAsync(path, Ct)).ShouldNotBeNull();
        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync($"UPDATE operations.contest_lineups SET status = 'APPROVED', revision = 1, rules_version = 1", Ct));
        Problems(await setup.Owner.ReadJsonAsync(path, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task A_side_picks_from_its_roster_and_active_staff()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var home = SideOf(setup, contest);
        var brian = await PlayerAsync(home, "Brian", "Ssemakula", "10");
        var john = await PlayerAsync(home, "John", "Okello", "9", new DateOnly(1998, 4, 2));
        await PlayerAsync(SideOf(setup, contest, ContestSide.Away), "Samuel", "Okot", "4");
        var charles = await StaffAsync(home, "Charles", "Mwesigwa", "HEAD_COACH");
        var path = LineupPath(contest.Id) + "/candidates";

        var found = await setup.Owner.ReadJsonAsync(path, Ct);

        found.EnumerateObject().Select(p => p.Name).ShouldBe(["rosterStatus", "players", "staff"]);
        Text(found, "rosterStatus").ShouldBe("DRAFT");
        var players = Items(found, "players");
        players[0].EnumerateObject().Select(p => p.Name).ShouldBe(["person", "status", "rosterEntryId", "shirtNumber", "position", "eligibility"]);
        players.Select(p => (Id(p.GetProperty("person")), Text(p, "shirtNumber"), Text(p, "eligibility"))).ShouldBe([(john, "9", "ELIGIBLE"), (brian, "10", "CONDITIONAL")], "nobody knows whether Brian is a minor");
        Text(players[0].GetProperty("person"), "ageStatus").ShouldBe("ADULT");
        Items(found, "staff").Select(s => (Id(s.GetProperty("person")), Text(s, "role"))).ShouldBe([(charles, "HEAD_COACH")]);

        // What is offered can be saved.
        var saved = await SavedAsync(setup.Owner, LineupPath(contest.Id), Selection([Player(john)], [Player(brian)], [new { personId = charles, role = "HEAD_COACH" }]));
        Items(saved, "starters")[0].GetProperty("rosterEntryId").GetGuid().ShouldBe(players[0].GetProperty("rosterEntryId").GetGuid());

        // Those who save lineups see whom they can name; a reader doesn't.
        using var patrick = await MemberAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, contest.Id);
        using var ruth = await MemberAsync(setup, "ruth.akello@kmsa.example", IdentityRoles.Viewer, AssignmentScope.Tenant);
        Items(await patrick.ReadJsonAsync(path, Ct), "players").Count.ShouldBe(2);
        await CandidatesRefusedAsync(ruth, path, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await CandidatesRefusedAsync(
            patrick, LineupPath((await ContestsAsync(setup.Tenant))[1].Id) + "/candidates", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");

        await PublishContestAsync(setup, contest.Id, "POSTPONED");
        await CandidatesRefusedAsync(setup.Owner, path, HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
    }

    [Fact]
    public async Task Nobody_is_offered_before_the_side_or_the_contest_is_known()
    {
        var setup = await SetUpAsync(entrants: 4, knockout: true);
        await PublishAsync(setup, new { order = setup.Registrations });
        await GenerateAsync(setup);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        var final = LineupPath(contests[2].Id) + "/candidates";
        await CandidatesRefusedAsync(setup.Owner, final, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        await CandidatesRefusedAsync(setup.Owner, final, HttpStatusCode.Conflict, "LINEUP_TEAM_UNDECIDED");
        Items(await setup.Owner.ReadJsonAsync(LineupPath(contests[0].Id) + "/candidates", Ct), "players").ShouldBeEmpty();
    }

    private static List<JsonElement>? Problems(JsonElement lineup) =>
        lineup.GetProperty("problems").ValueKind == JsonValueKind.Null ? null : Items(lineup, "problems");

    private static List<string?> Codes(JsonElement lineup) => [.. Problems(lineup)!.Select(p => Text(p, "code"))];

    private static async Task CandidatesRefusedAsync(HttpClient client, string path, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(path, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }
}
