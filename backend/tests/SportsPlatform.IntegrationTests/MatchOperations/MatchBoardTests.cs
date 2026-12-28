using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.ListContests;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>The match board (S11-T2b2; D2): <c>GET /contests</c> and <c>GET /competitions/{competitionId}/contests</c>.</summary>
public sealed class MatchBoardTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _board = "/api/admin/v1/contests";
    private const string _all = "?from=2027-01-01";

    // An allow-list: a new field must be added here on purpose.
    private static readonly string[] _fields =
    [
        "id", "competition", "edition", "stageCode", "roundCode", "home", "away", "localDate", "timeZone", "schedule", "venue", "status",
        "startingSoon", "late", "rescheduled", "previousStartsAt", "publicNote",
    ];

    // Spec T2: a competition manager gets only their competition's contests, and nobody a draft.
    [Fact]
    public async Task A_competition_manager_reads_their_own_competitions_board_alone_and_no_one_a_draft()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        var league = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, league);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { league[0].Id } });
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var cupContest = (await ContestsAsync(setup.Tenant)).First(c => c.EditionId == cup.Edition);
        await ScheduleAsync(cup, cupContest.Id, "2027-02-20", "14:00");
        await PostOkAsync(setup.Owner, PublishPath(cup), new { contestIds = new[] { cupContest.Id } });
        using var manager = await ScopedAsync(setup, "moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var scorer = await ScopedAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, league[0].Id);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        Ids(await manager.ReadJsonAsync(BoardOf(setup.League) + _all, Ct)).ShouldBe([league[0].Id]);
        await RefusedAsync(manager, _board, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(manager, BoardOf(cup.League), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(scorer, _board, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(scorer, BoardOf(setup.League), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        foreach (var reader in new[] { setup.Owner, viewer })
        {
            Ids(await reader.ReadJsonAsync(_board + _all, Ct)).ShouldBe([league[0].Id, cupContest.Id]);
            Ids(await reader.ReadJsonAsync(BoardOf(cup.League) + _all, Ct)).ShouldBe([cupContest.Id]);
        }

        Ids(await stranger.ReadJsonAsync(_board + _all, Ct)).ShouldBeEmpty();
        await RefusedAsync(stranger, BoardOf(setup.League), HttpStatusCode.NotFound, "FIXTURE_COMPETITION_NOT_FOUND");
        await RefusedAsync(setup.Owner, BoardOf(Guid.CreateVersion7()), HttpStatusCode.NotFound, "FIXTURE_COMPETITION_NOT_FOUND");

        // Owner, T2b plan: an archived competition's contests stay.
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        Ids(await setup.Owner.ReadJsonAsync(_board + _all, Ct)).ShouldBe([league[0].Id, cupContest.Id]);
        Ids(await setup.Owner.ReadJsonAsync(BoardOf(setup.League) + _all, Ct)).ShouldBe([league[0].Id]);
    }

    [Fact]
    public async Task Without_days_it_is_the_tenants_today_and_with_one_the_other_end_is_open()
    {
        var setup = await PublishedAsync(entrants: 4);
        var all = await OrderAsync(setup);

        // 22:30 UTC on the 12th is already the 13th in Kampala.
        App.Clock.SetUtcNow(At("2027-02-12T22:30Z"));
        var today = await ReadBoardAsync(setup);
        (Text(today, "from"), Text(today, "to")).ShouldBe(("2027-02-13", "2027-02-13"));
        Ids(today).ShouldBe(all[2..4]);

        // The next page, asked for after midnight with the days the first one covered, is still the 13th's.
        var first = await ReadBoardAsync(setup, "?limit=1");
        App.Clock.SetUtcNow(At("2027-02-13T21:30Z"));
        Ids(await ReadBoardAsync(setup)).ShouldBeEmpty();
        Ids(await ReadBoardAsync(
            setup, $"?from={Text(first, "from")}&to={Text(first, "to")}&cursor={Text(first.GetProperty("page"), "nextCursor")}")).ShouldBe([all[3]]);

        var from = await ReadBoardAsync(setup, "?from=2027-02-20");
        (Text(from, "from"), Text(from, "to")).ShouldBe(("2027-02-20", null));
        Ids(from).ShouldBe(all[4..]);
        Ids(await ReadBoardAsync(setup, "?to=2027-02-13")).ShouldBe(all[..4]);
        Ids(await ReadBoardAsync(setup, "?from=2027-02-13&to=2027-02-20")).ShouldBe(all[2..6]);
    }

    [Fact]
    public async Task It_filters_by_status_venue_and_team_and_pages_in_order()
    {
        var setup = await PublishedAsync(entrants: 4);
        var all = await OrderAsync(setup);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        var contests = await ContestsAsync(setup.Tenant);
        var ofTheTeam = all.Where(id => contests.Single(c => c.Id == id).Participants.Any(p => p.TeamId == setup.Teams[0])).ToList();
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{all[0]}/reschedule", new { date = "2027-02-06", time = "14:00", venueId = ground, reason = "A ground is free" });
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{all[1]}/cancel", new { reason = "Both clubs agreed" });

        foreach (var (query, shown) in new (string, List<Guid>)[]
                 {
                     ("&status=CANCELLED", [all[1]]), ("&status=LIVE", []), ($"&venueId={ground}", [all[0]]), ($"&venueId={Guid.CreateVersion7()}", []),
                     ($"&teamId={setup.Teams[0]}", ofTheTeam), ($"&teamId={Guid.CreateVersion7()}", []), ($"&status=CANCELLED&venueId={ground}", []),
                 })
        {
            Ids(await ReadBoardAsync(setup, _all + query)).ShouldBe(shown, query);
            Ids(await setup.Owner.ReadJsonAsync(BoardOf(setup.League) + _all + query, Ct)).ShouldBe(shown, query);
        }

        List<Guid> paged = [];
        string? cursor = null;
        do
        {
            var page = await setup.Owner.ReadJsonAsync($"{BoardOf(setup.League)}{_all}&limit=5{(cursor is null ? null : $"&cursor={cursor}")}", Ct);
            Items(page).Count.ShouldBeLessThanOrEqualTo(5);
            paged.AddRange(Ids(page));
            cursor = Text(page.GetProperty("page"), "nextCursor");
            page.GetProperty("page").GetProperty("hasMore").GetBoolean().ShouldBe(cursor is not null);
        }
        while (cursor is not null);
        paged.ShouldBe(all);
    }

    [Fact]
    public async Task A_bad_value_is_refused_by_its_parameter()
    {
        var setup = await SetUpAsync(entrants: 0);

        foreach (var query in new[]
                 {
                     "from=soon", "to=2027-02-30", "from=2027-02-07&to=2027-02-06", "status=PLAYED", "venueId=here", "teamId=us", "limit=0", "limit=101",
                     "cursor=next",
                 })
        {
            foreach (var board in new[] { _board, BoardOf(setup.League) })
            {
                using var response = await setup.Owner.GetAsync($"{board}?{query}", Ct);
                await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
            }
        }
    }

    [Fact]
    public async Task A_contest_shows_where_it_stands_without_the_reason_of_a_change()
    {
        const string reason = "The ground is flooded";
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];

        App.Clock.SetUtcNow(At("2027-02-06T10:30Z"));
        (await TimingAsync()).ShouldBe((true, false));
        App.Clock.SetUtcNow(At("2027-02-06T11:15Z"));
        (await TimingAsync()).ShouldBe((false, false));
        App.Clock.SetUtcNow(At("2027-02-06T11:15:01Z"));
        (await TimingAsync()).ShouldBe((false, true));

        var item = Items(await ReadBoardAsync(setup)).ShouldHaveSingleItem();
        var own = await setup.Owner.ReadJsonAsync($"{_board}/{contest.Id}", Ct);
        item.EnumerateObject().Select(p => p.Name).ShouldBe(_fields);
        foreach (var same in new[] { "id", "competition", "edition", "schedule", "venue", "status", "late" })
        {
            item.GetProperty(same).GetRawText().ShouldBe(own.GetProperty(same).GetRawText(), same);
        }

        // A postponed one stays on the day it had.
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contest.Id}/postpone", new { reason, publicNote = "New date soon" });
        var board = await ReadBoardAsync(setup);
        board.GetRawText().ShouldNotContain(reason);
        var postponed = Items(board).ShouldHaveSingleItem();
        (Text(postponed, "status"), Text(postponed, "localDate"), postponed.GetProperty("schedule").ValueKind, Text(postponed, "publicNote"))
            .ShouldBe(("POSTPONED", "2027-02-06", JsonValueKind.Null, "New date soon"));
        postponed.GetProperty("previousStartsAt").GetDateTimeOffset().ShouldBe(At("2027-02-06T11:00Z"));

        async Task<(bool Soon, bool Late)> TimingAsync()
        {
            var shown = Items(await ReadBoardAsync(setup)).ShouldHaveSingleItem();
            return (shown.GetProperty("startingSoon").GetBoolean(), shown.GetProperty("late").GetBoolean());
        }
    }

    // D2: a page of many contests takes no more queries than a page of one.
    [Fact]
    public async Task The_number_of_queries_doesnt_grow_with_the_page()
    {
        // Two competitions and two venues, one of them the first contest's.
        var setup = await PublishedAsync(entrants: 4);
        var all = await OrderAsync(setup);
        foreach (var (contest, name) in new[] { (all[0], "Bukoto Community Stadium"), (all[1], "Kiwatule Meadow Ground") })
        {
            var ground = await GroundAsync(setup, name);
            await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contest}/reschedule", new { date = "2027-02-06", time = "14:00", venueId = ground, reason = "A ground is free" });
        }

        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var cupContest = (await ContestsAsync(setup.Tenant)).First(c => c.EditionId == cup.Edition).Id;
        await ScheduleAsync(cup, cupContest, "2027-03-27", "14:00");
        await PostOkAsync(setup.Owner, PublishPath(cup), new { contestIds = new[] { cupContest } });

        var one = await QueriesAsync(limit: 1);
        var many = await QueriesAsync(limit: 100);

        (one.Items, many.Items).ShouldBe((1, 13));
        one.Queries.ShouldBeGreaterThan(0);
        many.Queries.ShouldBe(one.Queries);

        async Task<(int Items, int Queries)> QueriesAsync(int limit)
        {
            using var request = new Activity("match-board-queries").SetIdFormat(ActivityIdFormat.W3C);
            var queries = 0;
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Npgsql",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = started => queries += started.TraceId == request.TraceId ? 1 : 0,
            };
            ActivitySource.AddActivityListener(listener);
            request.Start();
            await using var scope = App.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
            var page = await scope.ServiceProvider.GetRequiredService<ListContestsHandler>()
                .HandleAsync(null, new ContestsQuery(new DateOnly(2027, 1, 1), null, null, null, null, limit, null), Ct);
            return (page.Value.Items.Count, queries);
        }
    }

    private static string BoardOf(Guid competition) => $"/api/admin/v1/competitions/{competition}/contests";

    private static Task<JsonElement> ReadBoardAsync(Setup setup, string query = "") => setup.Owner.ReadJsonAsync(_board + query, Ct);

    private static List<Guid> Ids(JsonElement answer) => [.. Items(answer).Select(Id)];

    private static DateTimeOffset At(string instant) => DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture);

    /// <summary>The contests in the board's order: day, start, ID as PostgreSQL orders it.</summary>
    private async Task<List<Guid>> OrderAsync(Setup setup)
    {
        List<Guid> ids = [];
        await ExecuteAsync(setup.Tenant, async context => ids = await context.Set<Contest>().AsNoTracking()
            .OrderBy(c => c.LocalDate).ThenBy(c => c.StartsAt).ThenBy(c => c.Id).Select(c => c.Id).ToListAsync(Ct));
        ids.Count.ShouldBe(12);
        return ids;
    }

    private async Task<HttpClient> ScopedAsync(Setup setup, string email, string role, AssignmentScope scope, Guid id) =>
        App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);

    private static async Task RefusedAsync(HttpClient client, string path, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(path, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }
}
