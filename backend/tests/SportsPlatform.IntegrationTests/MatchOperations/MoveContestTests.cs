using System.Net;
using System.Net.Http.Headers;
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
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Platform.Domain.Audit;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>The moves beside the start (S11-T5c; D13, D14, D18, D19).</summary>
public sealed class MoveContestTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    private const string _reason = "Lightning over the ground";

    private static readonly string[] _statuses =
        ["NOT_STARTED", "DELAYED", "LIVE", "INTERRUPTED", "SUSPENDED", "POSTPONED", "ABANDONED", "ENDED", "CLOSED", "CANCELLED"];

    private static readonly string[] _withoutReason = ["resume", "end"];

    // docs/domain/state-machines.md; what starts a contest is StartContestTests'.
    private static readonly Dictionary<string, (string To, string[] From)> _moves = new()
    {
        ["delay"] = ("DELAYED", ["NOT_STARTED"]),
        ["interrupt"] = ("INTERRUPTED", ["LIVE"]),
        ["resume"] = ("LIVE", ["INTERRUPTED", "SUSPENDED"]),
        ["suspend"] = ("SUSPENDED", ["INTERRUPTED"]),
        ["abandon"] = ("ABANDONED", ["LIVE", "INTERRUPTED", "SUSPENDED"]),
        ["end"] = ("ENDED", ["LIVE"]),
        ["reopen"] = ("LIVE", ["ENDED"]),
        ["postpone"] = ("POSTPONED", ["NOT_STARTED", "DELAYED"]),
        ["cancel"] = ("CANCELLED", ["NOT_STARTED", "DELAYED", "POSTPONED"]),
    };

    [Theory]
    [InlineData("delay")]
    [InlineData("interrupt")]
    [InlineData("resume")]
    [InlineData("suspend")]
    [InlineData("abandon")]
    [InlineData("end")]
    [InlineData("reopen")]
    [InlineData("postpone")]
    [InlineData("cancel")]
    public async Task Each_status_takes_its_own_moves_with_their_records_and_no_other(string move)
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (to, allowed) = _moves[move];
        var moved = new List<(Guid Contest, string From)>();
        var refused = new List<Guid>();

        foreach (var (index, from) in _statuses.Index())
        {
            var contest = contests[index].Id;
            await PutInAsync(setup, contest, from);
            var before = await ContestAsync(setup, contest);
            if (allowed.Contains(from))
            {
                Text(await MovedAsync(setup.Owner, MovePath(setup, contest, move), move), "status").ShouldBe(to, $"{move} from {from}");
                moved.Add((contest, from));
            }
            else
            {
                await MoveRefusedAsync(setup.Owner, MovePath(setup, contest, move), move, HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
                (await ContestAsync(setup, contest)).GetRawText().ShouldBe(before.GetRawText(), $"{move} from {from}");
                refused.Add(contest);
            }
        }

        var reason = _withoutReason.Contains(move) ? null : _reason;
        var changes = await InTenantAsync(setup.Tenant, context => context.Set<ContestStatusChange>().AsNoTracking().ToListAsync(Ct));
        changes.Select(c => (c.ContestId, c.Reason)).ShouldBe(moved.Select(m => (m.Contest, reason)), ignoreOrder: true);
        (await InTenantAsync(
                setup.Tenant,
                context => context.Set<OutboxMessage>().Where(m => m.EventName == "ContestStatusChanged").Select(m => m.AggregateId).ToListAsync(Ct)))
            .ShouldBe(moved.Select(m => m.Contest), ignoreOrder: true);

        var audit = await AuditOfAsync($"contest.{move}");
        audit.ShouldAllBe(e => e.EntityType == "Contest" && e.Reason == reason);
        audit.Where(e => e.Outcome == AuditOutcome.Success).Select(e => e.EntityId).ShouldBe(moved.Select(m => (Guid?)m.Contest), ignoreOrder: true);
        audit.Where(e => e.ErrorCode == "CONTEST_STATUS_INVALID").Select(e => e.EntityId).ShouldBe(refused.Select(c => (Guid?)c), ignoreOrder: true);
        foreach (var (contest, from) in moved)
        {
            using var metadata = JsonDocument.Parse(audit.Single(e => e.EntityId == contest).Metadata!);
            (Text(metadata.RootElement, "from"), Text(metadata.RootElement, "to")).ShouldBe((from, to));
        }
    }

    [Fact]
    public async Task A_match_that_stops_goes_on_and_ends_and_one_ended_by_mistake_is_played_on()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await PutInAsync(setup, contest, "LIVE");
        var started = await ContestAsync(setup, contest);

        // From an older read, nothing moves; from the last one, it does.
        await MoveRefusedAsync(
            setup.Owner, MovePath(setup, contest, "interrupt"), "interrupt", HttpStatusCode.Conflict, "CONTEST_CONCURRENCY_CONFLICT", VersionOf(started) + 1);
        using (var request = MoveRequest(MovePath(setup, contest, "interrupt"), "interrupt", VersionOf(started), " Back in 30 minutes "))
        {
            using var response = await setup.Owner.SendAsync(request, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            var interrupted = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{VersionOf(interrupted)}\"");
            interrupted.GetRawText().ShouldBe((await ContestAsync(setup, contest)).GetRawText());
            var change = Items(interrupted, "statusChanges").ShouldHaveSingleItem();
            (Text(change, "from"), Text(change, "to"), Text(change, "reason"), Text(change, "publicNote"), Text(change, "actorKind"))
                .ShouldBe(("LIVE", "INTERRUPTED", _reason, "Back in 30 minutes", "USER"));
        }

        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await MovedAsync(setup.Owner, MovePath(setup, contest, "resume"), "resume");
        App.Clock.SetUtcNow(DateTimeOffset.UtcNow.AddHours(1));
        var endsAt = App.Clock.GetUtcNow();
        var ended = await MovedAsync(setup.Owner, MovePath(setup, contest, "end"), "end");
        ended.GetProperty("endedAt").GetDateTimeOffset().ShouldBe(endsAt, TimeSpan.FromMilliseconds(1));

        App.Clock.Advance(TimeSpan.FromMinutes(1));
        var reopened = await MovedAsync(setup.Owner, MovePath(setup, contest, "reopen"), "reopen");
        reopened.GetProperty("endedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        foreach (var name in new[] { "startedAt", "rulesVersion", "coverage" })
        {
            reopened.GetProperty(name).GetRawText().ShouldBe(started.GetProperty(name).GetRawText());
        }

        Items(reopened, "statusChanges").Select(c => Text(c, "to")).ShouldBe(["LIVE", "ENDED", "LIVE", "INTERRUPTED"]);
    }

    [Fact]
    public async Task A_delayed_match_keeps_its_schedule_and_waits_for_its_checks_as_before()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var before = await ContestAsync(setup, contest);

        var delayed = await MovedAsync(setup.Owner, MovePath(setup, contest, "delay"), "delay");

        delayed.GetProperty("schedule").GetRawText().ShouldBe(before.GetProperty("schedule").GetRawText());
        delayed.GetProperty("readiness").GetRawText().ShouldBe(before.GetProperty("readiness").GetRawText());

        // D13: another time only once it is postponed.
        using var rescheduled = await setup.Owner.PostAsJsonAsync(
            $"{FixturesPath(setup)}/{contest}/reschedule", new { date = "2027-02-07", time = "15:00", reason = _reason, conflictsReviewed = true }, Ct);
        await rescheduled.ShouldBeProblemAsync(HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
    }

    [Fact]
    public async Task A_past_match_entered_by_hand_is_not_reopened()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await SetStatusAsync(setup, contest, "ENDED");

        await MoveRefusedAsync(setup.Owner, MovePath(setup, contest, "reopen"), "reopen", HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
    }

    [Fact]
    public async Task A_reason_is_asked_for_and_kept_within_its_limits()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await PutInAsync(setup, contest, "LIVE");
        object[] bodies = [new { }, new { reason = " " }, new { reason = new string('x', 501) }, new { reason = _reason, publicNote = new string('x', 201) }, new { reason = _reason, why = "x" }];

        foreach (var body in bodies)
        {
            using var response = await setup.Owner.PostAsJsonAsync(MovePath(setup, contest, "interrupt"), body, Ct);
            await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        }

        Text(await ContestAsync(setup, contest), "status").ShouldBe("LIVE");
    }

    // D19: the scorer runs their own match; putting it off, stopping it for good and taking it back are the managers'.
    [Fact]
    public async Task A_scorer_runs_their_own_match_and_only_managers_suspend_abandon_and_reopen()
    {
        var setup = await GeneratedAsync(entrants: 4);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = contests.Take(2).Select(c => c.Id).ToArray() });
        var (contest, second, draft) = (contests[0].Id, contests[1].Id, contests[2].Id);
        using var scorer = await MemberAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, contest);
        using var manager = await MemberAsync(setup, "moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var viewer = await MemberAsync(setup, "ruth.akello@kmsa.example", IdentityRoles.Viewer, AssignmentScope.Tenant);
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        foreach (var move in _moves.Keys.Except(["postpone", "cancel"]))
        {
            await MoveRefusedAsync(viewer, MovePath(setup, contest, move), move, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await MoveRefusedAsync(scorer, MovePath(setup, second, move), move, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await MoveRefusedAsync(stranger, MovePath(setup, contest, move), move, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
            await MoveRefusedAsync(setup.Owner, MovePath(setup, draft, move), move, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        }

        await MovedAsync(scorer, MovePath(setup, contest, "delay"), "delay");

        // The plan gates the start alone: what was started can finish after a change of plan.
        await SetLiveScoringAsync(setup, on: false);
        await PutInAsync(setup, contest, "LIVE");
        await MovedAsync(scorer, MovePath(setup, contest, "interrupt"), "interrupt");
        await MoveRefusedAsync(scorer, MovePath(setup, contest, "suspend"), "suspend", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await MoveRefusedAsync(scorer, MovePath(setup, contest, "abandon"), "abandon", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await MovedAsync(manager, MovePath(setup, contest, "suspend"), "suspend");
        await MovedAsync(scorer, MovePath(setup, contest, "resume"), "resume");
        await MovedAsync(scorer, MovePath(setup, contest, "end"), "end");
        await MoveRefusedAsync(scorer, MovePath(setup, contest, "reopen"), "reopen", HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await MovedAsync(manager, MovePath(setup, contest, "reopen"), "reopen");
        await MovedAsync(manager, MovePath(setup, contest, "abandon"), "abandon");
    }

    [Fact]
    public async Task An_archived_competition_s_match_finishes_and_a_cancelled_edition_s_takes_no_move()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (live, waiting, interrupted, ended) = (contests[0].Id, contests[1].Id, contests[2].Id, contests[3].Id);
        await PutInAsync(setup, live, "LIVE");
        await PutInAsync(setup, interrupted, "INTERRUPTED");
        await PutInAsync(setup, ended, "ENDED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");

        foreach (var move in new[] { "interrupt", "suspend", "resume", "end" })
        {
            await MovedAsync(setup.Owner, MovePath(setup, live, move), move);
        }

        await MovedAsync(setup.Owner, MovePath(setup, interrupted, "abandon"), "abandon");
        await MoveRefusedAsync(setup.Owner, MovePath(setup, live, "reopen"), "reopen", HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveRefusedAsync(setup.Owner, MovePath(setup, waiting, "delay"), "delay", HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");

        // Before the cancellation reaches the contests and after it; what had ended stays so.
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await PutInAsync(setup, interrupted, "INTERRUPTED");
        await PostOkAsync(setup.Owner, $"{EditionPath(setup.League, setup.Edition)}/cancel", new { reason = "Not held this year" });
        foreach (var (contest, move) in new[]
                 {
                     (waiting, "delay"), (interrupted, "resume"), (interrupted, "suspend"), (interrupted, "abandon"), (interrupted, "interrupt"),
                     (interrupted, "end"), (ended, "reopen"),
                 })
        {
            await MoveRefusedAsync(setup.Owner, MovePath(setup, contest, move), move, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
        }

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        await MoveRefusedAsync(setup.Owner, MovePath(setup, ended, "reopen"), "reopen", HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
        Text(await ContestAsync(setup, ended), "status").ShouldBe("ENDED");
    }

    // D18, Q96.
    [Fact]
    public async Task On_a_read_only_tenant_a_match_that_has_started_finishes_and_none_starts()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (live, waiting, stopped) = (contests[0].Id, contests[1].Id, contests[2].Id);
        await PutInAsync(setup, live, "LIVE");
        await PutInAsync(setup, stopped, "LIVE");

        // The subscription is long over.
        App.Clock.SetUtcNow(new DateTimeOffset(2028, 6, 1, 9, 0, 0, TimeSpan.Zero));
        foreach (var move in new[] { "interrupt", "suspend", "resume", "end" })
        {
            await MovedAsync(setup.Owner, MovePath(setup, live, move), move);
        }

        await MovedAsync(setup.Owner, MovePath(setup, stopped, "abandon"), "abandon");
        await MoveRefusedAsync(setup.Owner, MovePath(setup, live, "reopen"), "reopen", HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
        foreach (var move in new[] { "delay", "postpone", "cancel" })
        {
            await MoveRefusedAsync(setup.Owner, MovePath(setup, waiting, move), move, HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
        }

        using var start = await setup.Owner.PostAsync(MovePath(setup, waiting, "start"), null, Ct);
        await start.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
    }

    // D14: both wait on the contest's row before reading it, so the second is judged by the status the first committed. Without
    // If-Match, whose refusal would hide a read made before the lock.
    [Theory]
    [InlineData("LIVE", "end", "interrupt")]
    [InlineData("LIVE", "end", "end")]
    [InlineData("NOT_STARTED", "delay", "delay")]
    public async Task Of_two_moves_at_once_that_exclude_each_other_the_first_counts(string status, string first, string second)
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await PutInAsync(setup, contest, status);

        HttpResponseMessage[] answers = [];
        await ExecuteAsync(setup.Tenant, async holding =>
        {
            await using var held = await holding.Database.BeginTransactionAsync(Ct);
            await holding.Database.ExecuteSqlAsync($"SELECT 1 FROM operations.contests WHERE id = {contest} FOR UPDATE", Ct);
            Task<HttpResponseMessage>[] running =
            [
                setup.Owner.SendAsync(MoveRequest(MovePath(setup, contest, first), first), Ct),
                setup.Owner.SendAsync(MoveRequest(MovePath(setup, contest, second), second), Ct),
            ];
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (await WaitingOnRowsAsync(holding) < running.Length)
            {
                running.ShouldAllBe(request => !request.IsCompleted, "A request finished without waiting for the contest's row.");
                DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The requests never both waited on the contest's row.");
                await holding.Database.ExecuteSqlAsync($"SELECT pg_stat_clear_snapshot()", Ct);
                await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
            }

            await held.CommitAsync(Ct);
            answers = await Task.WhenAll(running);
        });

        answers.Count(a => a.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        await answers.Single(a => a.StatusCode != HttpStatusCode.OK).ShouldBeProblemAsync(HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        (await InTenantAsync(setup.Tenant, context => context.Set<ContestStatusChange>().CountAsync(Ct))).ShouldBe(1);
        Array.ForEach(answers, a => a.Dispose());
    }

    /// <summary>S10's two moves stay at the fixture's address, the others are the contest's.</summary>
    private static string MovePath(Setup setup, Guid contest, string move) =>
        move is "postpone" or "cancel" ? $"{FixturesPath(setup)}/{contest}/{move}" : $"/api/admin/v1/contests/{contest}/{move}";

    private static HttpRequestMessage MoveRequest(string path, string move, uint? version = null, string? publicNote = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (!_withoutReason.Contains(move))
        {
            request.Content = JsonContent.Create(new { reason = _reason, publicNote });
        }

        if (version is { } read)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{read}\""));
        }

        return request;
    }

    private static async Task<JsonElement> MovedAsync(HttpClient client, string path, string move)
    {
        using var request = MoveRequest(path, move);
        using var response = await client.SendAsync(request, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{path}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task MoveRefusedAsync(
        HttpClient client, string path, string move, HttpStatusCode status, string code, uint? version = null)
    {
        using var request = MoveRequest(path, move, version);
        using var response = await client.SendAsync(request, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }

    /// <summary>Gives a published contest <paramref name="status"/>; one that has ended was started, unlike a past one entered by hand.</summary>
    private async Task PutInAsync(Setup setup, Guid contest, string status)
    {
        await SetStatusAsync(setup, contest, status);
        if (status == "ENDED")
        {
            await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
                $"UPDATE operations.contests SET started_at = now(), ended_at = now(), rules_version = 1, coverage = 'STANDARD' WHERE id = {contest}", Ct));
        }
    }

    private async Task<List<AuditEntry>> AuditOfAsync(string action)
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == action)];
    }
}
