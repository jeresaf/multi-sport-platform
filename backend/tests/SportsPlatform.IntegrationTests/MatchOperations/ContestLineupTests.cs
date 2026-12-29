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
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>Saving and reading a side's draft lineup at the contest's door (S11-T4a1; D6, D7, D9).</summary>
public sealed class ContestLineupTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    [Fact]
    public async Task A_draft_is_saved_incomplete_read_back_and_replaced_whole()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var home = SideOf(setup, contest);
        var john = await PlayerAsync(home, "John", "Okello", "1", new DateOnly(1998, 4, 2));
        var brian = await PlayerAsync(home, "Brian", "Ssemakula", "9", new DateOnly(2012, 5, 9));
        var isaac = await PlayerAsync(home, "Isaac", "Mugisha", "10");
        var charles = await StaffAsync(home, "Charles", "Mwesigwa", "HEAD_COACH");
        var path = LineupPath(contest.Id);

        var none = await setup.Owner.ReadJsonAsync(path, Ct);
        none.EnumerateObject().Select(p => p.Name).ShouldBe(["side", "team", "status", "revision", "shortConfirmed", "starters", "bench", "staff", "problems", "version"]);
        (Text(none, "side"), Text(none, "status"), VersionOf(none)).ShouldBe(("HOME", null, 0u));
        Id(none.GetProperty("team")).ShouldBe(home.Team);

        var first = await SavedAsync(setup.Owner, path, Selection(
            [Player(john, "1", "GK", "CAPTAIN"), Player(brian, "19")],
            [Player(isaac)],
            [new { personId = charles, role = "HEAD_COACH" }],
            version: 0));

        Text(first, "status").ShouldBe("DRAFT");
        (await setup.Owner.ReadJsonAsync(path, Ct)).GetRawText().ShouldBe(first.GetRawText());
        PeopleOf(first, "starters").ShouldBe([john, brian]);
        PeopleOf(first, "bench").ShouldBe([isaac]);
        PeopleOf(first, "staff").ShouldBe([charles]);
        var (captain, minor) = (Items(first, "starters")[0], Items(first, "starters")[1]);
        captain.EnumerateObject().Select(p => p.Name).ShouldBe(["person", "rosterEntryId", "shirtNumber", "position", "specialRoles"]);
        captain.GetProperty("person").EnumerateObject().Select(p => p.Name).ShouldBe(["id", "displayName", "ageStatus"]);
        (Text(captain, "shirtNumber"), Text(captain, "position"), Items(captain, "specialRoles").Single().GetString()).ShouldBe(("1", "GK", "CAPTAIN"));

        // Not the roster's 9: a number may differ in one contest.
        (Text(minor, "shirtNumber"), Text(minor, "position"), Text(minor.GetProperty("person"), "ageStatus")).ShouldBe(("19", null, "MINOR"));

        // The other side is its own lineup.
        VersionOf(await setup.Owner.ReadJsonAsync(LineupPath(contest.Id, "away"), Ct)).ShouldBe(0u);

        // The same again changes nothing.
        var again = await SavedAsync(setup.Owner, path, Selection(
            [Player(john, "1", "GK", "CAPTAIN"), Player(brian, "19")], [Player(isaac)], [new { personId = charles, role = "HEAD_COACH" }], VersionOf(first)));
        VersionOf(again).ShouldBe(VersionOf(first));

        // Places and numbers swapped, someone off the bench and the staff left out.
        var second = await SavedAsync(setup.Owner, path, Selection(
            [Player(brian, "1"), Player(isaac, "19", "ST", "CAPTAIN")], [Player(john, "10")], version: VersionOf(first)));
        VersionOf(second).ShouldNotBe(VersionOf(first));
        PeopleOf(second, "starters").ShouldBe([brian, isaac]);
        Items(second, "starters").Concat(Items(second, "bench")).Select(p => Text(p, "shirtNumber")).ShouldBe(["1", "19", "10"]);
        Items(second, "staff").ShouldBeEmpty();
        (await setup.Owner.ReadJsonAsync(path, Ct)).GetRawText().ShouldBe(second.GetRawText());

        var entries = await LineupAuditAsync();
        entries.Select(e => (e.ActionCode, e.Outcome, e.EntityType))
            .ShouldBe(Enumerable.Repeat(("lineup.update", AuditOutcome.Success, (string?)"ContestLineup"), 3));
        entries.ShouldAllBe(e => e.Metadata!.Contains(john.ToString()) && e.Metadata.Contains(contest.Id.ToString()) && !e.Metadata.Contains("Okello"));
        entries.Select(e => e.EntityId).Distinct().Count().ShouldBe(1);
    }

    // D8: nobody overwrites a selection they haven't seen.
    [Fact]
    public async Task A_save_names_the_lineup_it_replaces()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var john = await PlayerAsync(SideOf(setup, contest), "John", "Okello", "1");
        var path = LineupPath(contest.Id);
        await SaveRefusedAsync(setup.Owner, path, Selection(version: 7), HttpStatusCode.Conflict, "LINEUP_CONCURRENCY_CONFLICT");

        var firsts = await Task.WhenAll(
            setup.Owner.PutAsJsonAsync(path, Selection([Player(john)]), Ct), setup.Owner.PutAsJsonAsync(path, Selection(bench: [Player(john)]), Ct));
        firsts.Select(r => r.StatusCode).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        await firsts.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, "LINEUP_CONCURRENCY_CONFLICT");
        var seen = VersionOf(await setup.Owner.ReadJsonAsync(path, Ct));

        await SaveRefusedAsync(setup.Owner, path, Selection(), HttpStatusCode.Conflict, "LINEUP_CONCURRENCY_CONFLICT");
        var latest = VersionOf(await SavedAsync(setup.Owner, path, Selection([Player(john, "5")], version: seen)));
        await SaveRefusedAsync(setup.Owner, path, Selection(version: seen), HttpStatusCode.Conflict, "LINEUP_CONCURRENCY_CONFLICT");

        using var matching = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(Selection()) };
        matching.Headers.Add("If-Match", $"\"{latest}\"");
        using var emptied = await setup.Owner.SendAsync(matching, Ct);
        emptied.StatusCode.ShouldBe(HttpStatusCode.OK, await emptied.Content.ReadAsStringAsync(Ct));
        Items(await emptied.Content.ReadFromJsonAsync<JsonElement>(Ct), "starters").ShouldBeEmpty();

        using var whatever = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(Selection([Player(john)])) };
        whatever.Headers.Add("If-Match", "*");
        using var replaced = await setup.Owner.SendAsync(whatever, Ct);
        replaced.StatusCode.ShouldBe(HttpStatusCode.OK, await replaced.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Everyone_and_every_code_that_doesnt_belong_is_answered_at_once()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var home = SideOf(setup, contest);
        var john = await PlayerAsync(home, "John", "Okello");
        var opponent = await PlayerAsync(SideOf(setup, contest, ContestSide.Away), "Samuel", "Okot");
        var coach = await StaffAsync(home, "Charles", "Mwesigwa", "HEAD_COACH");
        var path = LineupPath(contest.Id);

        var problem = await SaveRefusedAsync(
            setup.Owner,
            path,
            Selection(
                [Player(john, null, "POINT_GUARD", "CAPTAIN", "WICKET_KEEPER"), Player(opponent)],
                [Player(Guid.CreateVersion7(), null, "GK")],
                [new { personId = coach, role = "HEAD_COACH" }, new { personId = coach, role = "KIT_MANAGER" }, new { personId = john, role = "HEAD_COACH" }]),
            HttpStatusCode.UnprocessableEntity,
            "LINEUP_INVALID");

        ErrorsOf(problem).ShouldBe(
        [
            ("starters[0].position", "LINEUP_POSITION_UNKNOWN"), ("starters[0].specialRoles", "LINEUP_SPECIAL_ROLE_UNKNOWN"),
            ("starters[1].personId", "LINEUP_PLAYER_NOT_ON_ROSTER"), ("bench[0].personId", "LINEUP_PLAYER_NOT_ON_ROSTER"),
            ("staff[1]", "LINEUP_STAFF_NOT_AT_TEAM"), ("staff[2]", "LINEUP_STAFF_NOT_AT_TEAM"),
        ]);
        VersionOf(await setup.Owner.ReadJsonAsync(path, Ct)).ShouldBe(0u);
        (await LineupAuditAsync()).Single().ErrorCode.ShouldBe("LINEUP_INVALID");

        // Off the roster since: the draft still shows them, and the next save can't keep them.
        var saved = await SavedAsync(setup.Owner, path, Selection([Player(john)]));
        await PostOkAsync(
            setup.Owner,
            $"{await RosterPathAsync(home)}/entries/{Items(saved, "starters")[0].GetProperty("rosterEntryId").GetGuid()}/remove",
            new { reason = "Injured for the season" });
        PeopleOf(await setup.Owner.ReadJsonAsync(path, Ct), "starters").ShouldBe([john]);
        ErrorsOf(await SaveRefusedAsync(
            setup.Owner, path, Selection([Player(john, "4")], version: VersionOf(saved)), HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID"))
            .ShouldBe([("starters[0].personId", "LINEUP_PLAYER_NOT_ON_ROSTER")]);
    }

    [Fact]
    public async Task Someone_twice_a_number_twice_and_a_missing_list_are_invalid()
    {
        var setup = await PublishedAsync(entrants: 2);
        var path = LineupPath((await ContestsAsync(setup.Tenant))[0].Id);
        var (john, brian) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        foreach (var (body, field) in new (object, string)[]
        {
            (Selection([Player(john)], [Player(john)]), "starters"),
            (Selection([Player(john, "7")], [Player(brian, "7")]), "starters"),
            (Selection([Player(john, "1234")]), "starters[0].shirtNumber"),
            (Selection(bench: [Player(john, "7a")]), "bench[0].shirtNumber"),
            (Selection([Player(john, null, null, "CAPTAIN", "CAPTAIN")]), "starters[0].specialRoles"),
            (Selection([new { shirtNumber = "7" }]), "starters[0].personId"),
            (Selection(staff: [new { personId = john, role = "HEAD_COACH" }, new { personId = john, role = "HEAD_COACH" }]), "staff"),
            (new { starters = Array.Empty<object>(), bench = Array.Empty<object>() }, "staff"),
        })
        {
            var problem = await SaveRefusedAsync(setup.Owner, path, body, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
            ErrorsOf(problem).Select(e => e.Item1).ShouldBe([field]);
        }
    }

    [Fact]
    public async Task Only_a_published_contest_still_to_be_played_takes_a_lineup()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var version = VersionOf(await SavedAsync(setup.Owner, LineupPath(contest), Selection()));

        foreach (var status in new[] { "POSTPONED", "LIVE", "INTERRUPTED", "SUSPENDED", "ENDED", "CLOSED", "ABANDONED", "CANCELLED" })
        {
            await PublishContestAsync(setup, contest, status);
            await SaveRefusedAsync(setup.Owner, LineupPath(contest), Selection(version: version), HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
            VersionOf(await setup.Owner.ReadJsonAsync(LineupPath(contest), Ct)).ShouldBe(version, status);
        }

        await PublishContestAsync(setup, contest, "DELAYED");
        await SavedAsync(setup.Owner, LineupPath(contest), Selection(version: version));

        // Only a draft is edited: T4b moves it on.
        foreach (var status in new[] { "SUBMITTED", "APPROVED", "LOCKED" })
        {
            await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync($"UPDATE operations.contest_lineups SET status = {status}, revision = 1, rules_version = 1", Ct));
            var moved = VersionOf(await setup.Owner.ReadJsonAsync(LineupPath(contest), Ct));
            await SaveRefusedAsync(setup.Owner, LineupPath(contest), Selection(version: moved), HttpStatusCode.Conflict, "LINEUP_STATUS_INVALID");
        }

        foreach (var side in new[] { "HOME", "referee" })
        {
            using var response = await setup.Owner.GetAsync(LineupPath(contest, side), Ct);
            response.StatusCode.ShouldBe(side == "HOME" ? HttpStatusCode.OK : HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task A_cancelled_edition_and_an_archived_competition_take_no_lineup()
    {
        var setup = await PublishedAsync(entrants: 2);
        var path = LineupPath((await ContestsAsync(setup.Tenant))[0].Id);
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await SaveRefusedAsync(setup.Owner, path, Selection(), HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await SaveRefusedAsync(setup.Owner, path, Selection(), HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
    }

    [Fact]
    public async Task A_side_still_to_be_decided_has_no_lineup_nor_has_a_draft_contest()
    {
        var setup = await SetUpAsync(entrants: 4, knockout: true);
        await PublishAsync(setup, new { order = setup.Registrations });
        await GenerateAsync(setup);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await SaveRefusedAsync(setup.Owner, LineupPath(contests[2].Id), Selection(), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        await SaveRefusedAsync(setup.Owner, LineupPath(contests[2].Id), Selection(), HttpStatusCode.Conflict, "LINEUP_TEAM_UNDECIDED");
        var final = await setup.Owner.ReadJsonAsync(LineupPath(contests[2].Id), Ct);
        (final.GetProperty("team").ValueKind, Text(final, "status")).ShouldBe((JsonValueKind.Null, null));
    }

    // D19, D25: a contest's scorer enters its lineups and no other's; a reader only reads; a team manager uses the team's door.
    [Fact]
    public async Task A_scorer_saves_the_lineups_of_their_own_contest_only()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        var (contest, other) = (contests[0].Id, contests[1].Id);
        using var patrick = await MemberAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, contest);
        using var ruth = await MemberAsync(setup, "ruth.akello@kmsa.example", IdentityRoles.Viewer, AssignmentScope.Tenant);
        using var esther = await MemberAsync(setup, "esther.nabirye@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);

        foreach (var side in new[] { "home", "away" })
        {
            var saved = await SavedAsync(patrick, LineupPath(contest, side), Selection());
            (await ruth.ReadJsonAsync(LineupPath(contest, side), Ct)).GetRawText().ShouldBe(saved.GetRawText());
            await SaveRefusedAsync(patrick, LineupPath(other, side), Selection(), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await SaveRefusedAsync(ruth, LineupPath(contest, side), Selection(version: VersionOf(saved)), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            using var elsewhere = await patrick.GetAsync(LineupPath(other, side), Ct);
            await elsewhere.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            using var team = await esther.GetAsync(LineupPath(contest, side), Ct);
            await team.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }
}
