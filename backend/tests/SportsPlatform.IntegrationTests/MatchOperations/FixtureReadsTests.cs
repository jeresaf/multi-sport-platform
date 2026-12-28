using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>fixture.read</c> (S10 D6, D16, D18, D19): the list with its pages, filters and flags, the rounds with their counts and
/// byes, one fixture with its <c>ETag</c>, IDs that don't belong together and who may read.
/// </summary>
public sealed class FixtureReadsTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private static readonly DateTimeOffset _kickOff = new(2027, 2, 6, 11, 0, 0, TimeSpan.Zero);
    private static readonly int[] _firstTwoRounds = [2, 1, 0, 4, 5, 3];

    [Fact]
    public async Task The_list_pages_through_the_rounds_in_order_without_a_gap_or_a_repeat()
    {
        var setup = await GeneratedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);

        var read = new List<JsonElement>();
        string? cursor = null;
        do
        {
            var page = await ReadAsync(setup, $"?limit=5{(cursor is null ? null : $"&cursor={cursor}")}");
            read.AddRange(Items(page));
            cursor = page.GetProperty("page").GetProperty("nextCursor").GetString();
            page.GetProperty("page").GetProperty("hasMore").GetBoolean().ShouldBe(cursor is not null);
            read.Count.ShouldBeLessThanOrEqualTo(12);
        }
        while (cursor is not null);

        read.Select(Id).ShouldBe(contests.Select(c => c.Id));
        var first = read[0];
        first.GetProperty("stage").GetProperty("position").GetInt32().ShouldBe(1);
        (first.GetProperty("round").GetProperty("number").GetInt32(), first.GetProperty("sequence").GetInt32()).ShouldBe((1, 1));
        (Text(first, "publication"), Text(first, "status"), Text(first, "source")).ShouldBe(("DRAFT", "NOT_STARTED", "GENERATED"));
        var home = contests[0].Participants[0].Side == ContestSide.Home
            ? contests[0].Participants[0]
            : contests[0].Participants[1];
        first.GetProperty("home").GetProperty("registrationId").GetGuid().ShouldBe(home.RegistrationId!.Value);
        var team = first.GetProperty("home").GetProperty("team");
        team.GetProperty("id").GetGuid().ShouldBe(home.TeamId!.Value);
        Text(team, "name").ShouldBe(TeamNames[setup.Teams.IndexOf(home.TeamId.Value)]);
        read.ShouldAllBe(f => !f.GetProperty("structureChanged").GetBoolean() && !f.GetProperty("entrantRemoved").GetBoolean());

        // Without a limit, a page of 50 holds them all.
        Items(await ReadAsync(setup)).Count.ShouldBe(12);
    }

    // Contests of two draws share a stage, round, start and sequence: only the ID tells them apart at a page's end.
    [Fact]
    public async Task Fixtures_in_the_same_place_page_without_a_gap_or_a_repeat()
    {
        var setup = await GeneratedAsync(entrants: 4);
        var kept = (await ContestsAsync(setup.Tenant)).Where(c => c.RoundNumber <= 2).ToList();
        foreach (var contest in kept)
        {
            await PublishContestAsync(setup, contest.Id, "CANCELLED");
        }

        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        await PublishAsync(setup);
        await GenerateAsync(setup);
        await ExecuteAsync(setup.Tenant, context => context.Set<Contest>().ExecuteUpdateAsync(
            set => set.SetProperty(c => c.StartsAt, _kickOff).SetProperty(c => c.PlannedEndAt, _kickOff)
                .SetProperty(c => c.TimeZone, "Africa/Kampala").SetProperty(c => c.LocalDate, new DateOnly(2027, 2, 6)),
            Ct));
        var expected = (await ContestsAsync(setup.Tenant))
            .Where(c => c.Participants.Any(p => p.TeamId == setup.Teams[0]))
            .OrderBy(c => c.RoundNumber).ThenBy(c => c.Sequence).ThenBy(c => c.Id)
            .Select(c => c.Id)
            .ToList();
        expected.Count.ShouldBe(8);

        // One at a time and filtered, so every place is a page's end.
        var read = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await ReadAsync(setup, $"?limit=1&teamId={setup.Teams[0]}{(cursor is null ? null : $"&cursor={cursor}")}");
            read.AddRange(Items(page).Select(Id));
            cursor = page.GetProperty("page").GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && read.Count <= expected.Count);

        read.ShouldBe(expected);
    }

    [Fact]
    public async Task The_list_filters_by_stage_round_publication_status_and_team()
    {
        var setup = await GeneratedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        await PublishContestAsync(setup, contests[0].Id, "CANCELLED");
        await PublishContestAsync(setup, contests[1].Id, "NOT_STARTED");

        (await IdsAsync($"?stageId={contests[0].StageId}")).Count.ShouldBe(12);
        (await IdsAsync($"?stageId={Guid.CreateVersion7()}")).ShouldBeEmpty();
        (await IdsAsync($"?roundId={contests[2].RoundId}")).ShouldBe(contests.Where(c => c.RoundId == contests[2].RoundId).Select(c => c.Id));
        (await IdsAsync("?publication=PUBLISHED")).ShouldBe([contests[0].Id, contests[1].Id]);
        (await IdsAsync("?publication=PUBLISHED&status=CANCELLED")).ShouldBe([contests[0].Id]);
        (await IdsAsync("?status=NOT_STARTED")).Count.ShouldBe(11);

        // Three home and three away.
        (await IdsAsync($"?teamId={setup.Teams[0]}")).ShouldBe(
            contests.Where(c => c.Participants.Any(p => p.TeamId == setup.Teams[0])).Select(c => c.Id));
        (await IdsAsync($"?teamId={setup.Teams[0]}")).Count.ShouldBe(6);

        async Task<List<Guid>> IdsAsync(string query) => [.. Items(await ReadAsync(setup, query)).Select(Id)];
    }

    // D19: round order, then time, then sequence; a round's undated fixtures come last.
    [Fact]
    public async Task A_round_lists_by_start_with_undated_fixtures_last_and_filters_by_day()
    {
        var setup = await GeneratedAsync(entrants: 6);
        var contests = await ContestsAsync(setup.Tenant);
        await ScheduleAsync(setup, contests[2].Id, "2027-02-06", "14:00");
        await ScheduleAsync(setup, contests[1].Id, "2027-02-07", "10:00");
        await ScheduleAsync(setup, contests[4].Id, "2027-02-13", "16:30");
        await ScheduleAsync(setup, contests[5].Id, "2027-02-13", "16:30");
        Guid[] expected = [.. _firstTwoRounds.Concat(Enumerable.Range(6, 24)).Select(i => contests[i].Id)];

        // One at a time, so a page ends at a dated, a last dated and an undated fixture.
        var read = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await ReadAsync(setup, $"?limit=1{(cursor is null ? null : $"&cursor={cursor}")}");
            read.AddRange(Items(page).Select(Id));
            cursor = page.GetProperty("page").GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && read.Count <= expected.Length);

        read.ShouldBe(expected);
        (await IdsAsync("?from=2027-02-07&to=2027-02-13")).ShouldBe([contests[1].Id, contests[4].Id, contests[5].Id]);
        (await IdsAsync("?to=2027-02-06")).ShouldBe([contests[2].Id]);
        (await IdsAsync("?from=2027-02-14")).ShouldBeEmpty();

        async Task<List<Guid>> IdsAsync(string query) => [.. Items(await ReadAsync(setup, query)).Select(Id)];
    }

    [Fact]
    public async Task The_rounds_count_undated_fixtures_and_give_the_days_of_those_still_on()
    {
        var setup = await GeneratedAsync(entrants: 6);
        var contests = await ContestsAsync(setup.Tenant);
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00");
        await ScheduleAsync(setup, contests[1].Id, "2027-02-07", "14:00");
        // Published on 6 February, then called off: the second round has no day left.
        await PublishContestAsync(setup, contests[3].Id, "POSTPONED");
        await PublishContestAsync(setup, contests[4].Id, "CANCELLED");

        var rounds = Items(await ReadAsync(setup, "/rounds"));

        rounds.Take(3).Select(r => (r.GetProperty("undated").GetInt32(), Text(r, "firstDay"), Text(r, "lastDay")))
            .ShouldBe([(1, "2027-02-06", "2027-02-07"), (1, null, null), (3, null, null)]);
    }

    // S11 D17: one that has started is still published; one abandoned has its own count and keeps the day it was played on.
    [Fact]
    public async Task The_rounds_count_each_fixture_once_whatever_its_status()
    {
        var setup = await GeneratedAsync(entrants: 6);
        var contests = await ContestsAsync(setup.Tenant);
        string[] statuses = ["LIVE", "ABANDONED", "CLOSED", "ABANDONED", "POSTPONED", "CANCELLED"];
        foreach (var (contest, status) in contests.Zip(statuses))
        {
            await PublishContestAsync(setup, contest.Id, status);
        }

        Items(await ReadAsync(setup, "/rounds")).Take(3)
            .Select(r => (Count(r, "drafts"), Count(r, "published"), Count(r, "postponed"), Count(r, "cancelled"), Count(r, "abandoned"), Text(r, "firstDay")))
            .ShouldBe([(0, 2, 0, 0, 1, "2027-02-06"), (0, 0, 1, 1, 1, "2027-02-06"), (3, 0, 0, 0, 0, null)]);

        static int Count(JsonElement round, string name) => round.GetProperty(name).GetInt32();
    }

    [Fact]
    public async Task Teams_are_named_as_on_the_fixture_s_day_and_as_today_without_one()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        await PostOkAsync(setup.Owner, TeamRequests.TeamRenamePath(setup.Teams[0]), new { name = "Ntinda Swallows FC", effectiveOn = "2026-01-10" });
        await ScheduleAsync(setup, contests[0].Id, "2025-12-06", "14:00");

        (await NamesAsync()).ShouldBe([(TeamNames[0], TeamNames[1]), ("Ntinda Swallows FC", TeamNames[1])]);
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00");
        (await NamesAsync()).ShouldBe([("Ntinda Swallows FC", TeamNames[1]), ("Ntinda Swallows FC", TeamNames[1])]);

        // The first team, then the other, whichever is at home.
        async Task<List<(string?, string?)>> NamesAsync() =>
        [
            .. Items(await ReadAsync(setup)).Select(f =>
            {
                var sides = new[] { f.GetProperty("home").GetProperty("team"), f.GetProperty("away").GetProperty("team") }
                    .ToDictionary(Id, team => Text(team, "name"));
                return (sides[setup.Teams[0]], sides[setup.Teams[1]]);
            }),
        ];
    }

    [Theory]
    [InlineData("stageId=first")]
    [InlineData("roundId=1")]
    [InlineData("teamId=swifts")]
    [InlineData("publication=draft")]
    [InlineData("status=HALF_TIME")]
    [InlineData("from=06-02-2027")]
    [InlineData("to=2027-02-30")]
    [InlineData("from=2027-02-07&to=2027-02-06")]
    [InlineData("limit=0")]
    [InlineData("limit=101")]
    [InlineData("cursor=next")]
    public async Task A_bad_query_value_is_refused(string query)
    {
        var setup = await SetUpAsync(entrants: 0);

        await RefusedAsync(setup, $"?{query}", HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
    }

    // D16 (Q87): a removed entrant's fixtures stay, flagged on the side and the fixture.
    [Fact]
    public async Task A_removed_entrant_s_fixtures_are_flagged()
    {
        var setup = await GeneratedAsync(entrants: 4);
        await DecideAsync(setup.Owner, setup.League, setup.Edition, setup.Registrations[0], "disqualify", "Fielded an unregistered player");

        var items = Items(await ReadAsync(setup));

        var flagged = items.Where(f => f.GetProperty("entrantRemoved").GetBoolean()).ToList();
        flagged.Count.ShouldBe(6);
        foreach (var item in items)
        {
            foreach (var side in new[] { item.GetProperty("home"), item.GetProperty("away") })
            {
                side.GetProperty("removed").GetBoolean().ShouldBe(side.GetProperty("registrationId").GetGuid() == setup.Registrations[0]);
                Text(side.GetProperty("team"), "name").ShouldNotBeNullOrEmpty();
            }
        }
    }

    [Fact]
    public async Task Fixtures_and_rounds_of_an_earlier_draw_are_flagged_as_the_structure_changed()
    {
        var setup = await GeneratedAsync(entrants: 4);
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });

        // No structure is published now, so every fixture's is gone.
        Items(await ReadAsync(setup)).ShouldAllBe(f => f.GetProperty("structureChanged").GetBoolean());
        var reopened = await ReadAsync(setup, "/rounds");
        reopened.GetProperty("structurePublished").GetBoolean().ShouldBeFalse();
        Items(reopened).Count.ShouldBe(6);
        Items(reopened).ShouldAllBe(r => r.GetProperty("structureChanged").GetBoolean() && r.GetProperty("drafts").GetInt32() == 2);

        await PublishAsync(setup);
        var redrawn = await ReadAsync(setup, "/rounds");
        redrawn.GetProperty("structurePublished").GetBoolean().ShouldBeTrue();
        Items(redrawn).Select(r => (r.GetProperty("round").GetProperty("number").GetInt32(), r.GetProperty("structureChanged").GetBoolean(), r.GetProperty("drafts").GetInt32()))
            .ShouldBe(Enumerable.Range(1, 6).SelectMany(round => new[] { (round, false, 0), (round, true, 2) }));

        await GenerateAsync(setup);
        Items(await ReadAsync(setup)).ShouldAllBe(f => !f.GetProperty("structureChanged").GetBoolean());
        Items(await ReadAsync(setup, "/rounds")).Count.ShouldBe(6);
    }

    // D6: a bye makes no contest, so the round shows it from the structure.
    [Fact]
    public async Task The_rounds_count_their_fixtures_and_name_their_byes()
    {
        var setup = await SetUpAsync(entrants: 5, knockout: true);
        var r = setup.Registrations;
        await PublishAsync(setup, new { order = new Guid?[] { r[0], null, r[1], null, r[2], null, r[3], r[4] } });
        await GenerateAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PublishContestAsync(setup, contests[1].Id, "POSTPONED");
        await PublishContestAsync(setup, contests[2].Id, "CANCELLED");
        await PublishContestAsync(setup, contests[3].Id, "NOT_STARTED");
        await DecideAsync(setup.Owner, setup.League, setup.Edition, r[1], "withdraw", null);

        var rounds = Items(await ReadAsync(setup, "/rounds"));

        rounds.Select(round => (Text(round.GetProperty("round"), "code"), Count(round, "drafts"), Count(round, "published"), Count(round, "postponed"), Count(round, "cancelled")))
            .ShouldBe([("QUARTER_FINALS", 1, 0, 0, 0), ("SEMI_FINALS", 0, 0, 1, 1), ("FINAL", 0, 1, 0, 0)]);
        var byes = Items(rounds[0], "byes");
        byes.Select(bye => (Text(bye, "pairingCode"), bye.GetProperty("registrationId").GetGuid(), Text(bye.GetProperty("team"), "name"), bye.GetProperty("removed").GetBoolean()))
            .ShouldBe(
            [
                ("QUARTER_FINALS_1", r[0], TeamNames[0], false),
                ("QUARTER_FINALS_2", r[1], TeamNames[1], true),
                ("QUARTER_FINALS_3", r[2], TeamNames[2], false),
            ]);
        rounds.Skip(1).ShouldAllBe(round => Items(round, "byes").Count == 0);

        // The list names a slot by its pairing.
        var final = Items(await ReadAsync(setup))[^1].GetProperty("home");
        (Text(final, "kind"), Text(final, "sourcePairingCode"), final.GetProperty("team").ValueKind)
            .ShouldBe(("WINNER_OF", "SEMI_FINALS_1", JsonValueKind.Null));

        static int Count(JsonElement round, string name) => round.GetProperty(name).GetInt32();
    }

    [Fact]
    public async Task One_fixture_reads_as_in_the_list_with_its_version_as_the_ETag()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var listed = Items(await ReadAsync(setup))[0];

        using var response = await setup.Owner.GetAsync($"{FixturesPath(setup)}/{Id(listed)}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var read = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
        AsListed(read).ShouldBe(listed.GetRawText());
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{read.GetProperty("version").GetUInt32()}\"");
    }

    [Fact]
    public async Task IDs_that_don_t_belong_together_and_another_tenant_s_are_not_found()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var otherLeague = await LeagueAsync(setup.Owner, "Metro Women's League");
        var otherEdition = IdOf(await CreateEditionAsync(setup.Owner, otherLeague, Edition2027()));
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        foreach (var path in new[] { "", "/rounds", $"/{contest}" })
        {
            await RefusedAsync(setup with { League = otherLeague }, path, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
            await RefusedAsync(setup with { Edition = Guid.CreateVersion7() }, path, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
            await RefusedAsync(setup with { Owner = stranger }, path, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        }

        await RefusedAsync(setup, $"/{Guid.CreateVersion7()}", HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(setup with { League = otherLeague, Edition = otherEdition }, $"/{contest}", HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
    }

    // D18: every role that reads editions reads fixtures, at its scope; a team manager reads through the team's door (TeamFixtureTests).
    [Fact]
    public async Task A_viewer_and_the_competition_s_scorer_read_and_a_team_manager_and_another_competition_s_scorer_don_t()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var otherLeague = await LeagueAsync(setup.Owner, "Metro Women's League");
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);
        using var scorer = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Competition, setup.League);
        using var elsewhere = await ScopedAsync("grace.atim@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Competition, otherLeague);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);

        foreach (var path in new[] { "", "/rounds", $"/{(await ContestsAsync(setup.Tenant))[0].Id}" })
        {
            await ReadAsync(setup with { Owner = viewer }, path);
            await ReadAsync(setup with { Owner = scorer }, path);
            await RefusedAsync(setup with { Owner = elsewhere }, path, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await RefusedAsync(setup with { Owner = teamManager }, path, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    private static async Task RefusedAsync(Setup setup, string path, HttpStatusCode status, string code)
    {
        using var response = await setup.Owner.GetAsync(FixturesPath(setup) + path, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }
}
