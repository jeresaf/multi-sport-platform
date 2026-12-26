using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.Platform.Domain.Audit;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>POST …/fixtures/{contestId}/reschedule</c> (S10 D13): the next schedule version beside the untouched earlier ones,
/// what refuses it, its conflicts, and the event and audit entry it leaves.
/// </summary>
public sealed class RescheduleFixtureTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _reason = "The ground is flooded";

    // Spec T3: version 1's row stays as it was, byte for byte.
    [Fact]
    public async Task A_reschedule_adds_version_2_with_its_reason_and_leaves_version_1_as_it_was()
    {
        var ground = Guid.Empty;
        var setup = await PublishedAsync(entrants: 2, async s => ground = await GroundAsync(s, "Bukoto Community Stadium"));
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var first = await VersionRowAsync(setup, contest.Id, 1);

        var moved = await MovedAsync(setup, contest.Id, new
        {
            date = "2027-02-07",
            time = "16:30",
            venueId = ground,
            reason = $"  {_reason} ",
            publicNote = " Moved to Sunday ",
        });

        (await VersionRowAsync(setup, contest.Id, 1)).ShouldBe(first);
        (Text(moved, "publication"), Text(moved, "status")).ShouldBe(("PUBLISHED", "NOT_STARTED"));
        (Text(moved.GetProperty("schedule"), "localDate"), Text(moved.GetProperty("schedule"), "localTime")).ShouldBe(("2027-02-07", "16:30"));
        Id(moved.GetProperty("venue")).ShouldBe(ground);
        var versions = Items(moved, "scheduleVersions");
        versions.Select(v => (v.GetProperty("version").GetInt32(), Text(v, "reason"), Text(v, "publicNote")))
            .ShouldBe([(2, _reason, "Moved to Sunday"), (1, null, null)]);
        versions[0].GetProperty("schedule").GetRawText().ShouldBe(moved.GetProperty("schedule").GetRawText());
        moved.GetRawText().ShouldBe((await ReadAsync(setup, $"/{contest.Id}")).GetRawText());

        // The event has both schedules and no reason.
        var message = (await EventsAsync(setup.Tenant)).ShouldHaveSingleItem();
        (message.AggregateType, message.AggregateId).ShouldBe(("Contest", contest.Id));
        message.Payload.ShouldNotContain("flooded");
        var payload = JsonSerializer.Deserialize<ContestRescheduled.V1>(message.Payload, MessageSerialization.Options)!;
        (payload.TenantId, payload.CompetitionId, payload.EditionId, payload.ContestId, payload.Version)
            .ShouldBe((setup.Tenant, setup.League, setup.Edition, contest.Id, 2));
        (payload.OldStartsAt, payload.OldVenueId, payload.NewStartsAt, payload.NewVenueId)
            .ShouldBe((contest.StartsAt!.Value, null, moved.GetProperty("schedule").GetProperty("startsAt").GetDateTimeOffset(), ground));

        var entry = (await AuditEntriesAsync()).ShouldHaveSingleItem();
        (entry.EntityType, entry.EntityId, entry.Outcome, entry.Reason).ShouldBe(("Contest", contest.Id, AuditOutcome.Success, _reason));
    }

    [Fact]
    public async Task The_same_time_and_venue_is_refused_and_only_one_of_them_is_enough_also_in_the_past()
    {
        var ground = Guid.Empty;
        var setup = await PublishedAsync(entrants: 2, async s => ground = await GroundAsync(s, "Bukoto Community Stadium"));
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;

        await RefusedAsync(setup, contest, Body("2027-02-06", "14:00"), HttpStatusCode.UnprocessableEntity, "FIXTURE_SCHEDULE_UNCHANGED");
        await MovedAsync(setup, contest, Body("2027-02-06", "14:00", ground));
        await RefusedAsync(setup, contest, Body("2027-02-06", "14:00", ground), HttpStatusCode.UnprocessableEntity, "FIXTURE_SCHEDULE_UNCHANGED");

        // Back to no venue, then to a day long gone: outside the edition, so only once reviewed.
        await MovedAsync(setup, contest, Body("2027-02-06", "14:00"));
        await RefusedAsync(setup, contest, Body("2020-02-01", "14:00"), HttpStatusCode.UnprocessableEntity, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
        var past = await MovedAsync(setup, contest, Body("2020-02-01", "14:00", reviewed: true));
        Items(past, "scheduleVersions").Select(v => v.GetProperty("version").GetInt32()).ShouldBe([4, 3, 2, 1]);
    }

    [Fact]
    public async Task A_refused_clash_stops_it_and_a_warning_waits_for_its_review()
    {
        var ground = Guid.Empty;
        var setup = await PublishedAsync(entrants: 4, async s => ground = await GroundAsync(s, "Bukoto Community Stadium"));
        var contests = await ContestsAsync(setup.Tenant);

        // The first round's two share no team; the second round's first shares one with each.
        var refused = await RefusedAsync(
            setup, contests[2].Id, Body("2027-02-06", "15:00", reviewed: true), HttpStatusCode.Conflict, "FIXTURE_CONFLICT");
        var conflicted = Items(refused, "conflicts").ShouldHaveSingleItem();
        Id(conflicted).ShouldBe(contests[2].Id);
        Conflicts(conflicted).ShouldBe(
            [("ENTRANT_OVERLAP", "REFUSE", contests[0].Id), ("ENTRANT_OVERLAP", "REFUSE", contests[1].Id)], ignoreOrder: true);

        await MovedAsync(setup, contests[0].Id, Body("2027-02-06", "14:00", ground));
        var warned = await RefusedAsync(
            setup, contests[1].Id, Body("2027-02-06", "14:00", ground), HttpStatusCode.UnprocessableEntity, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
        Conflicts(Items(warned, "conflicts")[0]).ShouldBe([("VENUE_OVERLAP", "WARN", contests[0].Id)]);
        (await ReadAsync(setup, $"/{contests[1].Id}")).GetProperty("venue").ValueKind.ShouldBe(JsonValueKind.Null);
        await MovedAsync(setup, contests[1].Id, Body("2027-02-06", "14:00", ground, reviewed: true));
    }

    [Fact]
    public async Task Another_edition_s_published_fixture_stops_it_and_its_draft_and_the_fixture_itself_don_t()
    {
        var setup = await PublishedAsync(entrants: 2);
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var mine = (await ContestsAsync(setup.Tenant)).First(c => c.EditionId == setup.Edition).Id;
        var theirs = Items(await ReadAsync(cup)).Select(Id).First();
        await ScheduleAsync(cup, theirs, "2027-02-08", "14:30");

        // Half an hour later overlaps where it was itself; the other edition's draft isn't seen.
        await MovedAsync(setup, mine, Body("2027-02-06", "14:30"));
        await MovedAsync(setup, mine, Body("2027-02-08", "14:00"));
        await MovedAsync(setup, mine, Body("2027-02-06", "14:00"));

        await PostOkAsync(setup.Owner, PublishPath(cup), new { contestIds = new[] { theirs } });
        var refused = await RefusedAsync(setup, mine, Body("2027-02-08", "14:00"), HttpStatusCode.Conflict, "FIXTURE_CONFLICT");
        Conflicts(Items(refused, "conflicts")[0]).ShouldBe([("ENTRANT_OVERLAP", "REFUSE", theirs)]);
    }

    // D10: closed since is a warning on the venue it has; another closed venue is refused.
    [Fact]
    public async Task A_fixture_can_keep_a_venue_closed_since_once_reviewed()
    {
        var ground = Guid.Empty;
        var setup = await PublishedAsync(entrants: 2, async s => ground = await GroundAsync(s, "Kiwatule Meadow"));
        var contests = await ContestsAsync(setup.Tenant);
        await MovedAsync(setup, contests[0].Id, Body("2027-02-06", "14:00", ground));
        await PostOkAsync(setup.Owner, VenueRequests.VenueStatusPath(ground), new { status = "CLOSED", reason = "Sold for housing" });

        var warned = await RefusedAsync(
            setup, contests[0].Id, Body("2027-02-06", "15:00", ground), HttpStatusCode.UnprocessableEntity, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
        Conflicts(Items(warned, "conflicts")[0]).ShouldBe([("VENUE_UNAVAILABLE", "WARN", null)]);
        await MovedAsync(setup, contests[0].Id, Body("2027-02-06", "15:00", ground, reviewed: true));
        await RefusedAsync(
            setup, contests[1].Id, Body("2027-02-13", "15:00", ground, reviewed: true), HttpStatusCode.Conflict, "FIXTURE_VENUE_UNAVAILABLE");

        // Moved there, refused, then accepted: each with its reason.
        var entries = (await AuditEntriesAsync()).Where(e => e.EntityId == contests[0].Id).ToList();
        entries.Select(e => e.ErrorCode).ShouldBe([null, "FIXTURE_CONFLICT_REVIEW_REQUIRED", null], ignoreOrder: true);
        entries.ShouldAllBe(e => e.Reason == _reason);
    }

    // D9: the new version takes the amended rules, the first keeps its own planned end. The fixture stands while the structure is open.
    [Fact]
    public async Task The_planned_end_follows_the_current_rules_also_while_the_structure_is_reopened()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await PostOkAsync(setup.Owner, AmendmentsPath(setup.League, setup.Edition), new
        {
            overrides = new Dictionary<string, object?> { ["contest.period_seconds.FIRST_HALF"] = 1800, ["contest.period_seconds.SECOND_HALF"] = 1800 },
            reason = "Shorter halves in the heat",
        });
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });

        var moved = await MovedAsync(setup, contest, Body("2027-02-07", "14:00"));

        Items(moved, "scheduleVersions").Select(v => LengthOf(v.GetProperty("schedule")))
            .ShouldBe([TimeSpan.FromMinutes(75), TimeSpan.FromMinutes(105)]);

        static TimeSpan LengthOf(JsonElement schedule) =>
            schedule.GetProperty("plannedEndAt").GetDateTimeOffset() - schedule.GetProperty("startsAt").GetDateTimeOffset();
    }

    // Each sees no clash without the lock; with it, the second to run finds the first one's.
    [Fact]
    public async Task Two_reschedules_at_once_never_book_a_team_twice()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);

        var answers = await Task.WhenAll(
            PostAsync(setup, contests[0].Id, Body("2027-03-06", "14:00")), PostAsync(setup, contests[1].Id, Body("2027-03-06", "14:30")));

        answers.Select(a => a.StatusCode).ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true);
        await answers.Single(a => a.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, "FIXTURE_CONFLICT");
        Array.ForEach(answers, a => a.Dispose());
    }

    [Fact]
    public async Task A_semi_final_moved_past_its_final_and_a_final_before_its_semi_final_warn()
    {
        var setup = await SetUpAsync(entrants: 4, knockout: true);
        await PublishAsync(setup, new { order = setup.Registrations });
        await GenerateAsync(setup);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        var semi = await RefusedAsync(
            setup, contests[0].Id, Body("2027-02-20", "14:00"), HttpStatusCode.UnprocessableEntity, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
        Conflicts(Items(semi, "conflicts")[0]).ShouldBe([("BEFORE_FEEDER", "WARN", contests[2].Id)]);
        var final = await RefusedAsync(
            setup, contests[2].Id, Body("2027-02-05", "14:00"), HttpStatusCode.UnprocessableEntity, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
        Conflicts(Items(final, "conflicts")[0]).Where(c => c.Item1 == "BEFORE_FEEDER").Select(c => c.Item3)
            .ShouldBe([contests[0].Id, contests[1].Id], ignoreOrder: true);
    }

    [Fact]
    public async Task A_draft_one_that_is_off_and_a_stale_version_are_refused()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await RefusedAsync(setup, contests[0].Id, Body("2027-02-07", "14:00"), HttpStatusCode.Conflict, "FIXTURE_PUBLICATION_INVALID");
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        var read = await ReadAsync(setup, $"/{contests[0].Id}");
        var version = read.GetProperty("version").GetUInt32();
        await MovedAsync(setup, contests[0].Id, Body("2027-02-07", "14:00"), version);
        await RefusedAsync(setup, contests[0].Id, Body("2027-02-08", "14:00"), HttpStatusCode.Conflict, "CONTEST_CONCURRENCY_CONFLICT", version);

        foreach (var status in new[] { "POSTPONED", "CANCELLED" })
        {
            await PublishContestAsync(setup, contests[1].Id, status);
            await RefusedAsync(setup, contests[1].Id, Body("2027-02-07", "14:00"), HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        }
    }

    [Fact]
    public async Task What_isn_t_a_whole_schedule_with_a_reason_is_refused()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var closed = await GroundAsync(setup, "Kiwatule Meadow");
        await PostOkAsync(setup.Owner, VenueRequests.VenueStatusPath(closed), new { status = "CLOSED", reason = "Sold for housing" });

        object[] invalid =
        [
            new { time = "14:00", reason = _reason },
            new { date = "2027-02-07", reason = _reason },
            new { date = "2027-02-07", time = "2 pm", reason = _reason },
            new { date = "2027-02-07", time = "14:00", reason = _reason, publicNote = new string('x', 201) },
            new { date = "2027-02-07", time = "14:00", reason = _reason, why = "x" },
        ];
        foreach (var body in invalid)
        {
            await RefusedAsync(setup, contest, body, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        }

        foreach (var reason in new[] { null, "  ", new string('x', 501) })
        {
            var problem = await RefusedAsync(
                setup, contest, new { date = "2027-02-07", time = "14:00", reason }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
            Items(problem, "errors").Select(e => (Text(e, "field"), Text(e, "code"))).ShouldBe([("reason", "VALIDATION_REASON_REQUIRED")]);
        }

        await RefusedAsync(setup, contest, Body("2027-02-07", "14:00", Guid.CreateVersion7()), HttpStatusCode.UnprocessableEntity, "FIXTURE_VENUE_NOT_FOUND");
        await RefusedAsync(setup, contest, Body("2027-02-07", "14:00", closed), HttpStatusCode.Conflict, "FIXTURE_VENUE_UNAVAILABLE");
        (await EventsAsync(setup.Tenant)).ShouldBeEmpty();
        Items(await ReadAsync(setup, $"/{contest}"), "scheduleVersions").Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_cancelled_edition_and_an_archived_competition_take_no_reschedule()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(setup, contest, Body("2027-02-07", "14:00"), HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await RefusedAsync(setup, contest, Body("2027-02-07", "14:00"), HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");

        var refusals = await AuditEntriesAsync();
        refusals.Select(e => e.ErrorCode).ShouldBe(["FIXTURE_COMPETITION_ARCHIVED", "FIXTURE_EDITION_STATUS_INVALID"], ignoreOrder: true);
        refusals.ShouldAllBe(e => e.EntityId == contest && e.Reason == _reason);
    }

    [Fact]
    public async Task A_competition_manager_reschedules_in_their_competition_alone_and_readers_and_other_tenants_don_t()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var body = Body("2027-02-07", "14:00");
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        var otherEdition = IdOf(await CreateEditionAsync(setup.Owner, other, Edition2027()));
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var elsewhere = await ScopedAsync("grace.atim@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, other);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);

        await RefusedAsync(setup with { Owner = stranger }, contest, body, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        await RefusedAsync(setup with { League = other }, contest, body, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        await RefusedAsync(setup with { League = other, Edition = otherEdition }, contest, body, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        foreach (var denied in new[] { elsewhere, teamManager, viewer })
        {
            await RefusedAsync(setup with { Owner = denied }, contest, body, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        await MovedAsync(setup with { Owner = manager }, contest, body);

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    private static object Body(string date, string time, Guid? venueId = null, bool? reviewed = null) =>
        new { date, time, venueId, reason = _reason, conflictsReviewed = reviewed };

    private static async Task<HttpResponseMessage> PostAsync(Setup setup, Guid contestId, object body, uint? version = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{FixturesPath(setup)}/{contestId}/reschedule") { Content = JsonContent.Create(body) };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await setup.Owner.SendAsync(request, Ct);
    }

    private static async Task<JsonElement> MovedAsync(Setup setup, Guid contestId, object body, uint? version = null)
    {
        using var response = await PostAsync(setup, contestId, body, version);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var fixture = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{fixture.GetProperty("version").GetUInt32()}\"");
        return fixture;
    }

    private static async Task<JsonElement> RefusedAsync(
        Setup setup, Guid contestId, object body, HttpStatusCode status, string code, uint? version = null)
    {
        using var response = await PostAsync(setup, contestId, body, version);
        return await response.ShouldBeProblemAsync(status, code);
    }

    /// <summary>A round robin's fixtures published, a round a week from 6 February 2027 at 14:00, at no venue.</summary>
    private async Task<Setup> PublishedAsync(int entrants, Func<Setup, Task>? prepare = null)
    {
        var setup = await GeneratedAsync(entrants);
        await StartAsync(setup);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        await (prepare?.Invoke(setup) ?? Task.CompletedTask);
        return setup;
    }

    /// <summary>A stored version's whole row.</summary>
    private async Task<string> VersionRowAsync(Setup setup, Guid contestId, int version)
    {
        var row = string.Empty;
        await ExecuteAsync(setup.Tenant, async context => row = await context.Database.SqlQuery<string>(
            $"""SELECT v::text AS "Value" FROM operations.contest_schedule_versions v WHERE contest_id = {contestId} AND version = {version}""")
            .SingleAsync(Ct));
        return row;
    }

    private async Task<List<AuditEntry>> AuditEntriesAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "fixture.reschedule")];
    }

    private async Task<List<OutboxMessage>> EventsAsync(Guid tenantId)
    {
        List<OutboxMessage> messages = [];
        await ExecuteAsync(tenantId, async context => messages = await context.Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.EventName == "ContestRescheduled").OrderBy(m => m.Sequence).ToListAsync(Ct));
        return messages;
    }
}
