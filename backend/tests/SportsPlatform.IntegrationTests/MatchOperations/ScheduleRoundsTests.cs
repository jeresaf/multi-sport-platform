using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Domain.Venues;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>fixture.schedule</c> for many rounds (S10 D8): the demo's ten Saturdays at the home grounds, the venue rules, what is
/// left alone, all or nothing, the refusals, two at once and who may run it.
/// </summary>
public sealed class ScheduleRoundsTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private static readonly DateOnly _firstDate = new(2027, 2, 6);
    private static readonly string[] _kickOffs = ["14:00", "16:30"];

    // T2's first criterion: six teams, two of them sharing a ground, one without any and one whose ground has closed.
    [Fact]
    public async Task Ten_rounds_are_dated_on_ten_Saturdays_at_the_home_grounds_and_teams_without_one_are_listed()
    {
        var shared = Guid.Empty;
        var setup = await SetUpAsync(entrants: 6, homeVenues: async tenant =>
        {
            shared = await VenueAsync(tenant, "Bukoto Community Stadium");
            var closed = await VenueAsync(tenant, "Old Kiwatule Field", VenueStatus.Closed);
            return [shared, await VenueAsync(tenant, "Kisaasi Recreation Ground"), shared, await VenueAsync(tenant, "Ntinda Lower Pitch"), closed];
        });

        // The teams' order, not a random draw: some pairs of places, such as the first two, are never at home in the same round.
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/draw/override", new { order = setup.Registrations, reason = "Agreed at the fixtures meeting" });
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/publish", new { });
        await GenerateAsync(setup);

        var answer = await PostOkAsync(setup.Owner, Path(setup), await PlanAsync(setup));

        var contests = await ContestsAsync(setup.Tenant);
        (answer.GetProperty("scheduled").GetInt32(), answer.GetProperty("alreadyDated").GetInt32()).ShouldBe((30, 0));
        contests.ShouldAllBe(c => c.LocalDate == _firstDate.AddDays(7 * (c.RoundNumber - 1)) && c.LocalDate!.Value.DayOfWeek == DayOfWeek.Saturday);
        var homeless = contests.Where(c => HomeOf(c) == setup.Teams[4] || HomeOf(c) == setup.Teams[5]).ToList();
        homeless.Count.ShouldBe(10);
        homeless.ShouldAllBe(c => c.VenueId == null && LocalTime(c) == "14:00");
        answer.GetProperty("withoutHomeVenue").EnumerateArray().Select(id => id.GetGuid()).ShouldBe(homeless.Select(c => c.Id));
        contests.Except(homeless).ShouldAllBe(c => c.VenueId != null);

        // Both sharers at home in one round: the ground's kick-offs in turn, in sequence order.
        var together = contests.Where(c => c.VenueId == shared).GroupBy(c => c.RoundNumber).ToList();
        together.Sum(round => round.Count()).ShouldBe(10);
        together.ShouldContain(round => round.Count() == 2);
        together.ShouldAllBe(round => round.OrderBy(c => c.Sequence).Select(LocalTime).SequenceEqual(_kickOffs.Take(round.Count())));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "fixture.schedule").ToList();
        audit.ShouldHaveSingleItem().EntityId.ShouldBe(setup.Edition);
    }

    // Without overwrite a dated draft stays and keeps its kick-off, which the others skip.
    [Fact]
    public async Task Dated_drafts_stay_and_keep_their_kick_offs_unless_overwritten()
    {
        var setup = await GeneratedAsync(entrants: 6);
        var venue = await VenueAsync(setup.Tenant, "Bukoto Community Stadium");
        var contests = await ContestsAsync(setup.Tenant);
        await ScheduleAsync(setup, contests[2].Id, "2027-02-06", "14:00", venue);

        var answer = await PostOkAsync(setup.Owner, Path(setup), await PlanAsync(setup, toRound: 1, venue: "VENUE", venueId: venue));
        (answer.GetProperty("scheduled").GetInt32(), answer.GetProperty("alreadyDated").GetInt32()).ShouldBe((2, 1));
        (await ContestsAsync(setup.Tenant)).Take(4).Select(c => c.StartsAt is null ? null : LocalTime(c)).ShouldBe(["16:30", "16:30", "14:00", null]);

        var again = await PostOkAsync(setup.Owner, Path(setup), await PlanAsync(setup, toRound: 1, venue: "KEEP", overwrite: true));
        (again.GetProperty("scheduled").GetInt32(), again.GetProperty("alreadyDated").GetInt32()).ShouldBe((3, 0));
        (await ContestsAsync(setup.Tenant)).Take(3).Select(c => (c.VenueId, LocalTime(c)))
            .ShouldBe([(venue, "14:00"), (venue, "16:30"), (venue, "16:30")]);
    }

    [Theory]
    [InlineData("NOT_STARTED", "CANCELLED")]
    [InlineData("LIVE", "ABANDONED")]
    public async Task Published_fixtures_never_change_and_hold_their_kick_off_unless_they_are_off(string on, string off)
    {
        var setup = await GeneratedAsync(entrants: 6);
        var venue = await VenueAsync(setup.Tenant, "Bukoto Community Stadium");
        var contests = await ContestsAsync(setup.Tenant);
        foreach (var (contest, status) in new[] { (contests[0], on), (contests[3], off) })
        {
            await ScheduleAsync(setup, contest.Id, contest.RoundNumber == 1 ? "2027-02-06" : "2027-02-13", "14:00", venue);
            await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
                $"UPDATE operations.contests SET publication = 'PUBLISHED', published_at = now(), schedule_version = 1 WHERE id = {contest.Id}",
                Ct));
            await SetStatusAsync(setup, contest.Id, status);
        }

        var answer = await PostOkAsync(setup.Owner, Path(setup), await PlanAsync(setup, toRound: 2, venue: "VENUE", venueId: venue, overwrite: true));

        (answer.GetProperty("scheduled").GetInt32(), answer.GetProperty("alreadyDated").GetInt32()).ShouldBe((4, 0));
        (await ContestsAsync(setup.Tenant)).Take(6).Select(LocalTime).ShouldBe(["14:00", "16:30", "16:30", "14:00", "14:00", "16:30"]);
    }

    // Slots have no home team, so HOME gives them no venue; KEEP keeps the one each has.
    [Fact]
    public async Task A_slot_gets_no_home_venue_and_KEEP_keeps_one()
    {
        var setup = await SetUpAsync(entrants: 4, knockout: true);
        await PublishAsync(setup, new { order = setup.Registrations });
        await GenerateAsync(setup);
        var venue = await VenueAsync(setup.Tenant, "Bukoto Community Stadium");
        var final = (await ContestsAsync(setup.Tenant))[^1];
        await ScheduleAsync(setup, final.Id, null, null, venue);

        var kept = await PostOkAsync(setup.Owner, Path(setup), await PlanAsync(setup, fromRound: final.RoundNumber, toRound: final.RoundNumber, venue: "KEEP"));
        (kept.GetProperty("scheduled").GetInt32(), kept.GetProperty("withoutHomeVenue").GetArrayLength()).ShouldBe((1, 0));
        (await ContestsAsync(setup.Tenant))[^1].VenueId.ShouldBe(venue);

        var home = await PostOkAsync(
            setup.Owner, Path(setup), await PlanAsync(setup, fromRound: final.RoundNumber, toRound: final.RoundNumber, overwrite: true));
        home.GetProperty("withoutHomeVenue").EnumerateArray().ShouldHaveSingleItem().GetGuid().ShouldBe(final.Id);
        (await ContestsAsync(setup.Tenant))[^1].VenueId.ShouldBeNull();
    }

    // Closing a venue leaves its fixtures there (D10 flags them), and so does KEEP.
    [Fact]
    public async Task KEEP_keeps_a_venue_that_has_closed_since()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var venue = await VenueAsync(setup.Tenant, "Bukoto Community Stadium");
        var first = (await ContestsAsync(setup.Tenant))[0];
        await ScheduleAsync(setup, first.Id, "2027-02-13", "10:00", venue);
        await PostOkAsync(setup.Owner, $"/api/admin/v1/venues/{venue}/status", new { status = "CLOSED", reason = "Ground sold" });

        await PostOkAsync(setup.Owner, Path(setup), await PlanAsync(setup, toRound: 1, venue: "KEEP", overwrite: true));

        var kept = (await ContestsAsync(setup.Tenant))[0];
        (kept.VenueId, kept.LocalDate, LocalTime(kept)).ShouldBe((venue, _firstDate, "14:00"));
    }

    // Round 2 falls on the day London's clocks go forward: round 1 isn't dated either.
    [Fact]
    public async Task A_kick_off_the_clocks_skip_in_one_round_changes_nothing()
    {
        var setup = await GeneratedAsync(entrants: 4);
        var body = VenueRequests.KiwatuleMeadow();
        body["timeZone"] = "Europe/London";
        var venue = Id(await VenueRequests.CreateVenueAsync(setup.Owner, body));
        var plan = await PlanAsync(setup, toRound: 2, venue: "VENUE", venueId: venue);
        plan["firstDate"] = "2027-03-21";
        plan["kickOffs"] = new[] { "01:30" };

        using var response = await setup.Owner.PostAsJsonAsync(Path(setup), plan, Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "FIXTURE_TIME_INVALID");
        Text(problem, "detail").ShouldBe("01:30 doesn't exist on 2027-03-28 in Europe/London.");
        Items(problem, "errors").Select(e => Text(e, "field")).ShouldBe(["kickOffs"]);
        (await ContestsAsync(setup.Tenant)).ShouldAllBe(c => c.StartsAt == null && c.VenueId == null);
    }

    [Theory]
    [InlineData("stageId", null)]
    [InlineData("fromRound", "0")]
    [InlineData("toRound", "0")]
    [InlineData("firstDate", "\"Saturday\"")]
    [InlineData("intervalDays", "0")]
    [InlineData("intervalDays", "61")]
    [InlineData("kickOffs", "[]")]
    [InlineData("kickOffs", "[null]")]
    [InlineData("kickOffs", "[\"16:30\", \"14:00\"]")]
    [InlineData("kickOffs", "[\"14:00\", \"14:00\"]")]
    [InlineData("kickOffs", "[\"2 pm\"]")]
    [InlineData("kickOffs", "[\"08:00\",\"08:30\",\"09:00\",\"09:30\",\"10:00\",\"10:30\",\"11:00\",\"11:30\",\"12:00\",\"12:30\",\"13:00\",\"13:30\",\"14:00\"]")]
    [InlineData("venue", "\"AWAY\"")]
    [InlineData("venueId", "\"0198c0de-0000-7000-8000-000000000001\"")]
    [InlineData("rounds", "2")]
    public async Task A_body_that_isn_t_a_plan_is_refused_with_its_field(string field, string? json)
    {
        var setup = await SetUpAsync(entrants: 0);
        var plan = Plan(Guid.CreateVersion7());
        plan[field] = json is null ? null : JsonDocument.Parse(json).RootElement;

        await RefusedAsync(setup, plan, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", field);
    }

    [Fact]
    public async Task Unknown_rounds_and_venues_a_reopened_structure_and_closed_editions_are_refused()
    {
        var setup = await SetUpAsync(entrants: 2);
        await RefusedAsync(setup, Plan(Guid.CreateVersion7()), HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_NOT_PUBLISHED");
        await PublishAsync(setup);
        await GenerateAsync(setup);
        var plan = await PlanAsync(setup, toRound: 2);
        var (elssc, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        await RefusedAsync(setup, Plan(Guid.CreateVersion7()), HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND", "stageId");
        await RefusedAsync(setup, await PlanAsync(setup, toRound: 3), HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND", "toRound");
        await RefusedAsync(setup, await PlanAsync(setup, fromRound: 3, toRound: 3), HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND", "fromRound");
        foreach (var firstDate in new[] { "0001-06-01", "9998-12-28", "9999-01-01", "9999-12-30" })
        {
            await RefusedAsync(
                setup, new(plan) { ["firstDate"] = firstDate }, HttpStatusCode.UnprocessableEntity, "FIXTURE_TIME_INVALID", "firstDate");
        }

        await RefusedAsync(
            setup, await PlanAsync(setup, toRound: 2, venue: "VENUE", venueId: await VenueAsync(elssc, "Lakeside School Field")),
            HttpStatusCode.UnprocessableEntity, "FIXTURE_VENUE_NOT_FOUND", "venueId");
        await RefusedAsync(
            setup, await PlanAsync(setup, toRound: 2, venue: "VENUE", venueId: await VenueAsync(setup.Tenant, "Old Kiwatule Field", VenueStatus.Closed)),
            HttpStatusCode.Conflict, "FIXTURE_VENUE_UNAVAILABLE", "venueId");
        var otherLeague = await LeagueAsync(setup.Owner, "Metro Women's League");
        foreach (var wrong in new[] { setup with { League = otherLeague }, setup with { Edition = Guid.CreateVersion7() }, setup with { Owner = stranger } })
        {
            await RefusedAsync(wrong, plan, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        }

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(setup, plan, HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        await RefusedAsync(setup, plan, HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_NOT_PUBLISHED");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await RefusedAsync(setup, plan, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");

        (await ContestsAsync(setup.Tenant)).ShouldAllBe(c => c.StartsAt == null);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Count(e => e.ActionCode == "fixture.schedule" && e.Outcome != AuditOutcome.Success && e.EntityId == setup.Edition && e.ErrorCode != null)
            .ShouldBe(15, "every refusal but the unknown edition's");
    }

    [Fact]
    public async Task Two_plans_at_once_date_each_draft_once()
    {
        var setup = await GeneratedAsync(entrants: 4);
        var plan = await PlanAsync(setup, toRound: 6);

        var answers = await Task.WhenAll(PostOkAsync(setup.Owner, Path(setup), plan), PostOkAsync(setup.Owner, Path(setup), plan));

        answers.Select(a => (a.GetProperty("scheduled").GetInt32(), a.GetProperty("alreadyDated").GetInt32())).Order().ShouldBe([(0, 12), (12, 0)]);
    }

    [Fact]
    public async Task A_competition_manager_plans_their_competition_alone_and_a_viewer_none()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        using var manager = await ManagerAsync("moses.okello@kmsa.example", setup.League);
        using var elsewhere = await ManagerAsync("grace.atim@kmsa.example", other);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);
        var plan = await PlanAsync(setup, toRound: 2);

        await RefusedAsync(setup with { Owner = elsewhere }, plan, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(setup with { Owner = viewer }, plan, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        (await PostOkAsync(manager, Path(setup), plan)).GetProperty("scheduled").GetInt32().ShouldBe(2);

        async Task<HttpClient> ManagerAsync(string email, Guid competition) => App.ClientFor(
            (await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, competition))).UserId,
            setup.Tenant);
    }

    private static string Path(Setup setup) => $"{FixturesPath(setup)}/schedule";

    /// <summary>The demo's plan: from Saturday 6 February 2027 every 7 days, at 14:00 and 16:30.</summary>
    private static Dictionary<string, object?> Plan(
        Guid stage, int fromRound = 1, int toRound = 10, string venue = "HOME", Guid? venueId = null, bool overwrite = false) => new()
        {
            ["stageId"] = stage,
            ["fromRound"] = fromRound,
            ["toRound"] = toRound,
            ["firstDate"] = "2027-02-06",
            ["intervalDays"] = 7,
            ["kickOffs"] = _kickOffs,
            ["venue"] = venue,
            ["venueId"] = venueId,
            ["overwrite"] = overwrite,
        };

    private async Task<Dictionary<string, object?>> PlanAsync(
        Setup setup, int fromRound = 1, int toRound = 10, string venue = "HOME", Guid? venueId = null, bool overwrite = false) =>
        Plan((await ContestsAsync(setup.Tenant))[0].StageId, fromRound, toRound, venue, venueId, overwrite);

    private async Task<Guid> VenueAsync(Guid tenant, string name, VenueStatus status = VenueStatus.Active) =>
        (await VenueRequests.SaveVenueAsync(App.Services, tenant, name, status: status)).Id;

    private static Guid? HomeOf(Contest contest) => contest.Participants.Single(p => p.Side == ContestSide.Home).TeamId;

    private static string LocalTime(Contest contest) =>
        ContestSchedule.LocalTimeOf(contest.StartsAt!.Value, contest.TimeZone!).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static async Task RefusedAsync(Setup setup, Dictionary<string, object?> plan, HttpStatusCode status, string code, string? field = null)
    {
        using var response = await setup.Owner.PostAsJsonAsync(Path(setup), plan, Ct);
        var problem = await response.ShouldBeProblemAsync(status, code);
        if (field is not null)
        {
            Items(problem, "errors").Select(e => Text(e, "field")).ShouldBe([field]);
        }
    }
}
