using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>The team's door to its lineup: its own side only, and the opponent's once play has begun (S11-T4c; D9).</summary>
public sealed class TeamLineupTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    [Fact]
    public async Task A_team_manager_picks_submits_and_reads_why_it_came_back()
    {
        var team = await TeamAsync(requiresApproval: true);
        var (setup, players) = (team.Side.Setup, team.Players);
        var path = TeamPath(team.Side.Team, team.Contest);
        using var joan = await ManagerAsync(setup, team.Side.Team);

        var empty = await joan.ReadJsonAsync(path, Ct);
        empty.EnumerateObject().Select(p => p.Name).ShouldBe(["lineup", "returnReason", "opponent"]);
        (Text(Own(empty), "status"), Text(Own(empty), "side"), Text(empty, "returnReason")).ShouldBe((null, "HOME", null));
        Items(await joan.ReadJsonAsync(path + "/candidates", Ct), "players").Count.ShouldBe(12);

        var saved = await PutAsync(joan, path, Selection(Starters(players)[..8]));
        ErrorsOf(await RefusedAsync(
                joan, path + "/submit", new { version = VersionOf(Own(saved)) }, HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID"))
            .ShouldBe([("starters", "LINEUP_SHORT")]);
        var submitted = await PostOkAsync(joan, path + "/submit", new { shortConfirmed = true, version = VersionOf(Own(saved)) });
        Text(Own(submitted), "status").ShouldBe("SUBMITTED");

        // The competition's side sends it back.
        await PostOkAsync(setup.Owner, team.Path + "/return", new { reason = "Three more have arrived", version = VersionOf(Own(submitted)) });
        var returned = await joan.ReadJsonAsync(path, Ct);
        (Text(Own(returned), "status"), Text(returned, "returnReason")).ShouldBe(("DRAFT", "Three more have arrived"));

        // Two people save what both have read: one wins.
        var selection = Selection(Starters(players), [Player(players[11])], version: VersionOf(Own(returned)));
        var answers = await Task.WhenAll(
            StatusAsync(joan, path, selection), StatusAsync(setup.Owner, team.Path, Selection(Starters(players), version: VersionOf(Own(returned)))));
        answers.ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true);

        var again = await PostOkAsync(joan, path + "/submit", new { version = VersionOf(Own(await joan.ReadJsonAsync(path, Ct))) });
        (Text(Own(again), "status"), Own(again).GetProperty("revision").GetInt32(), Text(again, "returnReason")).ShouldBe(("SUBMITTED", 2, null));

        var audit = (await LineupAuditAsync()).Where(e => e.ActionCode == "lineup.submit" && e.Outcome == AuditOutcome.Success).ToList();
        audit.Count.ShouldBe(2);
        audit.ShouldAllBe(e => e.EntityType == "ContestLineup" && e.EntityId != null);
    }

    [Fact]
    public async Task A_team_manager_works_on_their_own_lineup_only()
    {
        var team = await TeamAsync();
        var (setup, contest) = (team.Side.Setup, team.Contest);
        var away = SideOf(setup, (await ContestsAsync(setup.Tenant)).Single(c => c.Id == contest), ContestSide.Away);
        using var joan = await ManagerAsync(setup, team.Side.Team);
        var own = await PutAsync(joan, TeamPath(team.Side.Team, contest), Selection(Starters(team.Players)));
        var version = new { version = VersionOf(Own(own)) };

        // Neither the other team's door nor the contest's, their own side included.
        foreach (var closed in new[] { TeamPath(away.Team, contest), LineupPath(contest), LineupPath(contest, "away") })
        {
            await GetRefusedAsync(joan, closed, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await GetRefusedAsync(joan, closed + "/candidates", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await SaveRefusedAsync(joan, closed, Selection(), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await RefusedAsync(joan, closed + "/submit", version, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        await GetRefusedAsync(joan, LineupPath(contest) + "/history", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(joan, LineupPath(contest) + "/approve", version, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(
            joan, LineupPath(contest) + "/return", new { reason = "Wrong captain", version.version }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(
            joan, LineupPath(contest) + "/late-change",
            new { reason = "Hurt", starters = Array.Empty<object>(), bench = Array.Empty<object>(), staff = Array.Empty<object>(), version.version },
            HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");

        // A contest that doesn't exist, and a team that isn't in this one: the owner may use any team's door.
        var unknown = TeamPath(team.Side.Team, Guid.CreateVersion7());
        await GetRefusedAsync(joan, unknown, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await GetRefusedAsync(joan, unknown + "/candidates", HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        var stranger = TeamPath(Guid.CreateVersion7(), contest);
        await GetRefusedAsync(setup.Owner, stranger, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await SaveRefusedAsync(setup.Owner, stranger, Selection(), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(setup.Owner, stranger + "/submit", version, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await ExecuteAsync(setup.Tenant, async context => (await context.Set<ContestLineup>().CountAsync(Ct)).ShouldBe(1));

        // Every try to change something is audited, at the wrong door too.
        var audit = await LineupAuditAsync();
        audit.Count(e => e is { ActionCode: "lineup.update", Outcome: AuditOutcome.Success, EntityId: not null }).ShouldBe(1);
        audit.Count(e => e is { ActionCode: "lineup.update", Outcome: AuditOutcome.Denied, ErrorCode: "AUTH_FORBIDDEN" }).ShouldBe(3);
        audit.Count(e => e is { ActionCode: "lineup.submit", Outcome: AuditOutcome.Denied, ErrorCode: "AUTH_FORBIDDEN" }).ShouldBe(3);
        var missed = audit.Where(e => e.ErrorCode == "CONTEST_NOT_FOUND").ToList();
        missed.Select(e => e.ActionCode).ShouldBe(["lineup.update", "lineup.submit"], ignoreOrder: true);
        missed.ShouldAllBe(e => e.Outcome == AuditOutcome.Failure && e.Metadata!.Contains(contest.ToString()) && e.Metadata.Contains("teamId"));
    }

    [Fact]
    public async Task A_draft_or_another_tenant_s_contest_is_not_found_at_the_team_s_door()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var path = TeamPath(setup.Teams[0], contest);
        using var joan = await ManagerAsync(setup, setup.Teams[0]);
        await NothingThereAsync(joan);

        await PublishContestAsync(setup, contest, "NOT_STARTED");
        Text(Own(await joan.ReadJsonAsync(path, Ct)), "status").ShouldBeNull();
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await NothingThereAsync(stranger);

        async Task NothingThereAsync(HttpClient client)
        {
            await GetRefusedAsync(client, path, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
            await GetRefusedAsync(client, path + "/candidates", HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
            await SaveRefusedAsync(client, path, Selection(), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
            await RefusedAsync(client, path + "/submit", new { version = 1 }, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        }
    }

    [Fact]
    public async Task An_opponent_s_lineup_that_waits_for_approval_stays_hidden_after_the_start()
    {
        var team = await TeamAsync(requiresApproval: true);
        var (setup, contest) = (team.Side.Setup, team.Contest);
        var away = SideOf(setup, (await ContestsAsync(setup.Tenant)).Single(c => c.Id == contest), ContestSide.Away);
        var path = TeamPath(away.Team, contest);
        using var moses = await ManagerAsync(setup, away.Team);
        var draft = await SavedAsync(setup.Owner, team.Path, Selection(Starters(team.Players)));
        var submitted = await PostOkAsync(setup.Owner, team.Path + "/submit", new { version = VersionOf(draft) });
        Text(submitted, "status").ShouldBe("SUBMITTED");

        await PublishContestAsync(setup, contest, "LIVE");
        var waiting = await moses.ReadJsonAsync(path, Ct);
        Opponent(waiting).ShouldBe((true, false));
        waiting.GetRawText().ShouldNotContain("Okello");

        // What the start makes of an approved one (T5).
        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"UPDATE operations.contest_lineups SET status = 'LOCKED' WHERE contest_id = {contest}", Ct));
        Opponent(await moses.ReadJsonAsync(path, Ct)).ShouldBe((true, true));
    }

    [Fact]
    public async Task The_opponent_s_lineup_shows_only_once_play_has_begun_and_it_was_approved()
    {
        var team = await TeamAsync();
        var (setup, contest) = (team.Side.Setup, team.Contest);
        var away = SideOf(setup, (await ContestsAsync(setup.Tenant)).Single(c => c.Id == contest), ContestSide.Away);
        var path = TeamPath(away.Team, contest);
        using var moses = await ManagerAsync(setup, away.Team);
        Opponent(await moses.ReadJsonAsync(path, Ct)).ShouldBe((false, false));

        var draft = await SavedAsync(setup.Owner, team.Path, Selection(Starters(team.Players), [Player(team.Players[11])]));
        Opponent(await moses.ReadJsonAsync(path, Ct)).ShouldBe((false, false), "a draft is nobody else's business");

        // Play began without an approved lineup: there is none to show.
        await PublishContestAsync(setup, contest, "LIVE");
        Opponent(await moses.ReadJsonAsync(path, Ct)).ShouldBe((false, false));

        await PublishContestAsync(setup, contest, "NOT_STARTED");
        await PostOkAsync(setup.Owner, team.Path + "/submit", new { version = VersionOf(draft) });
        foreach (var status in new[] { "NOT_STARTED", "DELAYED", "POSTPONED", "CANCELLED" })
        {
            await PublishContestAsync(setup, contest, status);
            var before = await moses.ReadJsonAsync(path, Ct);
            Opponent(before).ShouldBe((true, false), status);
            before.GetRawText().ShouldNotContain("Okello");
        }

        foreach (var status in new[] { "LIVE", "INTERRUPTED", "SUSPENDED", "ABANDONED", "ENDED", "CLOSED" })
        {
            await PublishContestAsync(setup, contest, status);
            Opponent(await moses.ReadJsonAsync(path, Ct)).ShouldBe((true, true), status);
        }

        var shown = (await moses.ReadJsonAsync(path, Ct)).GetProperty("opponent").GetProperty("lineup");
        PeopleOf(shown, "starters").ShouldBe(team.Players[..11]);
        PeopleOf(shown, "bench").ShouldBe([team.Players[11]]);
        var player = Items(shown, "starters")[0];
        player.EnumerateObject().Select(p => p.Name).ShouldBe(["person", "shirtNumber", "position", "specialRoles"]);
        player.GetProperty("person").EnumerateObject().Select(p => p.Name).ShouldBe(["id", "displayName"], "not who is a minor");
    }

    private static string TeamPath(Guid team, Guid contest) => $"/api/admin/v1/teams/{team}/contests/{contest}/lineup";

    private Task<HttpClient> ManagerAsync(Setup setup, Guid team) =>
        MemberAsync(setup, "joan.nansubuga@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, team);

    private static JsonElement Own(JsonElement answer) => answer.GetProperty("lineup");

    private static (bool Submitted, bool Shown) Opponent(JsonElement answer)
    {
        var opponent = answer.GetProperty("opponent");
        opponent.GetProperty("team").ValueKind.ShouldBe(JsonValueKind.Object);
        return (opponent.GetProperty("submitted").GetBoolean(), opponent.GetProperty("lineup").ValueKind != JsonValueKind.Null);
    }

    private static async Task<JsonElement> PutAsync(HttpClient client, string path, object selection)
    {
        using var response = await client.PutAsJsonAsync(path, selection, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        response.Headers.ETag!.Tag.ShouldBe($"\"{VersionOf(Own(answer))}\"");
        return answer;
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path, object selection)
    {
        using var response = await client.PutAsJsonAsync(path, selection, Ct);
        return response.StatusCode;
    }

    private static async Task GetRefusedAsync(HttpClient client, string path, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(path, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }
}
