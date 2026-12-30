using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.TeamOperations;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RosterRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>The lineups a start locks: the day they are judged on, and what changes at the same moment (S11-T5b; D7, D8, D10, D14).</summary>
public sealed class StartContestLineupTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    private static readonly string[] _overridable = ["LINEUPS_APPROVED", "OFFICIALS_MINIMUM", "VENUE_SET"];
    private static readonly string[] _officials = ["OFFICIALS_MINIMUM"];

    // 13:50 in Kampala on the contests' day, ten minutes before their time.
    private static readonly DateTimeOffset _matchDay = new(2027, 2, 6, 10, 50, 0, TimeSpan.Zero);

    // D10: a reschedule shows. The dispensation covers the first day only, and both days are still ahead.
    [Fact]
    public async Task A_lineup_is_judged_on_the_contest_s_day_and_not_on_today()
    {
        var team = await TeamAsync();
        var (setup, contest, players) = (team.Side.Setup, team.Contest, team.Players);
        await EndMembershipAsync(team.Side, players[1]);
        var roster = await RosterPathAsync(team.Side);
        await PostOkAsync(setup.Owner, $"{roster}/eligibility/recheck", new { });
        var entry = Id(EntryOf(await setup.Owner.ReadJsonAsync(roster, Ct), players[1]));
        await PostOkAsync(setup.Owner, $"{roster}/entries/{entry}/eligibility/override", new { reason = "Dispensation by the board", expiresOn = "2027-02-08" });
        var approved = await MovedAsync(setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(players))));
        HomeProblemsOf(await ContestAsync(setup, contest)).ShouldBeEmpty();

        await RescheduleAsync(setup, contest, "2027-02-10");

        HomeProblemsOf(await ContestAsync(setup, contest)).ShouldBe([("starters[1].personId", "LINEUP_PLAYER_INELIGIBLE")]);
        await RefusedAsync(
            setup.Owner, $"{team.Path}/late-change", LateChange([.. Starters(players)[..10], Player(players[11])], [], VersionOf(approved)),
            HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID");
    }

    [Fact]
    public async Task Who_left_the_team_before_the_new_day_stops_the_start_until_the_lineup_is_changed()
    {
        var team = await TeamAsync();
        var (setup, contest, players) = (team.Side.Setup, team.Contest, team.Players);
        var charles = await StaffAssignmentRequests.SaveStaffAsync(App.Services, setup.Tenant, new("Charles", "Mwesigwa"), (Football, "HEAD_COACH"));
        var assignment = Id(await StaffAssignmentRequests.AddStaffAsync(
            setup.Owner, team.Side.Team, new { personId = charles.Id, role = "HEAD_COACH", startDate = "2026-01-01" }));
        object[] staff = [new { personId = charles.Id, role = "HEAD_COACH" }];
        var approved = await MovedAsync(
            setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(players), staff: staff)));
        await ApproveAwayAsync(setup, contest);
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 5, 9, 0, 0, TimeSpan.Zero));
        await RescheduleAsync(setup, contest, "2027-02-10");
        HomeProblemsOf(await ContestAsync(setup, contest)).ShouldBeEmpty();

        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 8, 9, 0, 0, TimeSpan.Zero));
        await ReleaseAsync(team, players[1]);
        await PostOkAsync(
            setup.Owner, $"{StaffAssignmentRequests.AssignmentPath(team.Side.Team, assignment)}/end", new { endReason = "RELEASED", endDate = "2027-02-08" });

        (string?, string?)[] left = [("starters[1].personId", "LINEUP_PLAYER_INELIGIBLE"), ("staff[0]", "LINEUP_STAFF_NOT_AT_TEAM")];
        HomeProblemsOf(await ContestAsync(setup, contest)).ShouldBe(left);
        ErrorsOf(await RefusedAsync(
            setup.Owner, $"{team.Path}/late-change", LateChange([.. Starters(players)[..10], Player(players[11])], staff, VersionOf(approved)),
            HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID")).ShouldBe(left);
        await OverrideAsync(setup, contest, "OFFICIALS_MINIMUM", "VENUE_SET");
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 10, 10, 50, 0, TimeSpan.Zero));
        (await SendAsync(setup.Owner, StartPath(contest))).ShouldBe((409, "CONTEST_NOT_READY"));

        await PostOkAsync(
            setup.Owner, $"{team.Path}/late-change", LateChange([Starters(players)[0], .. players[2..12].Select(p => Player(p))], [], VersionOf(approved)));
        (await SendAsync(setup.Owner, StartPath(contest))).ShouldBe((200, null));
    }

    // Owner, 2026-12-30: who left between the scheduled day and a late start doesn't play unless a manager overrides the check.
    [Fact]
    public async Task A_late_start_refuses_a_player_who_left_after_the_scheduled_day_unless_overridden()
    {
        var team = await TeamAsync();
        var (setup, contest, players) = (team.Side.Setup, team.Contest, team.Players);
        await MovedAsync(setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(players))));
        await ApproveAwayAsync(setup, contest);
        await OverrideAsync(setup, contest, "OFFICIALS_MINIMUM", "VENUE_SET");
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 9, 9, 0, 0, TimeSpan.Zero));
        await ReleaseAsync(team, players[1]);

        (await SendAsync(setup.Owner, StartPath(contest))).ShouldBe((409, "CONTEST_NOT_READY"));
        await OverrideAsync(setup, contest, "LINEUPS_APPROVED");
        (await SendAsync(setup.Owner, StartPath(contest))).ShouldBe((200, null));
    }

    // The locked lineup is the record of who played, so it names the entry each player has now, as a submit does (T4a2).
    [Fact]
    public async Task The_locked_lineup_names_the_entry_its_player_has_at_the_start()
    {
        var team = await TeamAsync();
        var (setup, contest, players) = (team.Side.Setup, team.Contest, team.Players);
        await MovedAsync(setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(players))));
        await ApproveAwayAsync(setup, contest);
        await OverrideAsync(setup, contest, "OFFICIALS_MINIMUM", "VENUE_SET");
        var roster = await RosterPathAsync(team.Side);
        await PostOkAsync(setup.Owner, $"{roster}/lock", new { });
        await PostOkAsync(setup.Owner, $"{roster}/reopen", new { reason = "An entry was wrong" });
        var removed = Id(EntryOf(await setup.Owner.ReadJsonAsync(roster, Ct), players[1]));
        await PostOkAsync(setup.Owner, $"{roster}/entries/{removed}/remove", new { reason = "Entered by mistake" });
        await AddEntryAsync(setup.Owner, roster, new { personId = players[1] });
        await ApproveRosterAsync(team.Side);
        var current = Id(EntryOf(await setup.Owner.ReadJsonAsync(roster, Ct), players[1]));
        App.Clock.SetUtcNow(_matchDay);

        (await SendAsync(setup.Owner, StartPath(contest))).ShouldBe((200, null));

        var locked = await setup.Owner.ReadJsonAsync(team.Path, Ct);
        Text(locked, "status").ShouldBe("LOCKED");
        var entry = Items(locked, "starters")[1].GetProperty("rosterEntryId").GetGuid();
        entry.ShouldBe(current);
        entry.ShouldNotBe(removed);
    }

    // D14: both wait on the contest's row and its queue is first come, first served, so the second sees what the first committed.
    [Theory]
    [InlineData("late-change", true, 200, null, 200, null, "LIVE", "LOCKED", 2)]
    [InlineData("late-change", false, 409, "CONTEST_STATUS_INVALID", 200, null, "LIVE", "LOCKED", 1)]
    [InlineData("return", true, 200, null, 200, null, "LIVE", "DRAFT", 1)]
    [InlineData("return", false, 409, "CONTEST_STATUS_INVALID", 200, null, "LIVE", "LOCKED", 1)]
    [InlineData("approve", true, 200, null, 200, null, "LIVE", "LOCKED", 1)]
    [InlineData("approve", false, 409, "CONTEST_STATUS_INVALID", 200, null, "LIVE", "SUBMITTED", 1)]
    [InlineData("override", true, 200, null, 200, null, "LIVE", "LOCKED", 1)]
    [InlineData("override", false, 200, null, 409, "CONTEST_NOT_READY", "NOT_STARTED", "APPROVED", 1)]
    [InlineData("assign", true, 201, null, 200, null, "LIVE", "LOCKED", 1)]
    [InlineData("assign", false, 201, null, 409, "CONTEST_NOT_READY", "NOT_STARTED", "APPROVED", 1)]
    public async Task A_start_and_a_change_of_what_it_judges_take_turns(
        string other, bool changeFirst, int changed, string? changeCode, int started, string? startCode, string contestStatus, string lineupStatus, int revision)
    {
        var team = await TeamAsync(requiresApproval: other == "approve");
        var (setup, contest, players) = (team.Side.Setup, team.Contest, team.Players);
        var lineup = await MovedAsync(setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(players))));
        await OverrideAsync(setup, contest, other is "override" or "assign" ? ["LINEUPS_APPROVED", "VENUE_SET"] : _overridable);
        var referee = await RefereeAsync(setup);
        App.Clock.SetUtcNow(_matchDay);
        var version = VersionOf(lineup);
        Task<(int, string?)> Start() => SendAsync(setup.Owner, StartPath(contest));
        Task<(int, string?)> Change() => other switch
        {
            "late-change" => SendAsync(setup.Owner, $"{team.Path}/late-change", LateChange([.. Starters(players)[..10], Player(players[11])], [], version)),
            "return" => SendAsync(setup.Owner, $"{team.Path}/return", new { reason = "Wrong captain", version }),
            "approve" => SendAsync(setup.Owner, $"{team.Path}/approve", new { version }),
            "override" => SendAsync(setup.Owner, OverridesPath(contest), new { checks = _officials, reason = "The council agreed" }),
            _ => SendAsync(setup.Owner, $"/api/admin/v1/contests/{contest}/officials", new { personId = referee, role = "REFEREE" }),
        };

        (int, string?)[] answers = [];
        await ExecuteAsync(setup.Tenant, async holding =>
        {
            await using var held = await holding.Database.BeginTransactionAsync(Ct);
            await holding.Database.ExecuteSqlAsync($"SELECT 1 FROM operations.contests WHERE id = {contest} FOR UPDATE", Ct);
            var first = changeFirst ? Change() : Start();
            await WaitAsync(holding, first);
            var second = changeFirst ? Start() : Change();
            await WaitAsync(holding, first, second);
            await held.CommitAsync(Ct);
            answers = await Task.WhenAll(first, second);
        });

        answers.ShouldBe(changeFirst ? [(changed, changeCode), (started, startCode)] : [(started, startCode), (changed, changeCode)]);
        Text(await ContestAsync(setup, contest), "status").ShouldBe(contestStatus);
        var after = await setup.Owner.ReadJsonAsync(team.Path, Ct);
        (Text(after, "status"), after.GetProperty("revision").GetInt32()).ShouldBe((lineupStatus, revision));
    }

    private static async Task WaitAsync(DbContext holding, params Task[] running)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (await WaitingOnRowsAsync(holding) < running.Length)
        {
            running.ShouldAllBe(request => !request.IsCompleted, "A request finished without waiting for the contest's row.");
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The requests never waited on the contest's row.");
            await holding.Database.ExecuteSqlAsync($"SELECT pg_stat_clear_snapshot()", Ct);
            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }
    }

    private static string StartPath(Guid contest) => $"/api/admin/v1/contests/{contest}/start";

    private static object LateChange(object[] starters, object[] staff, uint version) =>
        new { reason = "Hurt while warming up", starters, bench = Array.Empty<object>(), staff, version };

    private static async Task OverrideAsync(Setup setup, Guid contest, params string[] checks) =>
        await PostOkAsync(setup.Owner, OverridesPath(contest), new { checks, reason = "The council agreed by phone" });

    private static async Task RescheduleAsync(Setup setup, Guid contest, string date) => await PostOkAsync(
        setup.Owner, $"{FixturesPath(setup)}/{contest}/reschedule", new { date, time = "14:00", reason = "The pitch is waterlogged", conflictsReviewed = true });

    private static async Task ReleaseAsync(Team team, Guid person)
    {
        var owner = team.Side.Setup.Owner;
        var path = $"/api/admin/v1/teams/{team.Side.Team}/player-memberships";
        var membership = Id(Items(await owner.ReadJsonAsync(path, Ct)).Single(m => Id(m.GetProperty("person")) == person));
        await PostOkAsync(owner, $"{path}/{membership}/end", new { endReason = "RELEASED", endDate = "2027-02-08" });
    }

    private static List<(string?, string?)> HomeProblemsOf(JsonElement contest) =>
    [
        .. Items(Items(contest.GetProperty("readiness"), "checks").Single(c => Text(c, "check") == "LINEUPS_APPROVED"), "problems")
            .Where(p => Text(p, "side") == "HOME" && p.GetProperty("lineupProblems").ValueKind == JsonValueKind.Array)
            .SelectMany(p => Items(p, "lineupProblems")).Select(p => (Text(p, "field"), Text(p, "code"))),
    ];

    private static async Task<(int Status, string? Code)> SendAsync(HttpClient client, string path, object? body = null)
    {
        using var response = body is null ? await client.PostAsync(path, null, Ct) : await client.PostAsJsonAsync(path, body, Ct);
        return ((int)response.StatusCode, response.IsSuccessStatusCode ? null : Text(await response.Content.ReadFromJsonAsync<JsonElement>(Ct), "code"));
    }
}
