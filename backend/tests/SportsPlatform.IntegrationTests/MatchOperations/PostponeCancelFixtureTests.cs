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
using SportsPlatform.Modules.Platform.Domain.Audit;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>POST …/fixtures/{contestId}/postpone</c> and <c>…/cancel</c> (S10 D14), putting a postponed fixture back on (D13) and
/// replacing a cancelled one (D7): each move with its reason, history row, audit entry and event.
/// </summary>
public sealed class PostponeCancelFixtureTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _reason = "The ground is flooded";

    private static readonly string[] _sides = ["home", "away"];

    // Spec T3: every move has its reason, history row, audit entry and event.
    [Fact]
    public async Task A_fixture_is_postponed_put_back_on_and_cancelled_with_each_move_recorded()
    {
        var setup = await PublishedAsync(entrants: 2);
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        var contest = (await ContestsAsync(setup.Tenant))[0];
        await MovedAsync(setup, contest.Id, "reschedule", new { date = "2027-02-06", time = "15:00", venueId = ground, reason = "Later kick-off" });

        // No date anywhere, the venue kept, the last schedule in its versions.
        var postponed = await MovedAsync(setup, contest.Id, "postpone", new { reason = $" {_reason} ", publicNote = " New date soon " });
        Text(postponed, "status").ShouldBe("POSTPONED");
        postponed.GetProperty("schedule").ValueKind.ShouldBe(JsonValueKind.Null);
        Id(postponed.GetProperty("venue")).ShouldBe(ground);
        Items(postponed, "scheduleVersions").Count.ShouldBe(2);
        Items(await ReadAsync(setup, "?from=2027-02-01&to=2027-02-28")).Select(Id).ShouldNotContain(contest.Id);
        var round = Items(await ReadAsync(setup, "/rounds"))[0];
        (round.GetProperty("postponed").GetInt32(), round.GetProperty("undated").GetInt32(), round.GetProperty("firstDay").ValueKind)
            .ShouldBe((1, 0, JsonValueKind.Null));

        // Back on, at the same time and venue.
        var back = await MovedAsync(setup, contest.Id, "reschedule", new { date = "2027-02-06", time = "15:00", venueId = ground, reason = "It has dried out", publicNote = "On after all" });
        Text(back, "status").ShouldBe("NOT_STARTED");
        Items(back, "scheduleVersions").Select(v => (v.GetProperty("version").GetInt32(), Text(v, "reason")))
            .ShouldBe([(3, "It has dried out"), (2, "Later kick-off"), (1, null)]);

        var cancelled = await MovedAsync(setup, contest.Id, "cancel", new { reason = "Both clubs agreed" });
        Text(cancelled.GetProperty("schedule"), "localTime").ShouldBe("15:00");
        Items(cancelled, "statusChanges").Select(c => (Text(c, "from"), Text(c, "to"), Text(c, "reason"), Text(c, "publicNote"))).ShouldBe(
        [
            ("NOT_STARTED", "CANCELLED", "Both clubs agreed", null),
            ("POSTPONED", "NOT_STARTED", "It has dried out", "On after all"),
            ("NOT_STARTED", "POSTPONED", _reason, "New date soon"),
        ]);
        cancelled.GetRawText().ShouldBe((await ReadAsync(setup, $"/{contest.Id}")).GetRawText());

        var messages = (await EventsAsync(setup.Tenant)).Where(m => m.AggregateId == contest.Id).ToList();
        messages.ShouldAllBe(m => !m.Payload.Contains("flooded") && !m.Payload.Contains("dried"));
        var moves = messages.Where(m => m.EventName == "ContestStatusChanged")
            .Select(m => JsonSerializer.Deserialize<ContestStatusChanged.V1>(m.Payload, MessageSerialization.Options)!).ToList();
        moves.Select(m => (m.From, m.To)).ShouldBe(
        [
            (ContestStatus.NotStarted, ContestStatus.Postponed), (ContestStatus.Postponed, ContestStatus.NotStarted),
            (ContestStatus.NotStarted, ContestStatus.Cancelled),
        ]);
        moves.ShouldAllBe(m => m.TenantId == setup.Tenant && m.CompetitionId == setup.League && m.EditionId == setup.Edition && m.ContestId == contest.Id);

        // The reschedule that put it back on tells the last time it had.
        var rescheduled = messages.Where(m => m.EventName == "ContestRescheduled")
            .Select(m => JsonSerializer.Deserialize<ContestRescheduled.V1>(m.Payload, MessageSerialization.Options)!).ToList();
        rescheduled.Select(m => m.Version).ShouldBe([2, 3]);
        (rescheduled[1].OldStartsAt, rescheduled[1].OldVenueId).ShouldBe((rescheduled[0].NewStartsAt, ground));

        (await AuditEntriesAsync()).Select(e => (e.ActionCode, e.EntityId, e.Outcome, e.Reason)).ShouldBe(
            [
                ("fixture.reschedule", contest.Id, AuditOutcome.Success, "Later kick-off"),
                ("contest.postpone", contest.Id, AuditOutcome.Success, _reason),
                ("fixture.reschedule", contest.Id, AuditOutcome.Success, "It has dried out"),
                ("contest.cancel", contest.Id, AuditOutcome.Success, "Both clubs agreed"),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Moves_that_aren_t_allowed_change_nothing_and_are_audited()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await RefusedAsync(setup, contests[0].Id, "postpone", HttpStatusCode.Conflict, "FIXTURE_PUBLICATION_INVALID");
        await RefusedAsync(setup, contests[0].Id, "cancel", HttpStatusCode.Conflict, "FIXTURE_PUBLICATION_INVALID");
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        await MovedAsync(setup, contests[0].Id, "postpone", new { reason = _reason });
        await RefusedAsync(setup, contests[0].Id, "postpone", HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");

        // Postponed, then cancelled: still without a date.
        (await MovedAsync(setup, contests[0].Id, "cancel", new { reason = _reason })).GetProperty("schedule").ValueKind.ShouldBe(JsonValueKind.Null);
        await RefusedAsync(setup, contests[0].Id, "postpone", HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        await RefusedAsync(setup, contests[0].Id, "cancel", HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        Items(await ReadAsync(setup, $"/{contests[0].Id}"), "statusChanges").Count.ShouldBe(2);

        var version = (await ReadAsync(setup, $"/{contests[1].Id}")).GetProperty("version").GetUInt32();
        await RefusedAsync(setup, contests[1].Id, "cancel", HttpStatusCode.Conflict, "CONTEST_CONCURRENCY_CONFLICT", version: version + 1);
        await RefusedAsync(setup, contests[1].Id, "cancel", HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", new { });
        await RefusedAsync(setup, contests[1].Id, "cancel", HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", new { reason = _reason, publicNote = new string('x', 201) });
        await RefusedAsync(setup, contests[1].Id, "cancel", HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", new { reason = _reason, why = "x" });
        await RefusedAsync(setup, Guid.CreateVersion7(), "cancel", HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        Text(await ReadAsync(setup, $"/{contests[1].Id}"), "status").ShouldBe("NOT_STARTED");

        (await AuditEntriesAsync()).Where(e => e.ErrorCode == "CONTEST_STATUS_INVALID").Select(e => (e.ActionCode, e.EntityId, e.Reason)).ShouldBe(
            [("contest.postpone", contests[0].Id, _reason), ("contest.postpone", contests[0].Id, _reason), ("contest.cancel", contests[0].Id, _reason)],
            ignoreOrder: true);
    }

    [Fact]
    public async Task A_postponed_fixture_clashes_with_none_and_going_back_on_checks_again()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        await MovedAsync(setup, contests[0].Id, "postpone", new { reason = _reason });
        await MovedAsync(setup, contests[1].Id, "reschedule", new { date = "2027-02-06", time = "14:00", reason = "Takes the free day" });

        var refused = await RefusedAsync(
            setup, contests[0].Id, "reschedule", HttpStatusCode.Conflict, "FIXTURE_CONFLICT", new { date = "2027-02-06", time = "14:00", reason = _reason });

        Conflicts(Items(refused, "conflicts")[0]).ShouldBe([("ENTRANT_OVERLAP", "REFUSE", contests[1].Id)]);
        Text(await ReadAsync(setup, $"/{contests[0].Id}"), "status").ShouldBe("POSTPONED");
    }

    // D7: the pairing's sides, place and draw; one that can be deleted while a draft, and again replaced.
    [Fact]
    public async Task A_cancelled_fixture_s_pairing_takes_one_replacement_at_a_time()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contest = (await ContestsAsync(setup.Tenant))[1];
        await ReplaceRefusedAsync(setup, contest.PairingId, HttpStatusCode.Conflict, "FIXTURE_PAIRING_IN_USE");
        await MovedAsync(setup, contest.Id, "postpone", new { reason = _reason });
        await ReplaceRefusedAsync(setup, contest.PairingId, HttpStatusCode.Conflict, "FIXTURE_PAIRING_IN_USE");
        await ReplaceRefusedAsync(setup, Guid.CreateVersion7(), HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND");
        var cancelled = await MovedAsync(setup, contest.Id, "cancel", new { reason = _reason });

        // The admin reads give what a replacement is asked by.
        cancelled.GetProperty("pairingId").GetGuid().ShouldBe(contest.PairingId!.Value);
        Items(await ReadAsync(setup, "?status=CANCELLED")).ShouldHaveSingleItem().GetProperty("pairingId").GetGuid().ShouldBe(contest.PairingId.Value);

        // Two at once: the second finds the first's draft.
        var answers = await Task.WhenAll(ReplaceAsync(setup, contest.PairingId), ReplaceAsync(setup, contest.PairingId));
        answers.Select(a => a.StatusCode).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], ignoreOrder: true);
        var made = await answers.Single(a => a.StatusCode == HttpStatusCode.Created).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Array.ForEach(answers, a => a.Dispose());

        (Text(made, "source"), Text(made, "publication"), Text(made, "pairingCode"), made.GetProperty("sequence").GetInt32())
            .ShouldBe(("MANUAL", "DRAFT", contest.PairingCode, contest.Sequence));
        made.GetProperty("schedule").ValueKind.ShouldBe(JsonValueKind.Null);
        made.GetProperty("structureChanged").GetBoolean().ShouldBeFalse();
        _sides.Select(side => made.GetProperty(side).GetProperty("registrationId").GetGuid())
            .ShouldBe(contest.Participants.OrderBy(p => p.Side).Select(p => p.RegistrationId!.Value));

        var entries = (await AuditEntriesAsync()).Where(e => e.ActionCode == "fixture.create").ToList();
        entries.ShouldAllBe(e => e.Metadata!.Contains("pairingId"));
        entries.Where(e => e.Outcome == AuditOutcome.Success).Select(e => (e.EntityType, e.EntityId)).ShouldBe([("Contest", Id(made))]);
        entries.Count(e => e.Outcome != AuditOutcome.Success && e.EntityId == setup.Edition).ShouldBe(4);

        // Generating brings none back, deleting it allows another, and that one is published as any draft.
        (await setup.Owner.DeleteAsync($"{FixturesPath(setup)}/{Id(made)}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GenerateAsync(setup)).GetProperty("created").GetInt32().ShouldBe(0);
        using var again = await ReplaceAsync(setup, contest.PairingId);
        var second = Id(await again.Content.ReadFromJsonAsync<JsonElement>(Ct));
        await ScheduleAsync(setup, second, "2027-03-27", "14:00");
        (await PostOkAsync(setup.Owner, PublishPath(setup), new { })).GetProperty("published").GetInt32().ShouldBe(1);
        await ReplaceRefusedAsync(setup, contest.PairingId, HttpStatusCode.Conflict, "FIXTURE_PAIRING_IN_USE");
    }

    [Fact]
    public async Task A_bracket_s_cancelled_slot_is_replaced_and_a_bye_and_an_ungenerated_pairing_aren_t()
    {
        var setup = await SetUpAsync(entrants: 3, knockout: true);
        var r = setup.Registrations;
        await PublishAsync(setup, new { order = new Guid?[] { r[0], null, r[1], r[2] } });
        var pairings = (await StructureAsync(setup)).Stages[0].Rounds.SelectMany(round => round.Pairings).ToList();
        await ReplaceRefusedAsync(setup, pairings.First(p => p.IsBye).PairingId, HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND");
        await ReplaceRefusedAsync(setup, pairings.First(p => !p.IsBye).PairingId, HttpStatusCode.Conflict, "FIXTURE_PAIRING_IN_USE");
        await GenerateAsync(setup);
        await StartAsync(setup);
        var final = (await ContestsAsync(setup.Tenant))[^1];
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        await MovedAsync(setup, final.Id, "cancel", new { reason = _reason });

        using var response = await ReplaceAsync(setup, final.PairingId);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var made = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        _sides.Select(side => Text(made.GetProperty(side), "sourcePairingCode"))
            .ShouldBe(final.Participants.OrderBy(p => p.Side).Select(p => p.SourcePairingCode));
    }

    [Fact]
    public async Task An_archived_competition_and_a_cancelled_edition_take_no_move()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(setup, contest, "postpone", HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await RefusedAsync(setup, contest, "cancel", HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
    }

    [Fact]
    public async Task A_competition_manager_moves_fixtures_in_their_competition_alone_and_readers_and_other_tenants_don_t()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var elsewhere = await ScopedAsync("grace.atim@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, other);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);

        foreach (var move in new[] { "postpone", "cancel" })
        {
            await RefusedAsync(setup with { Owner = stranger }, contest, move, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
            await RefusedAsync(setup with { League = other }, contest, move, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
            foreach (var denied in new[] { elsewhere, teamManager, viewer })
            {
                await RefusedAsync(setup with { Owner = denied }, contest, move, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            }

            await MovedAsync(setup with { Owner = manager }, contest, move, new { reason = _reason });
        }

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    private static Task<HttpResponseMessage> ReplaceAsync(Setup setup, Guid? pairingId) =>
        setup.Owner.PostAsJsonAsync(FixturesPath(setup), new { pairingId }, Ct);

    private static async Task ReplaceRefusedAsync(Setup setup, Guid? pairingId, HttpStatusCode status, string code)
    {
        using var response = await ReplaceAsync(setup, pairingId);
        await response.ShouldBeProblemAsync(status, code);
    }

    private static async Task<JsonElement> MovedAsync(Setup setup, Guid contestId, string move, object body)
    {
        using var response = await setup.Owner.PostAsJsonAsync($"{FixturesPath(setup)}/{contestId}/{move}", body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var fixture = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{fixture.GetProperty("version").GetUInt32()}\"");
        return fixture;
    }

    private static async Task<JsonElement> RefusedAsync(
        Setup setup, Guid contestId, string move, HttpStatusCode status, string code, object? body = null, uint? version = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{FixturesPath(setup)}/{contestId}/{move}")
        {
            Content = JsonContent.Create(body ?? new { reason = _reason }),
        };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        using var response = await setup.Owner.SendAsync(request, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    private async Task<List<AuditEntry>> AuditEntriesAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode is "contest.postpone" or "contest.cancel" or "fixture.reschedule" or "fixture.create")];
    }

    private async Task<List<OutboxMessage>> EventsAsync(Guid tenantId)
    {
        List<OutboxMessage> messages = [];
        await ExecuteAsync(tenantId, async context => messages = await context.Set<OutboxMessage>().AsNoTracking()
            .OrderBy(m => m.Sequence).ToListAsync(Ct));
        return messages;
    }
}
