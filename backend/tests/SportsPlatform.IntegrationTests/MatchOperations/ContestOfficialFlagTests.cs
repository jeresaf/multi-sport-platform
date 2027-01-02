using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Competitions;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Features.Contests.ListContests;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>What a later change does to assigned officials (S11-T3b2; D5): flagged on their list and the match board, never refused.</summary>
public sealed class ContestOfficialFlagTests(PostgresFixture fixture) : OfficialsTest(fixture)
{
    // PublishedAsync's first round is played on this day.
    private static readonly DateOnly _matchday = new(2027, 2, 6);

    [Fact]
    public async Task A_reschedule_onto_an_officials_other_contest_goes_through_and_flags_both()
    {
        var setup = await PublishedAsync(entrants: 2);
        var league = (await ContestsAsync(setup.Tenant))[0].Id;
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var tie = (await ContestsAsync(setup.Tenant)).First(c => c.EditionId == cup.Edition).Id;
        await ScheduleAsync(cup, tie, "2027-02-06", "19:00");
        await PostOkAsync(cup.Owner, PublishPath(cup), new { contestIds = new[] { tie } });
        using var policy = await setup.Owner.PutAsJsonAsync(
            "/api/admin/v1/fixture-policies",
            new { entrantConflict = "WARN", entrantGapMinutes = 0, venueConflict = "WARN", venueBufferMinutes = 0, version = 0 },
            Ct);
        policy.StatusCode.ShouldBe(HttpStatusCode.OK, await policy.Content.ReadAsStringAsync(Ct));
        using var cupManager = App.ClientFor(
            (await CreateMemberAsync(App.Services, setup.Tenant, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, cup.League))).UserId,
            setup.Tenant);
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", Referee);
        Flags(await AssignedAsync(setup.Owner, league, richard, Referee)).ShouldBeEmpty();
        await AssignedAsync(setup.Owner, tie, richard, Referee);
        await AssignedAsync(setup.Owner, tie, await OfficialAsync(setup.Tenant, "Winnie", "Nambooze", Assistant), Assistant);
        (await BoardAsync(setup.Owner)).Values.ShouldAllBe(f => f.Length == 0);

        await RescheduleAsync(cup, tie, new DateTimeOffset(2027, 2, 6, 14, 30, 0, TimeSpan.FromHours(3)));

        var (atLeague, atTie) = (await ListAsync(setup.Owner, league), await ListAsync(setup.Owner, tie));
        Flags(atLeague[0]).ShouldBe(["CONFLICT"]);
        Id(FlagOf(atLeague[0]).GetProperty("conflict").GetProperty("contest")).ShouldBe(tie);
        atTie.Select(o => string.Join(',', Flags(o))).ShouldBe(["CONFLICT", ""]);
        FlagOf(atTie[0]).EnumerateObject().Select(p => p.Name).ShouldBe(["code", "conflict", "team"]);
        Id(FlagOf(atTie[0]).GetProperty("conflict").GetProperty("contest")).ShouldBe(league);

        // The cup's manager may not read the league: they learn its time alone.
        var hidden = FlagOf((await ListAsync(cupManager, tie))[0]).GetProperty("conflict");
        hidden.GetProperty("contest").ValueKind.ShouldBe(JsonValueKind.Null);
        Text(hidden.GetProperty("schedule"), "localTime").ShouldBe("14:00");

        var board = await BoardAsync(setup.Owner);
        (board[league], board[tie]).ShouldBe(("CONFLICT", "CONFLICT"));
        board.Where(c => c.Key != league && c.Key != tie).ShouldAllBe(c => c.Value.Length == 0);
        (await BoardAsync(cupManager, cup.League))[tie].ShouldBe("CONFLICT");

        // Postponed, it takes nobody's time.
        await PostOkAsync(cup.Owner, $"{FixturesPath(cup)}/{tie}/postpone", new { reason = "The ground is flooded" });
        Flags((await ListAsync(setup.Owner, league))[0]).ShouldBeEmpty();
        Flags((await ListAsync(setup.Owner, tie))[0]).ShouldBeEmpty();
        (await BoardAsync(setup.Owner)).Values.ShouldAllBe(f => f.Length == 0);
    }

    // The board asks for every contest at once what the list asks for one: they must agree.
    [Fact]
    public async Task The_list_and_the_board_agree_on_what_a_clash_is()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (first, other) = (contests[0], contests[1].Id);
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", Referee);
        await AssignedAsync(setup.Owner, first.Id, richard, Referee);
        await PublishContestAsync(setup, other, "POSTPONED");
        var also = Id(await AssignedAsync(setup.Owner, other, richard, Referee));

        foreach (var (status, atFirst, atOther) in new[]
        {
            ("NOT_STARTED", "CONFLICT", "CONFLICT"), ("LIVE", "CONFLICT", "CONFLICT"), ("ENDED", "", ""), ("CLOSED", "", ""),
            ("CANCELLED", "", ""), ("ABANDONED", "", ""), ("DELAYED", "CONFLICT", "CONFLICT"),
        })
        {
            await PublishContestAsync(setup, other, status);
            await StartsAsync(first.StartsAt!.Value);
            await ShouldFlagAsync(atFirst, atOther, status);
        }

        await StartsAsync(first.PlannedEndAt!.Value);
        await ShouldFlagAsync("", "", "from the minute the first ends");
        await StartsAsync(first.PlannedEndAt.Value.AddMinutes(-1));
        await ShouldFlagAsync("CONFLICT", "CONFLICT", "a minute before it ends");
        await PostOkAsync(setup.Owner, RemovePath(other, also), new { reason = "Injured" });
        await ShouldFlagAsync("", "", "removed from the other");

        Task StartsAsync(DateTimeOffset start) => ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"UPDATE operations.contests SET starts_at = {start}, planned_end_at = {start.AddMinutes(105)} WHERE id = {other}", Ct));

        async Task ShouldFlagAsync(string atFirst, string atOther, string why)
        {
            var board = await BoardAsync(setup.Owner);
            (board[first.Id], board[other]).ShouldBe((atFirst, atOther), why);
            string.Join(',', Flags((await ListAsync(setup.Owner, first.Id))[0])).ShouldBe(atFirst, why);
            string.Join(',', Flags((await ListAsync(setup.Owner, other))[0])).ShouldBe(atOther, why);
        }
    }

    [Fact]
    public async Task A_licence_that_no_longer_covers_the_day_is_flagged_until_it_is_renewed()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var richard = await LicensedAsync(setup.Tenant, "Richard", "Ekwaro", _matchday.AddDays(4), Referee);
        await AssignedAsync(setup.Owner, contest, richard, Referee);
        await ShouldFlagAsync("");

        await RescheduleAsync(setup, contest, new DateTimeOffset(2027, 2, 10, 19, 0, 0, TimeSpan.FromHours(3)));
        await ShouldFlagAsync("");
        await RescheduleAsync(setup, contest, new DateTimeOffset(2027, 2, 11, 19, 0, 0, TimeSpan.FromHours(3)));
        await ShouldFlagAsync("LICENCE_EXPIRED");

        // The licence they have now decides; the day they were assigned with stays as it was.
        await LicenceAsync(Referee, new DateOnly(2028, 6, 30));
        await ShouldFlagAsync("");
        Text((await ListAsync(setup.Owner, contest))[0], "licenceValidUntil").ShouldBe("2027-02-10");
        await LicenceAsync(Referee, _matchday);
        await ShouldFlagAsync("LICENCE_EXPIRED");

        // Without the role any more, the day they were assigned with.
        await LicenceAsync(Assistant, new DateOnly(2028, 6, 30));
        await ShouldFlagAsync("LICENCE_EXPIRED");

        // Without a day, today (17 October 2026) counts.
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contest}/postpone", new { reason = "The ground is flooded" });
        await ShouldFlagAsync("");
        await LicenceAsync(Referee, new DateOnly(2026, 10, 16));
        await ShouldFlagAsync("LICENCE_EXPIRED");

        Task LicenceAsync(string role, DateOnly validUntil) => ChangeAsync(setup.Tenant, richard, person => person.UpdateOfficialProfile(
            person.OfficialProfiles.Single().Id, [new OfficialCapabilityDetails(Football, role, "Class 1", LicenceNumber, validUntil)]));

        async Task ShouldFlagAsync(string flags)
        {
            string.Join(',', Flags((await ListAsync(setup.Owner, contest))[0])).ShouldBe(flags);
            (await BoardAsync(setup.Owner))[contest].ShouldBe(flags);
        }
    }

    [Fact]
    public async Task A_tie_to_a_team_is_flagged_on_the_list_alone_and_nothing_once_removed_or_over()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var home = (await setup.Owner.ReadJsonAsync($"/api/admin/v1/contests/{contest}", Ct)).GetProperty("home").GetProperty("team");
        var denis = await LicensedAsync(setup.Tenant, "Denis", "Opoka", _matchday.AddDays(-1), Referee);
        var confirmed = await PostedAsync(new { personId = denis, role = Referee, reviewed = true });
        Flags(confirmed).ShouldBe(["LICENCE_EXPIRED"], "confirming doesn't hide it from others");

        await RosterRequests.SaveMembershipAsync(App.Services, setup.Tenant, Id(home), denis, Football, null, null);

        var flagged = (await ListAsync(setup.Owner, contest))[0];
        Flags(flagged).ShouldBe(["LICENCE_EXPIRED", "TEAM_INVOLVED"]);
        Text(Items(flagged, "flags")[1].GetProperty("team"), "name").ShouldBe(Text(home, "name"));
        (await BoardAsync(setup.Owner))[contest].ShouldBe("LICENCE_EXPIRED");

        foreach (var (status, flags) in new[] { ("LIVE", 2), ("ENDED", 0), ("CLOSED", 0), ("ABANDONED", 0), ("CANCELLED", 0) })
        {
            await PublishContestAsync(setup, contest, status);
            Flags((await ListAsync(setup.Owner, contest))[0]).Count.ShouldBe(flags, status);
            (await BoardAsync(setup.Owner))[contest].ShouldBe(flags > 0 ? "LICENCE_EXPIRED" : "", status);
        }

        await PublishContestAsync(setup, contest, "NOT_STARTED");
        Flags(await PostOkAsync(setup.Owner, RemovePath(contest, Id(confirmed)), new { reason = "Injured" })).ShouldBeEmpty();
        Flags((await ListAsync(setup.Owner, contest))[0]).ShouldBeEmpty();
        (await BoardAsync(setup.Owner))[contest].ShouldBeEmpty();

        async Task<JsonElement> PostedAsync(object body)
        {
            using var response = await setup.Owner.PostAsJsonAsync(OfficialsPath(contest), body, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }
    }

    [Fact]
    public async Task The_boards_queries_dont_grow_with_the_officials_on_the_page()
    {
        var setup = await PublishedAsync(entrants: 4);
        foreach (var (contest, index) in (await ContestsAsync(setup.Tenant)).Select((c, i) => (c.Id, i)))
        {
            await AssignedAsync(setup.Owner, contest, await OfficialAsync(setup.Tenant, $"Richard {(char)('A' + index)}", "Ekwaro", Referee), Referee);
        }

        var one = await QueriesAsync(limit: 1);
        var many = await QueriesAsync(limit: 100);

        (one.Items, many.Items).ShouldBe((1, 12));
        many.Queries.ShouldBe(one.Queries);

        async Task<(int Items, int Queries)> QueriesAsync(int limit)
        {
            var (page, queries) = await CountQueriesAsync(setup.Tenant, services => services.GetRequiredService<ListContestsHandler>()
                .HandleAsync(null, new ContestsQuery(new DateOnly(2027, 1, 1), null, null, null, null, limit, null), Ct));
            return (page.Value.Items.Count, queries);
        }
    }

    private static List<string?> Flags(JsonElement official) => [.. Items(official, "flags").Select(f => Text(f, "code"))];

    private static JsonElement FlagOf(JsonElement official) => Items(official, "flags").ShouldHaveSingleItem();

    /// <summary>Each contest's flags on the board, joined.</summary>
    private static async Task<Dictionary<Guid, string>> BoardAsync(HttpClient client, Guid? competition = null) =>
        Items(await client.ReadJsonAsync($"/api/admin/v1/{(competition is { } id ? $"competitions/{id}/" : "")}contests?from=2026-01-01&limit=100", Ct))
            .ToDictionary(Id, c => string.Join(',', c.GetProperty("officialFlags").EnumerateArray().Select(f => f.GetString())));
}
