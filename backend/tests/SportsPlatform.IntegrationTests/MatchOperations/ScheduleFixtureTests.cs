using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.Venues;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>fixture.schedule</c> for one draft and <c>fixture.venue_candidates</c> (S10 D8, D9, D18, D19): the instant and planned
/// end, the venue's zone, clearing, the refusals, two changes at once and who may do either.
/// </summary>
public sealed class ScheduleFixtureTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    [Fact]
    public async Task A_draft_takes_a_date_time_and_venue_in_place_and_gives_them_up_again()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var venue = await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Bukoto Community Stadium");

        using var response = await PutAsync(setup, contest, new { date = "2027-02-06", time = "14:00", venueId = venue.Id });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var answered = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{answered.GetProperty("version").GetUInt32()}\"");
        (await ReadAsync(setup, $"/{contest}")).GetRawText().ShouldBe(answered.GetRawText());
        var schedule = answered.GetProperty("schedule");
        schedule.GetProperty("startsAt").GetDateTimeOffset().ShouldBe(new DateTimeOffset(2027, 2, 6, 11, 0, 0, TimeSpan.Zero));
        (Text(schedule, "localDate"), Text(schedule, "localTime"), Text(schedule, "timeZone")).ShouldBe(("2027-02-06", "14:00", "Africa/Kampala"));

        // Two halves of 45 minutes and a 15-minute break (D9).
        schedule.GetProperty("plannedEndAt").GetDateTimeOffset().ShouldBe(new DateTimeOffset(2027, 2, 6, 12, 45, 0, TimeSpan.Zero));
        (Id(answered.GetProperty("venue")), Text(answered.GetProperty("venue"), "name"), Text(answered.GetProperty("venue"), "status"))
            .ShouldBe((venue.Id, "Bukoto Community Stadium", "ACTIVE"));

        // A venue alone, then nothing at all.
        var placed = await ScheduleAsync(setup, contest, null, null, venue.Id);
        (placed.GetProperty("schedule").ValueKind, Id(placed.GetProperty("venue"))).ShouldBe((JsonValueKind.Null, venue.Id));
        var cleared = await ScheduleAsync(setup, contest, null, null);
        (cleared.GetProperty("schedule").ValueKind, cleared.GetProperty("venue").ValueKind).ShouldBe((JsonValueKind.Null, JsonValueKind.Null));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "fixture.schedule").ToList();
        audit.Count.ShouldBe(3);
        audit.ShouldAllBe(e => e.EntityType == "Contest" && e.EntityId == contest && e.Outcome == AuditOutcome.Success);
    }

    // The venue's zone wins over the tenant's (Kampala), also on the day its clocks change.
    [Fact]
    public async Task The_time_is_local_to_the_venue_and_one_its_clocks_skip_is_refused()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var body = VenueRequests.KiwatuleMeadow();
        body["timeZone"] = "Europe/London";
        var venue = Id(await VenueRequests.CreateVenueAsync(setup.Owner, body));

        var schedule = (await ScheduleAsync(setup, contest, "2027-03-28", "14:00", venue)).GetProperty("schedule");
        (Text(schedule, "localTime"), Text(schedule, "timeZone")).ShouldBe(("14:00", "Europe/London"));
        schedule.GetProperty("startsAt").GetDateTimeOffset().ShouldBe(new DateTimeOffset(2027, 3, 28, 13, 0, 0, TimeSpan.Zero));

        await RefusedAsync(setup, contest, new { date = "2027-03-28", time = "01:30", venueId = venue }, HttpStatusCode.UnprocessableEntity, "FIXTURE_TIME_INVALID", "time");
        await ScheduleAsync(setup, contest, "2027-03-28", "01:30");
    }

    [Fact]
    public async Task A_cup_fixture_s_planned_end_counts_extra_time()
    {
        var setup = await SetUpAsync(entrants: 2, knockout: true);
        await PublishAsync(setup, new { order = new Guid?[] { setup.Registrations[0], setup.Registrations[1] } });
        await GenerateAsync(setup);

        var schedule = (await ScheduleAsync(setup, (await ContestsAsync(setup.Tenant))[0].Id, "2027-02-06", "14:00")).GetProperty("schedule");

        (schedule.GetProperty("plannedEndAt").GetDateTimeOffset() - schedule.GetProperty("startsAt").GetDateTimeOffset())
            .ShouldBe(TimeSpan.FromMinutes(135));
    }

    // D9: an amendment leaves a stored planned end alone; scheduling again takes the new rules.
    [Fact]
    public async Task An_amendment_moves_the_planned_end_only_when_the_fixture_is_scheduled_again()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var before = await ScheduleAsync(setup, contest, "2027-02-06", "14:00");
        await PostOkAsync(setup.Owner, $"{EditionPath(setup.League, setup.Edition)}/start", null);
        await PostOkAsync(setup.Owner, AmendmentsPath(setup.League, setup.Edition), new
        {
            overrides = new Dictionary<string, object?> { ["contest.period_seconds.FIRST_HALF"] = 1800, ["contest.period_seconds.SECOND_HALF"] = 1800 },
            reason = "Shorter halves in the heat",
        });

        LengthOf(before).ShouldBe(TimeSpan.FromMinutes(105));
        LengthOf(await ReadAsync(setup, $"/{contest}")).ShouldBe(TimeSpan.FromMinutes(105));
        LengthOf(await ScheduleAsync(setup, contest, "2027-02-06", "14:00")).ShouldBe(TimeSpan.FromMinutes(75));

        static TimeSpan LengthOf(JsonElement fixture) =>
            fixture.GetProperty("schedule").GetProperty("plannedEndAt").GetDateTimeOffset()
            - fixture.GetProperty("schedule").GetProperty("startsAt").GetDateTimeOffset();
    }

    [Theory]
    [InlineData("""{ "date": "2027-02-06" }""", "time")]
    [InlineData("""{ "time": "14:00" }""", "date")]
    [InlineData("""{ "date": "2027-02-06", "time": "14:00:00" }""", "time")]
    [InlineData("""{ "date": "2027-02-06", "time": "24:00" }""", "time")]
    [InlineData("""{ "date": "6 February", "time": "14:00" }""", "date")]
    [InlineData("""{ "date": "2027-02-06", "time": "14:00", "round": 2 }""", "round")]
    public async Task A_body_that_isn_t_a_schedule_is_refused_with_its_field(string body, string field)
    {
        var setup = await SetUpAsync(entrants: 0);

        await RefusedAsync(setup, Guid.CreateVersion7(), JsonDocument.Parse(body).RootElement, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", field);
    }

    [Fact]
    public async Task Unknown_closed_and_another_tenant_s_venues_are_refused_and_a_temporarily_unavailable_one_isn_t()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var closed = await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Ntinda Lower Pitch", status: VenueStatus.Closed);
        var archived = await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Old Kiwatule Field", status: VenueStatus.Archived);
        var resting = await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Kisaasi Recreation Ground", status: VenueStatus.TemporarilyUnavailable);
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var theirs = await VenueRequests.SaveVenueAsync(App.Services, elssc, "Lakeside School Field");

        foreach (var unknown in new[] { Guid.CreateVersion7(), theirs.Id })
        {
            await RefusedAsync(setup, contest, new { venueId = unknown }, HttpStatusCode.UnprocessableEntity, "FIXTURE_VENUE_NOT_FOUND", "venueId");
        }

        foreach (var gone in new[] { closed.Id, archived.Id })
        {
            await RefusedAsync(setup, contest, new { venueId = gone }, HttpStatusCode.Conflict, "FIXTURE_VENUE_UNAVAILABLE", "venueId");
        }

        Text((await ScheduleAsync(setup, contest, null, null, resting.Id)).GetProperty("venue"), "status").ShouldBe("TEMPORARILY_UNAVAILABLE");
    }

    [Fact]
    public async Task A_stale_version_loses_and_of_two_at_once_one_wins()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var version = (await ReadAsync(setup, $"/{contest}")).GetProperty("version").GetUInt32();

        var answers = await Task.WhenAll(
            PutAsync(setup, contest, new { date = "2027-02-06", time = "14:00" }, version),
            PutAsync(setup, contest, new { date = "2027-02-07", time = "14:00" }, version));

        answers.Select(a => a.StatusCode).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        await answers.Single(a => a.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, "CONTEST_CONCURRENCY_CONFLICT");
        var won = await answers.Single(a => a.StatusCode == HttpStatusCode.OK).Content.ReadFromJsonAsync<JsonElement>(Ct);
        (await ReadAsync(setup, $"/{contest}")).GetRawText().ShouldBe(won.GetRawText());
        using var current = await PutAsync(setup, contest, new { }, won.GetProperty("version").GetUInt32());
        current.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    // A draft whose structure was reopened can still be dated; a published fixture can't be changed this way.
    [Fact]
    public async Task A_published_fixture_an_archived_competition_and_a_cancelled_edition_take_no_change()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        await PublishContestAsync(setup, contests[1].Id, "NOT_STARTED");
        var body = new { date = "2027-02-06", time = "14:00" };
        await RefusedAsync(setup, contests[1].Id, body, HttpStatusCode.Conflict, "FIXTURE_PUBLICATION_INVALID");

        // Only a cancelled one lets the structure be reopened (D15).
        await PublishContestAsync(setup, contests[1].Id, "CANCELLED");
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        (await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00")).GetProperty("structureChanged").GetBoolean().ShouldBeTrue();

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(setup, contests[0].Id, body, HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await RefusedAsync(setup, contests[0].Id, body, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");

        // Refusals are audited too.
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "fixture.schedule" && e.Outcome != AuditOutcome.Success)
            .Select(e => (e.EntityId, e.ErrorCode))
            .ShouldBe(
                [
                    (contests[1].Id, "FIXTURE_PUBLICATION_INVALID"), (contests[0].Id, "FIXTURE_COMPETITION_ARCHIVED"),
                    (contests[0].Id, "FIXTURE_EDITION_STATUS_INVALID"),
                ],
                ignoreOrder: true);
    }

    [Fact]
    public async Task IDs_that_don_t_belong_together_and_another_tenant_s_are_not_found()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var otherLeague = await LeagueAsync(setup.Owner, "Metro Women's League");
        var otherEdition = IdOf(await CreateEditionAsync(setup.Owner, otherLeague, Edition2027()));
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        foreach (var wrong in new[] { setup with { League = otherLeague }, setup with { Edition = Guid.CreateVersion7() }, setup with { Owner = stranger } })
        {
            await RefusedAsync(wrong, contest, new { }, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
            await CandidatesRefusedAsync(wrong, "?q=bukoto", HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        }

        await RefusedAsync(setup, Guid.CreateVersion7(), new { }, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(setup with { League = otherLeague, Edition = otherEdition }, contest, new { }, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
    }

    [Fact]
    public async Task Venue_candidates_are_the_open_venues_that_match_those_of_the_sport_first()
    {
        var setup = await SetUpAsync(entrants: 0);
        var plain = await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Bukoto Annex");
        var listed = await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Bukoto Community Stadium", supportedVariants: [Football]);
        await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Bukoto Old Ground", status: VenueStatus.Closed);
        await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, "Kisaasi Recreation Ground");

        var found = await ReadAsync(setup, "/venue-candidates?q=bukoto");

        Items(found).Select(v => (Id(v), Text(v, "name"), v.GetProperty("listsVariant").GetBoolean()))
            .ShouldBe([(listed.Id, "Bukoto Community Stadium", true), (plain.Id, "Bukoto Annex", false)]);
        found.GetProperty("hasMore").GetBoolean().ShouldBeFalse();
        var one = await ReadAsync(setup, "/venue-candidates?q=bukoto&limit=1");
        (Items(one).Count, one.GetProperty("hasMore").GetBoolean()).ShouldBe((1, true));
        foreach (var bad in new[] { "", "?q=%20", $"?q={new string('b', 101)}", "?q=b%00", "?q=bukoto&limit=51" })
        {
            await CandidatesRefusedAsync(setup, bad, HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
        }
    }

    [Fact]
    public async Task A_competition_manager_schedules_and_searches_in_their_competition_alone_and_readers_don_t()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var elsewhere = await ScopedAsync("grace.atim@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, other);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);

        await ScheduleAsync(setup with { Owner = manager }, contest, "2027-02-06", "14:00");
        await ReadAsync(setup with { Owner = manager }, "/venue-candidates?q=bukoto");
        foreach (var denied in new[] { elsewhere, teamManager, viewer })
        {
            await RefusedAsync(setup with { Owner = denied }, contest, new { }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await CandidatesRefusedAsync(setup with { Owner = denied }, "?q=bukoto", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    private static async Task<HttpResponseMessage> PutAsync(Setup setup, Guid contestId, object body, uint? version = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, SchedulePath(setup, contestId)) { Content = JsonContent.Create(body) };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await setup.Owner.SendAsync(request, Ct);
    }

    private static async Task RefusedAsync(Setup setup, Guid contestId, object body, HttpStatusCode status, string code, string? field = null)
    {
        using var response = await PutAsync(setup, contestId, body);
        var problem = await response.ShouldBeProblemAsync(status, code);
        if (field is not null)
        {
            Items(problem, "errors").Select(e => Text(e, "field")).ShouldBe([field]);
        }
    }

    private static async Task CandidatesRefusedAsync(Setup setup, string query, HttpStatusCode status, string code)
    {
        using var response = await setup.Owner.GetAsync($"{FixturesPath(setup)}/venue-candidates{query}", Ct);
        await response.ShouldBeProblemAsync(status, code);
    }
}
