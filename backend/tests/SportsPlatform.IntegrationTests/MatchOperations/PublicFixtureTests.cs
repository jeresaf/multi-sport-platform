using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>GET /api/public/v1/fixtures</c> (S10-T5b; D21, D22): published fixtures only, by day with the nearest days or by
/// edition and team in pages, what a move shows, <c>PUBLIC</c> fields only, and nothing for another tenant's host.
/// </summary>
public sealed class PublicFixtureTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _fixtures = "/api/public/v1/fixtures";
    private const string _host = "kmsa.localhost";
    private const string _reason = "The groundsman is unwell";

    // Allow-lists: a new field must be added here on purpose.
    private static readonly string[] _fields =
    [
        "id", "competition", "edition", "stageCode", "roundCode", "home", "away", "localDate", "startsAt", "timeZone", "venue", "status",
        "startingSoon", "rescheduled", "previousStartsAt", "publicNote",
    ];

    private static readonly string[] _competitionFields = ["id", "name", "shortName", "slug", "variant"];
    private static readonly string[] _editionFields = ["id", "label", "slug"];
    private static readonly string[] _sideFields = ["kind", "team", "sourcePairingCode"];
    private static readonly string[] _teamFields = ["id", "name", "shortName", "slug", "badge"];
    private static readonly string[] _venueFields = ["id", "name", "slug", "city"];

    [Fact]
    public async Task A_day_shows_its_published_fixtures_with_public_fields_only()
    {
        var setup = await PublicAsync(await PublishedAsync(entrants: 2));
        var (first, second) = await PairAsync(setup);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        await MoveAsync(setup, first.Id, "reschedule", new { date = "2027-02-06", time = "15:00", venueId = ground, reason = _reason, publicNote = "One hour later" });

        var answer = await GetAsync("?date=2027-02-06");

        answer.Status.ShouldBe(StatusCodes.Status200OK, answer.Body);
        answer.Headers.CacheControl.ToString().ShouldBe("public, max-age=60");
        DayOf(answer.Json).ShouldBe(("2027-02-06", null, "2027-02-13"));
        var shown = Items(answer.Json).ShouldHaveSingleItem();
        FieldsOf(shown).ShouldBe(_fields);
        FieldsOf(shown.GetProperty("competition")).ShouldBe(_competitionFields);
        FieldsOf(shown.GetProperty("edition")).ShouldBe(_editionFields);
        FieldsOf(shown.GetProperty("home")).ShouldBe(_sideFields);
        FieldsOf(shown.GetProperty("home").GetProperty("team")).ShouldBe(_teamFields);
        FieldsOf(shown.GetProperty("venue")).ShouldBe(_venueFields);
        answer.Body.ShouldNotContain(_reason);

        (Id(shown), Id(shown.GetProperty("competition")), Text(shown.GetProperty("competition"), "variant"), Id(shown.GetProperty("edition")))
            .ShouldBe((first.Id, setup.League, Football, setup.Edition));
        (Text(shown, "stageCode"), Text(shown, "roundCode"), Text(shown, "timeZone"), Text(shown, "status"), Text(shown, "localDate"))
            .ShouldBe((first.StageCode, first.RoundCode, "Africa/Kampala", "NOT_STARTED", "2027-02-06"));
        (Id(shown.GetProperty("venue")), Text(shown.GetProperty("venue"), "city")).ShouldBe((ground, "Kampala"));
        new Guid?[] { TeamOf(shown, "home"), TeamOf(shown, "away") }.ShouldBe(first.Participants.OrderBy(p => p.Side).Select(p => p.TeamId));
        Moved(shown).ShouldBe((At("2027-02-06T12:00Z"), true, At("2027-02-06T11:00Z"), "One hour later"));

        Ids((await GetAsync("?date=2027-02-13")).Json).ShouldBe([second.Id]);
        (await App.Server.GetAsync($"{_fixtures}?date=2027-02-06", _host, headers: ("If-None-Match", answer.Headers.ETag.ToString()))).Status
            .ShouldBe(StatusCodes.Status304NotModified);
    }

    // Spec T5: never in a public answer, nor among the nearest days or a page's items.
    [Fact]
    public async Task Drafts_archived_competitions_and_another_tenants_fixtures_are_not_public()
    {
        var setup = await PublicAsync(await GeneratedAsync(entrants: 2));
        await StartAsync(setup);
        var (first, second) = await PairAsync(setup);
        await ScheduleAsync(setup, first.Id, "2027-02-10", "14:00");
        await ScheduleAsync(setup, second.Id, "2027-02-08", "14:00");
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { first.Id } });
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        foreach (var (contest, day) in (await ContestsAsync(setup.Tenant)).Where(c => c.EditionId == cup.Edition).Zip(["2027-02-09", "2027-02-11"]))
        {
            await ScheduleAsync(cup, contest.Id, day, "14:00");
        }

        await PostOkAsync(setup.Owner, PublishPath(cup), new { });
        DayOf((await GetAsync("?date=2027-02-10")).Json).ShouldBe(("2027-02-10", "2027-02-09", "2027-02-11"));

        await MoveCompetitionAsync(setup.Owner, cup.League, "ARCHIVED", "Merged into the league");
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await TenantTestData.EnablePublicSiteAsync(App.Services, elssc, Ct);

        DayOf((await GetAsync("?date=2027-02-10")).Json).ShouldBe(("2027-02-10", null, null));
        foreach (var (query, shown) in new (string, Guid[])[]
                 {
                     ("?date=2027-02-08", []), ("?date=2027-02-09", []), ("?date=2027-02-10", [first.Id]), ($"?editionId={setup.Edition}", [first.Id]),
                     ($"?editionId={cup.Edition}", []), ($"?teamId={setup.Teams[0]}", [first.Id]), ($"?editionId={Guid.CreateVersion7()}", []),
                     ($"?teamId={Guid.CreateVersion7()}", []),
                 })
        {
            Ids((await GetAsync(query)).Json).ToArray().ShouldBe(shown, query);
            Ids((await App.Server.GetAsync(_fixtures + query, "elssc.localhost")).Json).ShouldBeEmpty(query);
        }
    }

    // S11 D23: derived from the tenant's own setting, both ends of the window included but for the start itself.
    [Fact]
    public async Task A_fixture_starts_soon_within_the_tenant_s_window()
    {
        var setup = await PublicAsync(await PublishedAsync(entrants: 2));
        var (_, second) = await PairAsync(setup);
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await TenantTestData.SetStartingSoonMinutesAsync(App.Services, elssc, 180, Ct);

        // It starts at 14:00 in Kampala.
        (await SoonAsync("2027-02-06T10:29:59Z")).ShouldBe([false, false]);
        (await SoonAsync("2027-02-06T10:30Z")).ShouldBe([true, false]);
        (await SoonAsync("2027-02-06T10:59:59Z")).ShouldBe([true, false]);
        (await SoonAsync("2027-02-06T11:00Z")).ShouldBe([false, false]);

        await TenantTestData.SetStartingSoonMinutesAsync(App.Services, setup.Tenant, 60, Ct);
        (await SoonAsync("2027-02-13T10:00Z")).ShouldBe([false, true]);
        Items((await GetAsync("?date=2027-02-13")).Json).ShouldHaveSingleItem().GetProperty("startingSoon").GetBoolean().ShouldBeTrue();

        // Only one that hasn't started: a delayed one says so instead.
        foreach (var status in new[] { "DELAYED", "LIVE", "CANCELLED", "NOT_STARTED" })
        {
            await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
                $"UPDATE operations.contests SET status = {status} WHERE id = {second.Id}", Ct));
            (await SoonAsync("2027-02-13T10:00Z")).ShouldBe([false, status == "NOT_STARTED"], status);
        }

        await MoveAsync(setup, second.Id, "postpone", new { reason = _reason });
        (await SoonAsync("2027-02-13T10:30Z")).ShouldBe([false, false]);

        async Task<List<bool>> SoonAsync(string now)
        {
            App.Clock.SetUtcNow(At(now));
            return [.. Items((await GetAsync($"?editionId={setup.Edition}")).Json).Select(f => f.GetProperty("startingSoon").GetBoolean())];
        }
    }

    [Fact]
    public async Task A_site_that_is_not_public_shows_no_fixtures()
    {
        await PublishedAsync(entrants: 2);

        (await GetAsync("?date=2027-02-06")).ShouldBeProblem(StatusCodes.Status403Forbidden, "TENANT_UNAVAILABLE");
    }

    // Spec T5: the day of the venue's own clocks, though it is another day in the tenant's.
    [Fact]
    public async Task A_fixture_is_on_its_day_in_its_venue_s_zone_and_today_is_the_tenant_s()
    {
        var setup = await PublicAsync(await PublishedAsync(entrants: 2));
        var (first, second) = await PairAsync(setup);
        var away = await GroundAsync(setup, "Kiwatule Meadow Ground");
        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"UPDATE registry.venues SET time_zone = 'Pacific/Auckland' WHERE id = {away}", Ct));

        // 01:00 on the 7th there is 15:00 on the 6th in Kampala.
        await MoveAsync(setup, first.Id, "reschedule", new { date = "2027-02-07", time = "01:00", venueId = away, reason = _reason });

        DayOf((await GetAsync("?date=2027-02-06")).Json).ShouldBe(("2027-02-06", null, "2027-02-07"));
        var shown = Items((await GetAsync("?date=2027-02-07")).Json).ShouldHaveSingleItem();
        (Text(shown, "localDate"), Text(shown, "timeZone"), shown.GetProperty("startsAt").GetDateTimeOffset())
            .ShouldBe(("2027-02-07", "Pacific/Auckland", At("2027-02-06T12:00Z")));

        // 22:30 UTC on the 12th is already the 13th in Kampala.
        App.Clock.SetUtcNow(At("2027-02-12T22:30Z"));
        var today = (await GetAsync(string.Empty)).Json;
        DayOf(today).ShouldBe(("2027-02-13", "2027-02-07", null));
        Ids(today).ShouldBe([second.Id]);
    }

    // Owner, T5 plan: a postponed fixture stays on its last day, and the note is the latest change's.
    [Fact]
    public async Task Each_move_shows_the_status_the_earlier_start_and_its_own_note()
    {
        var setup = await PublicAsync(await PublishedAsync(entrants: 2));
        var (contest, _) = await PairAsync(setup);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        DateTimeOffset two = At("2027-02-06T11:00Z"), three = At("2027-02-06T12:00Z");
        (await ShownAsync("2027-02-06")).ShouldBe(("NOT_STARTED", (two, false, null, null)));

        await MoveAsync(setup, contest.Id, "postpone", new { reason = _reason, publicNote = "New date soon" });
        (await ShownAsync("2027-02-06")).ShouldBe(("POSTPONED", (null, false, two, "New date soon")));

        // Back on at the same time: moved, but not to another time. Without a note, the old one is gone.
        await MoveAsync(setup, contest.Id, "reschedule", new { date = "2027-02-06", time = "14:00", reason = _reason });
        (await ShownAsync("2027-02-06")).ShouldBe(("NOT_STARTED", (two, true, null, null)));

        // To another day, then only to another venue: the earlier start is the last one that differs.
        await MoveAsync(setup, contest.Id, "reschedule", new { date = "2027-02-08", time = "15:00", reason = _reason, publicNote = "Now on Monday" });
        Ids((await GetAsync("?date=2027-02-06")).Json).ShouldBeEmpty();
        (await ShownAsync("2027-02-08")).ShouldBe(("NOT_STARTED", (three.AddDays(2), true, two, "Now on Monday")));
        await MoveAsync(setup, contest.Id, "reschedule", new { date = "2027-02-08", time = "15:00", venueId = ground, reason = _reason });
        (await ShownAsync("2027-02-08")).ShouldBe(("NOT_STARTED", (three.AddDays(2), true, two, null)));

        // Postponed again and cancelled: still on its last day, with the time it was to start.
        await MoveAsync(setup, contest.Id, "postpone", new { reason = _reason });
        await MoveAsync(setup, contest.Id, "cancel", new { reason = _reason, publicNote = "Off for good" });
        (await ShownAsync("2027-02-08")).ShouldBe(("CANCELLED", (null, true, three.AddDays(2), "Off for good")));

        async Task<(string?, (DateTimeOffset?, bool, DateTimeOffset?, string?))> ShownAsync(string day)
        {
            var shown = Items((await GetAsync($"?date={day}")).Json).ShouldHaveSingleItem();
            Id(shown).ShouldBe(contest.Id);
            return (Text(shown, "status"), Moved(shown));
        }
    }

    [Fact]
    public async Task An_edition_s_and_a_team_s_fixtures_come_in_pages_by_day()
    {
        var setup = await PublicAsync(await PublishedAsync(entrants: 4));

        // The first fixture of the first day starts later than the other, so a day's order is its starts', not its IDs'.
        var opening = (await ContestsAsync(setup.Tenant)).Where(c => c.LocalDate == new DateOnly(2027, 2, 6)).MinBy(c => c.Id)!;
        await MoveAsync(setup, opening.Id, "reschedule", new { date = "2027-02-06", time = "16:00", reason = _reason });
        var contests = await ContestsAsync(setup.Tenant);
        var expected = contests.OrderBy(c => c.LocalDate).ThenBy(c => c.StartsAt).ThenBy(c => c.Id).Select(c => c.Id).ToList();
        expected[1].ShouldBe(opening.Id);
        var team = setup.Teams[0];
        var teams = contests.Where(c => c.Participants.Any(p => p.TeamId == team)).OrderBy(c => c.LocalDate).Select(c => c.Id).ToList();

        var read = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = (await GetAsync($"?editionId={setup.Edition}&limit=1{(cursor is null ? null : $"&cursor={cursor}")}")).Json;
            page.GetProperty("day").ValueKind.ShouldBe(JsonValueKind.Null);
            read.AddRange(Ids(page));
            cursor = Text(page.GetProperty("page"), "nextCursor");
            page.GetProperty("page").GetProperty("hasMore").GetBoolean().ShouldBe(cursor is not null);
        }
        while (cursor is not null && read.Count < 20);

        read.ShouldBe(expected);
        Ids((await GetAsync($"?teamId={team}")).Json).ShouldBe(teams);
        Ids((await GetAsync($"?teamId={team}&editionId={setup.Edition}&from=2027-02-13&to=2027-02-20")).Json).ShouldBe(teams[1..3]);
        Ids((await GetAsync($"?teamId={team}&variant={Football}")).Json).ShouldBe(teams);
        Ids((await GetAsync($"?teamId={team}&variant=RUGBY_UNION_15S")).Json).ShouldBeEmpty();
        DayOf((await GetAsync("?date=2027-02-13&variant=RUGBY_UNION_15S")).Json).ShouldBe(("2027-02-13", null, null));
    }

    [Theory]
    [InlineData("date=06-02-2027")]
    [InlineData("date=2027-02-06&teamId=0198d2f0-0000-7000-8000-000000000001")]
    [InlineData("date=2027-02-06&editionId=0198d2f0-0000-7000-8000-000000000001")]
    [InlineData("date=2027-02-06&from=2027-02-01")]
    [InlineData("to=2027-02-01")]
    [InlineData("limit=10")]
    [InlineData("cursor=nonsense")]
    [InlineData("teamId=swifts")]
    [InlineData("editionId=2027")]
    [InlineData("teamId=0198d2f0-0000-7000-8000-000000000001&cursor=nonsense")]
    [InlineData("teamId=0198d2f0-0000-7000-8000-000000000001&limit=101")]
    [InlineData("teamId=0198d2f0-0000-7000-8000-000000000001&from=2027-02-08&to=2027-02-07")]
    [InlineData("variant=a%00b")]
    public async Task A_bad_or_mixed_query_is_refused(string query)
    {
        var (tenant, _) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        await TenantTestData.EnablePublicSiteAsync(App.Services, tenant, Ct);

        (await GetAsync($"?{query}")).ShouldBeProblem(StatusCodes.Status400BadRequest, "VALIDATION_INVALID_QUERY");
    }

    // Owner, T5 plan: archived teams and venues keep their name without a slug, since they have no page to link to.
    [Fact]
    public async Task Teams_are_named_as_on_the_day_and_archived_ones_have_no_link_or_list()
    {
        var badge = Guid.CreateVersion7();
        var setup = await PublicAsync(await GeneratedAsync(entrants: 2));
        await StartAsync(setup);
        var (first, second) = await PairAsync(setup);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");

        // The first is from before the new name began.
        await ScheduleAsync(setup, first.Id, "2025-12-06", "14:00", ground);
        await ScheduleAsync(setup, second.Id, "2027-02-06", "14:00", ground);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { conflictsReviewed = true });
        await PostOkAsync(setup.Owner, TeamRequests.TeamRenamePath(setup.Teams[0]), new { name = "Ntinda Swallows FC", effectiveOn = "2026-01-10" });
        await ExecuteAsync(setup.Tenant, async context =>
        {
            await context.Database.ExecuteSqlAsync($"UPDATE registry.teams SET badge_asset_id = {badge} WHERE id = {setup.Teams[0]}", Ct);
            await context.Database.ExecuteSqlAsync($"UPDATE registry.teams SET status = 'ARCHIVED' WHERE id = {setup.Teams[1]}", Ct);
            await context.Database.ExecuteSqlAsync($"UPDATE registry.venues SET status = 'ARCHIVED' WHERE id = {ground}", Ct);
        });

        var shown = Items((await GetAsync("?date=2027-02-06")).Json).ShouldHaveSingleItem();

        var sides = new Dictionary<Guid, JsonElement>
        {
            [TeamOf(shown, "home")] = shown.GetProperty("home").GetProperty("team"),
            [TeamOf(shown, "away")] = shown.GetProperty("away").GetProperty("team"),
        };
        Text(sides[setup.Teams[0]], "name").ShouldBe("Ntinda Swallows FC");
        Text(sides[setup.Teams[0]], "slug").ShouldNotBeNullOrEmpty();
        Text(sides[setup.Teams[0]].GetProperty("badge"), "thumbnailUrl").ShouldBe($"/api/public/v1/assets/{badge}/thumbnail");
        Text(sides[setup.Teams[0]].GetProperty("badge"), "mediumUrl").ShouldBe($"/api/public/v1/assets/{badge}/medium");
        (Text(sides[setup.Teams[1]], "name"), Text(sides[setup.Teams[1]], "slug")).ShouldBe((TeamNames[1], null));
        (Text(shown.GetProperty("venue"), "name"), Text(shown.GetProperty("venue"), "slug")).ShouldBe(("Bukoto Community Stadium", null));
        var ofTheTeam = Items((await GetAsync($"?teamId={setup.Teams[0]}")).Json);
        ofTheTeam.Select(f => new[] { f.GetProperty("home"), f.GetProperty("away") }.Select(s => s.GetProperty("team")).Single(t => Id(t) == setup.Teams[0]))
            .Select(t => Text(t, "name")).ShouldBe([TeamNames[0], "Ntinda Swallows FC"]);
        Ids((await GetAsync($"?teamId={setup.Teams[1]}")).Json).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_slot_says_which_pairing_fills_it()
    {
        var setup = await PublicAsync(await SetUpAsync(entrants: 4, knockout: true));
        var r = setup.Registrations;
        await PublishAsync(setup, new { order = new Guid?[] { r[0], r[1], r[2], r[3] } });
        await GenerateAsync(setup);
        await StartAsync(setup);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        var final = (await ContestsAsync(setup.Tenant)).Last(c => c.Participants.All(p => p.Kind == ParticipantKind.WinnerOf));

        var shown = Items((await GetAsync($"?editionId={setup.Edition}")).Json).Single(f => Id(f) == final.Id);

        foreach (var (name, side) in new[] { ("home", ContestSide.Home), ("away", ContestSide.Away) })
        {
            var slot = shown.GetProperty(name);
            (Text(slot, "kind"), slot.GetProperty("team").ValueKind, Text(slot, "sourcePairingCode"))
                .ShouldBe(("WINNER_OF", JsonValueKind.Null, final.Participants.Single(p => p.Side == side).SourcePairingCode));
        }
    }

    private Task<PublicResponse> GetAsync(string query) => App.Server.GetAsync(_fixtures + query, _host);

    private async Task<Setup> PublicAsync(Setup setup)
    {
        await TenantTestData.EnablePublicSiteAsync(App.Services, setup.Tenant, Ct);
        return setup;
    }

    /// <summary>The two contests of a two-team double round robin, in round order.</summary>
    private async Task<(Contest First, Contest Second)> PairAsync(Setup setup)
    {
        var contests = await ContestsAsync(setup.Tenant);
        contests.Count.ShouldBe(2);
        return (contests[0], contests[1]);
    }

    private async Task MoveAsync(Setup setup, Guid contestId, string move, object body)
    {
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contestId}/{move}", body);
    }

    private static DateTimeOffset At(string instant) => DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture);

    private static string[] FieldsOf(JsonElement element) => [.. element.EnumerateObject().Select(property => property.Name)];

    private static List<Guid> Ids(JsonElement answer) => [.. Items(answer).Select(Id)];

    private static Guid TeamOf(JsonElement shown, string side) => Id(shown.GetProperty(side).GetProperty("team"));

    private static (string?, string?, string?) DayOf(JsonElement answer)
    {
        var day = answer.GetProperty("day");
        return (Text(day, "date"), Text(day, "previousDate"), Text(day, "nextDate"));
    }

    private static (DateTimeOffset? StartsAt, bool Rescheduled, DateTimeOffset? Previous, string? Note) Moved(JsonElement shown)
    {
        return (InstantOf("startsAt"), shown.GetProperty("rescheduled").GetBoolean(), InstantOf("previousStartsAt"), Text(shown, "publicNote"));

        DateTimeOffset? InstantOf(string name) =>
            shown.GetProperty(name) is { ValueKind: JsonValueKind.String } value ? value.GetDateTimeOffset() : null;
    }
}
