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
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Platform.Domain.Audit;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>POST …/fixtures/publish</c> (S10 D12): which drafts it takes, what stops it, its conflicts under the lock, and the
/// first schedule version, event and audit entry it leaves.
/// </summary>
public sealed class PublishFixturesTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    [Fact]
    public async Task A_published_fixture_has_version_1_and_takes_no_direct_change()
    {
        var setup = await StartedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00", ground);
        await ScheduleAsync(setup, contests[1].Id, "2027-02-13", "16:00");
        Items(await ReadAsync(setup, $"/{contests[0].Id}"), "scheduleVersions").ShouldBeEmpty();

        // A venue isn't needed.
        var answer = await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        (Published(answer), Items(answer, "withRemovedEntrant").Count).ShouldBe((2, 0));

        var read = await ReadAsync(setup, $"/{contests[0].Id}");
        (Text(read, "publication"), Text(read, "status")).ShouldBe(("PUBLISHED", "NOT_STARTED"));
        var version = Items(read, "scheduleVersions").ShouldHaveSingleItem();
        version.GetProperty("version").GetInt32().ShouldBe(1);
        version.GetProperty("schedule").GetRawText().ShouldBe(read.GetProperty("schedule").GetRawText());
        version.GetProperty("venue").GetRawText().ShouldBe(read.GetProperty("venue").GetRawText());
        (Text(version, "reason"), Text(version, "publicNote"), Text(version, "actorKind")).ShouldBe((null, null, "USER"));
        Items(await ReadAsync(setup, $"/{contests[1].Id}"), "scheduleVersions").ShouldHaveSingleItem()
            .GetProperty("venue").ValueKind.ShouldBe(JsonValueKind.Null);

        using (var schedule = await setup.Owner.PutAsJsonAsync(SchedulePath(setup, contests[0].Id), new { date = "2027-02-07", time = "14:00" }, Ct))
        {
            await schedule.ShouldBeProblemAsync(HttpStatusCode.Conflict, "FIXTURE_PUBLICATION_INVALID");
        }

        // Once: one event for them all, one audit entry, and nothing the second time.
        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { })).ShouldBe(0);
        var message = (await EventsAsync(setup.Tenant)).ShouldHaveSingleItem();
        (message.AggregateType, message.AggregateId).ShouldBe(("Edition", setup.Edition));
        var payload = JsonSerializer.Deserialize<FixturesPublished.V1>(message.Payload, MessageSerialization.Options)!;
        (payload.TenantId, payload.CompetitionId, payload.EditionId).ShouldBe((setup.Tenant, setup.League, setup.Edition));
        payload.ContestIds.ShouldBe([contests[0].Id, contests[1].Id]);

        var entries = await AuditEntriesAsync(setup);
        entries.Select(e => (e.Outcome, e.ErrorCode)).ShouldBe([(AuditOutcome.Success, null), (AuditOutcome.Success, null)]);
        entries.Select(e => JsonDocument.Parse(e.Metadata!).RootElement.GetProperty("published").GetInt32()).ShouldBe([2, 0], ignoreOrder: true);
    }

    [Fact]
    public async Task A_round_a_stage_or_named_fixtures_are_published_and_the_rest_stay_drafts()
    {
        var setup = await StartedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        var stage = contests[0].StageId;

        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { contests[0].Id } })).ShouldBe(1);
        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { stageId = stage, roundIds = new[] { contests[0].RoundId } })).ShouldBe(1);
        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { roundIds = new[] { contests[2].RoundId } })).ShouldBe(2);
        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { roundIds = new[] { contests[2].RoundId } })).ShouldBe(0);
        (await PublishedIdsAsync(setup)).ShouldBe(contests.Take(4).Select(c => c.Id), ignoreOrder: true);

        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { stageId = stage })).ShouldBe(8);
    }

    [Fact]
    public async Task What_isn_t_the_edition_s_or_is_already_published_is_refused_whole()
    {
        var setup = await StartedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        var published = contests[0].Id;
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { published } });
        var unknown = Guid.CreateVersion7();

        await RefusedAsync(setup, new { contestIds = new[] { contests[1].Id, published } }, HttpStatusCode.Conflict, "FIXTURE_PUBLICATION_INVALID");
        await RefusedAsync(setup, new { contestIds = new[] { contests[1].Id, unknown } }, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(setup, new { stageId = unknown }, HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND");
        await RefusedAsync(setup, new { roundIds = new[] { contests[1].RoundId, unknown } }, HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND");
        await RefusedAsync(
            setup, new { stageId = contests[1].StageId, contestIds = new[] { contests[1].Id } }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        await RefusedAsync(setup, new { contestIds = Array.Empty<Guid>() }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        await RefusedAsync(setup, new { fixtures = "all" }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");

        (await PublishedIdsAsync(setup)).ShouldBe([published]);
    }

    [Fact]
    public async Task An_undated_fixture_stops_the_publish_and_is_listed()
    {
        var setup = await StartedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00");

        var problem = await RefusedAsync(setup, new { }, HttpStatusCode.UnprocessableEntity, "FIXTURE_NOT_SCHEDULED");
        Items(problem, "fixtures").Select(id => id.GetGuid()).ShouldBe([contests[1].Id]);
        (await PublishedIdsAsync(setup)).ShouldBeEmpty();
        var refusal = (await AuditEntriesAsync(setup)).ShouldHaveSingleItem();
        refusal.ErrorCode.ShouldBe("FIXTURE_NOT_SCHEDULED");
        refusal.Outcome.ShouldNotBe(AuditOutcome.Success);
    }

    [Fact]
    public async Task Drafts_naming_a_removed_entrant_are_left_out_and_listed()
    {
        var setup = await StartedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await DecideAsync(setup.Owner, setup.League, setup.Edition, setup.Registrations[0], "withdraw");
        var theirs = contests.Where(c => c.Participants.Any(p => p.RegistrationId == setup.Registrations[0])).Select(c => c.Id).ToList();

        var answer = await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        Published(answer).ShouldBe(6);
        Items(answer, "withRemovedEntrant").Select(id => id.GetGuid()).ShouldBe(theirs);
        (await PublishedIdsAsync(setup)).ShouldBe(contests.Select(c => c.Id).Except(theirs), ignoreOrder: true);
    }

    [Fact]
    public async Task A_refused_clash_stops_the_publish_and_a_warning_waits_for_its_review()
    {
        var setup = await StartedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        await ScheduleAsync(setup, contests[0].Id, "2027-02-06", "14:00", ground);
        await ScheduleAsync(setup, contests[1].Id, "2027-02-06", "14:00", ground);
        await ScheduleAsync(setup, contests[2].Id, "2027-02-06", "15:00");

        // The third shares a team with each of the first round's: REFUSE, whatever is reviewed. Nothing is published.
        var refused = await RefusedAsync(setup, new { conflictsReviewed = true }, HttpStatusCode.Conflict, "FIXTURE_CONFLICT");
        Items(refused, "conflicts").Select(Id).ShouldBe([contests[0].Id, contests[1].Id, contests[2].Id]);
        Conflicts(Items(refused, "conflicts")[0]).ShouldBe(
            [("ENTRANT_OVERLAP", "REFUSE", contests[2].Id), ("VENUE_OVERLAP", "WARN", contests[1].Id)]);
        (await PublishedIdsAsync(setup)).ShouldBeEmpty();

        // Without it, only the shared ground: the draft left behind doesn't count.
        var firstRound = new[] { contests[0].Id, contests[1].Id };
        foreach (var reviewed in new bool?[] { null, false })
        {
            var warned = await RefusedAsync(
                setup, new { contestIds = firstRound, conflictsReviewed = reviewed }, HttpStatusCode.UnprocessableEntity, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
            Conflicts(Items(warned, "conflicts")[0]).ShouldBe([("VENUE_OVERLAP", "WARN", contests[1].Id)]);
        }

        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = firstRound, conflictsReviewed = true })).ShouldBe(2);

        // Now they are published, they stop the third.
        await RefusedAsync(setup, new { contestIds = new[] { contests[2].Id } }, HttpStatusCode.Conflict, "FIXTURE_CONFLICT");
    }

    [Fact]
    public async Task Another_edition_s_published_fixture_stops_the_publish_and_its_draft_doesn_t()
    {
        var setup = await StartedAsync(entrants: 2);
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var (mine, theirs) = ((await ReadIdsAsync(setup))[0], (await ReadIdsAsync(cup))[0]);
        await ScheduleAsync(setup, mine, "2027-02-06", "14:00");
        await ScheduleAsync(cup, theirs, "2027-02-06", "14:30");

        await PostOkAsync(setup.Owner, PublishPath(cup), new { contestIds = new[] { theirs } });
        var refused = await RefusedAsync(setup, new { contestIds = new[] { mine } }, HttpStatusCode.Conflict, "FIXTURE_CONFLICT");
        var other = Items(Items(refused, "conflicts").ShouldHaveSingleItem(), "conflicts").ShouldHaveSingleItem().GetProperty("other");
        (Id(other), Text(other, "competitionName")).ShouldBe((theirs, "Kampala Metro Cup"));
    }

    // Spec T3: both see no clash without the lock; with it, the second to run finds the first one's.
    [Fact]
    public async Task Two_publishes_at_once_never_book_a_team_twice()
    {
        var setup = await StartedAsync(entrants: 2);
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var (mine, theirs) = ((await ReadIdsAsync(setup))[0], (await ReadIdsAsync(cup))[0]);
        await ScheduleAsync(setup, mine, "2027-02-06", "14:00");
        await ScheduleAsync(cup, theirs, "2027-02-06", "14:30");

        var answers = await Task.WhenAll(
            setup.Owner.PostAsJsonAsync(PublishPath(setup), new { contestIds = new[] { mine } }, Ct),
            setup.Owner.PostAsJsonAsync(PublishPath(cup), new { contestIds = new[] { theirs } }, Ct));

        answers.Select(a => a.StatusCode).ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true);
        await answers.Single(a => a.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, "FIXTURE_CONFLICT");
        (await ContestsAsync(setup.Tenant)).Count(c => c.Publication == FixturePublication.Published).ShouldBe(1);
        Array.ForEach(answers, a => a.Dispose());
    }

    // The same drafts at once: published by one, none left for the other.
    [Fact]
    public async Task The_same_publish_twice_at_once_publishes_once()
    {
        var setup = await StartedAsync(entrants: 4);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));

        var answers = await Task.WhenAll(
            PostOkAsync(setup.Owner, PublishPath(setup), new { }), PostOkAsync(setup.Owner, PublishPath(setup), new { }));

        answers.Select(Published).ShouldBe([12, 0], ignoreOrder: true);
        (await EventsAsync(setup.Tenant)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_knockout_s_slots_are_published_and_a_semi_final_past_its_published_final_warns()
    {
        var setup = await SetUpAsync(entrants: 4, knockout: true);
        await PublishAsync(setup, new { order = setup.Registrations });
        await GenerateAsync(setup);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await ScheduleAsync(setup, contests[0].Id, "2027-02-13", "14:00");
        await ScheduleAsync(setup, contests[1].Id, "2027-02-06", "14:00");
        await ScheduleAsync(setup, contests[2].Id, "2027-02-07", "14:00");

        // The final alone: its semi-finals are drafts left behind.
        Published(await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { contests[2].Id } })).ShouldBe(1);
        Conflicts(await ReadAsync(setup, $"/{contests[0].Id}")).ShouldBe([("BEFORE_FEEDER", "WARN", contests[2].Id)]);
        var warned = await RefusedAsync(setup, new { }, HttpStatusCode.UnprocessableEntity, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
        Items(warned, "conflicts").Select(Id).ShouldBe([contests[0].Id]);
    }

    [Fact]
    public async Task A_draft_or_cancelled_edition_a_reopened_structure_and_another_draw_publish_nothing()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));
        await RefusedAsync(setup, new { }, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");

        await StartAsync(setup);
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        await RefusedAsync(setup, new { }, HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_CHANGED");
        await PublishAsync(setup);
        await RefusedAsync(setup, new { }, HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_CHANGED");

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(setup, new { }, HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await RefusedAsync(setup, new { }, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
        (await PublishedIdsAsync(setup)).ShouldBeEmpty();
        (await EventsAsync(setup.Tenant)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_competition_manager_publishes_in_their_competition_alone_and_readers_and_other_tenants_don_t()
    {
        var setup = await StartedAsync(entrants: 2);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var elsewhere = await ScopedAsync("grace.atim@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, other);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);

        await RefusedAsync(setup with { Owner = stranger }, new { }, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        await RefusedAsync(setup with { League = other }, new { }, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        foreach (var denied in new[] { elsewhere, teamManager, viewer })
        {
            await RefusedAsync(setup with { Owner = denied }, new { }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        Published(await PostOkAsync(manager, PublishPath(setup), new { })).ShouldBe(2);

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    private static int Published(JsonElement answer) => answer.GetProperty("published").GetInt32();

    private static async Task<JsonElement> RefusedAsync(Setup setup, object body, HttpStatusCode status, string code)
    {
        using var response = await setup.Owner.PostAsJsonAsync(PublishPath(setup), body, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    /// <summary>A round robin's generated drafts, the edition in progress.</summary>
    private async Task<Setup> StartedAsync(int entrants)
    {
        var setup = await GeneratedAsync(entrants);
        await StartAsync(setup);
        return setup;
    }

    /// <summary>Dates every contest without a clash: a round a week from the edition's first day.</summary>
    private static async Task PlanAsync(Setup setup, IReadOnlyList<Contest> contests)
    {
        foreach (var contest in contests)
        {
            var day = new DateOnly(2027, 2, 6).AddDays(7 * (contest.RoundNumber - 1));
            await ScheduleAsync(setup, contest.Id, day.ToString("O", System.Globalization.CultureInfo.InvariantCulture), "14:00");
        }
    }

    private static async Task<List<Guid>> ReadIdsAsync(Setup setup) => [.. Items(await ReadAsync(setup)).Select(Id)];

    private async Task<List<Guid>> PublishedIdsAsync(Setup setup) =>
        [.. (await ContestsAsync(setup.Tenant)).Where(c => c.Publication == FixturePublication.Published).Select(c => c.Id)];

    /// <summary>The audit of the edition's publishes.</summary>
    private async Task<List<AuditEntry>> AuditEntriesAsync(Setup setup)
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return
        [
            .. (await AuditTestData.EntriesAsync(App.Services, Ct))
                .Where(e => e.ActionCode == "fixture.publish" && e.EntityType == "Edition" && e.EntityId == setup.Edition),
        ];
    }

    private async Task<List<OutboxMessage>> EventsAsync(Guid tenantId)
    {
        List<OutboxMessage> messages = [];
        await ExecuteAsync(tenantId, async context => messages = await context.Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.EventName == "FixturesPublished").OrderBy(m => m.Sequence).ToListAsync(Ct));
        return messages;
    }
}
