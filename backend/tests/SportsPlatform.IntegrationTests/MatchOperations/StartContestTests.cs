using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Tenancy.Features.Access;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary><c>contest.start</c> (S11-T5b; D11, D12, D14).</summary>
public sealed class StartContestTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    private const string _why = "The council agreed by phone";

    private static readonly string[] _overridable = ["LINEUPS_APPROVED", "OFFICIALS_MINIMUM", "VENUE_SET"];
    private static readonly string[] _statuses = ["LIVE", "INTERRUPTED", "SUSPENDED", "ABANDONED", "ENDED", "CLOSED", "POSTPONED", "CANCELLED"];

    // 13:50 in Kampala on the contests' day, ten minutes before their time.
    private static readonly DateTimeOffset _matchDay = new(2027, 2, 6, 10, 50, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_ready_contest_starts_once_with_its_lineups_locked_and_its_rules_fixed()
    {
        var team = await TeamAsync();
        var (setup, contest) = (team.Side.Setup, team.Contest);
        await AmendAsync(setup, "bench_max", 9);
        await MovedAsync(setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(team.Players))));
        App.Clock.SetUtcNow(_matchDay);

        var problem = await StartRefusedAsync(setup.Owner, contest, HttpStatusCode.Conflict, "CONTEST_NOT_READY");
        var readiness = problem.GetProperty("readiness");
        readiness.GetRawText().ShouldBe((await ContestAsync(setup, contest)).GetProperty("readiness").GetRawText());
        FailedOf(problem).ShouldBe(_overridable);

        await ApproveAwayAsync(setup, contest);
        await AssignAsync(setup, contest, await RefereeAsync(setup));
        await OverrideAsync(setup, contest, "VENUE_SET");
        var before = await ContestAsync(setup, contest);
        (before.GetProperty("startedAt").ValueKind, before.GetProperty("coverage").ValueKind).ShouldBe((JsonValueKind.Null, JsonValueKind.Null));

        // From an older read, it isn't started.
        using (var stale = new HttpRequestMessage(HttpMethod.Post, StartPath(contest)))
        {
            stale.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{VersionOf(before) + 1}\""));
            using var refused = await setup.Owner.SendAsync(stale, Ct);
            await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "CONTEST_CONCURRENCY_CONFLICT");
        }

        using (var request = new HttpRequestMessage(HttpMethod.Post, StartPath(contest)))
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{VersionOf(before)}\""));
            using var response = await setup.Owner.SendAsync(request, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            var started = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{VersionOf(started)}\"");
            started.GetRawText().ShouldBe((await ContestAsync(setup, contest)).GetRawText());
            (Text(started, "status"), started.GetProperty("startedAt").GetDateTimeOffset(), started.GetProperty("rulesVersion").GetInt32(), Text(started, "coverage"))
                .ShouldBe(("LIVE", _matchDay, 2, "STANDARD"));
            started.GetProperty("endedAt").ValueKind.ShouldBe(JsonValueKind.Null);
            started.GetProperty("readiness").ValueKind.ShouldBe(JsonValueKind.Null);
            var move = Items(started, "statusChanges").ShouldHaveSingleItem();
            (Text(move, "from"), Text(move, "to"), Text(move, "reason"), Text(move, "publicNote"), Text(move, "actorKind"))
                .ShouldBe(("NOT_STARTED", "LIVE", null, null, "USER"));
        }

        await StartRefusedAsync(setup.Owner, contest, HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");

        // Both lineups are the ones played now, and a later amendment changes nothing of it.
        foreach (var path in new[] { team.Path, LineupPath(contest, "away") })
        {
            var lineup = await setup.Owner.ReadJsonAsync(path, Ct);
            Text(lineup, "status").ShouldBe("LOCKED");
            await RefusedAsync(setup.Owner, $"{path}/return", new { reason = "Wrong captain", version = VersionOf(lineup) }, HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
            var last = Items(await setup.Owner.ReadJsonAsync($"{path}/history", Ct), "statusChanges")[0];
            (Text(last, "from"), Text(last, "to"), Text(last, "reason")).ShouldBe(("APPROVED", "LOCKED", null));
        }

        App.Clock.Advance(TimeSpan.FromMinutes(5));
        await AmendAsync(setup, "starters", 12);
        var after = await ContestAsync(setup, contest);
        (after.GetProperty("rulesVersion").GetInt32(), Text(after, "coverage")).ShouldBe((2, "STANDARD"));

        (await InTenantAsync(setup.Tenant, context => context.Set<OutboxMessage>().CountAsync(m => m.EventName == "ContestStatusChanged", Ct))).ShouldBe(1);
        var audit = await StartAuditAsync();
        audit.ShouldAllBe(e => e.EntityId == contest && e.EntityType == "Contest");
        audit.Select(e => e.ErrorCode).ShouldBe(["CONTEST_NOT_READY", "CONTEST_CONCURRENCY_CONFLICT", null, "CONTEST_STATUS_INVALID"], ignoreOrder: true);
        var success = audit.Single(e => e.Outcome == AuditOutcome.Success).Metadata!;
        using var metadata = JsonDocument.Parse(success);
        metadata.RootElement.GetProperty("rulesVersion").GetInt32().ShouldBe(2);
        success.ShouldContain("VENUE_SET");
        success.ShouldContain("AWAY");
    }

    // D11: overridden, an unapproved lineup stays as it is, and what needs lineups isn't recorded.
    [Fact]
    public async Task Without_an_approved_lineup_the_coverage_is_basic_and_the_lineup_stays_unlocked()
    {
        var team = await TeamAsync();
        var (setup, contest) = (team.Side.Setup, team.Contest);
        await SavedAsync(setup.Owner, team.Path, Selection(Starters(team.Players)));
        await ApproveAwayAsync(setup, contest);
        await OverrideAsync(setup, contest, _overridable);
        await SetStatusAsync(setup, contest, "DELAYED");

        // The day before, by the clocks at the ground; in UTC it is already late in the evening.
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 5, 20, 59, 0, TimeSpan.Zero));
        await StartRefusedAsync(setup.Owner, contest, HttpStatusCode.Conflict, "CONTEST_START_TOO_EARLY");
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 5, 21, 0, 0, TimeSpan.Zero));
        var started = await StartedAsync(setup.Owner, contest);

        (Text(started, "status"), Text(started, "coverage"), Text(Items(started, "statusChanges")[0], "from")).ShouldBe(("LIVE", "BASIC", "DELAYED"));
        Text(await setup.Owner.ReadJsonAsync(team.Path, Ct), "status").ShouldBe("DRAFT");
        Text(await setup.Owner.ReadJsonAsync(LineupPath(contest, "away"), Ct), "status").ShouldBe("LOCKED");
    }

    // The owner's default: the override's reason is the record of why it was played.
    [Fact]
    public async Task An_approved_lineup_that_is_no_longer_valid_locks_as_it_is_when_overridden()
    {
        var team = await TeamAsync();
        var (setup, contest) = (team.Side.Setup, team.Contest);
        await MovedAsync(setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(team.Players))));
        await ApproveAwayAsync(setup, contest);
        await EndMembershipAsync(team.Side, team.Players[1]);
        await OverrideAsync(setup, contest, _overridable);
        App.Clock.SetUtcNow(_matchDay);

        Text(await StartedAsync(setup.Owner, contest), "coverage").ShouldBe("STANDARD");

        var lineup = await setup.Owner.ReadJsonAsync(team.Path, Ct);
        (Text(lineup, "status"), lineup.GetProperty("revision").GetInt32()).ShouldBe(("LOCKED", 1));
        PeopleOf(lineup, "starters").ShouldContain(team.Players[1]);
    }

    [Fact]
    public async Task A_removed_entrant_and_an_edition_not_in_progress_stop_the_start_whatever_is_overridden()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        await OverrideAsync(setup, contest.Id, _overridable);
        App.Clock.SetUtcNow(_matchDay);

        await SetEditionAsync("REGISTRATION_CLOSED");
        FailedOf(await StartRefusedAsync(setup.Owner, contest.Id, HttpStatusCode.Conflict, "CONTEST_NOT_READY")).ShouldBe(["EDITION_IN_PROGRESS"]);
        await SetEditionAsync("IN_PROGRESS");
        await DecideAsync(
            setup.Owner, setup.League, setup.Edition, contest.Participants[0].RegistrationId!.Value, "disqualify", "Fielded an unregistered player");
        FailedOf(await StartRefusedAsync(setup.Owner, contest.Id, HttpStatusCode.Conflict, "CONTEST_NOT_READY")).ShouldBe(["PARTICIPANTS_CONFIRMED"]);

        Task SetEditionAsync(string status) => ExecuteAsync(
            DatabaseRoles.App,
            $"SELECT set_config('app.tenant_id', '{setup.Tenant}', false); UPDATE competition.editions SET status = '{status}' WHERE id = '{setup.Edition}'");
    }

    [Fact]
    public async Task Only_a_contest_that_is_still_to_start_is_started_and_only_by_those_who_run_it()
    {
        var setup = await GeneratedAsync(entrants: 4);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = contests.Take(10).Select(c => c.Id).ToArray() });
        var (contest, second) = (contests[0].Id, contests[1].Id);
        await OverrideAsync(setup, contest, _overridable);
        await OverrideAsync(setup, second, _overridable);
        App.Clock.SetUtcNow(_matchDay);
        using var scorer = await MemberAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, contest);
        using var viewer = await MemberAsync(setup, "ruth.akello@kmsa.example", IdentityRoles.Viewer, AssignmentScope.Tenant);
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        await StartRefusedAsync(viewer, contest, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await StartRefusedAsync(scorer, second, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await StartRefusedAsync(stranger, contest, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await StartRefusedAsync(setup.Owner, contests[10].Id, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        foreach (var (index, status) in _statuses.Index())
        {
            await PublishContestAsync(setup, contests[index + 2].Id, status);
            await StartRefusedAsync(setup.Owner, contests[index + 2].Id, HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        }

        // D12: gated by the plan as well.
        await SetLiveScoringAsync(setup, on: false);
        await StartRefusedAsync(scorer, contest, HttpStatusCode.Forbidden, "ENTITLEMENT_REQUIRED");
        await SetLiveScoringAsync(setup, on: true);
        Text(await StartedAsync(scorer, contest), "status").ShouldBe("LIVE");

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await StartRefusedAsync(setup.Owner, second, HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
    }

    [Fact]
    public async Task A_cancelled_edition_and_a_read_only_tenant_start_nothing()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await OverrideAsync(setup, contest, _overridable);
        App.Clock.SetUtcNow(_matchDay);

        // Before the edition's cancellation reaches the contests.
        await PostOkAsync(setup.Owner, $"{EditionPath(setup.League, setup.Edition)}/cancel", new { reason = "Too few teams" });
        await StartRefusedAsync(setup.Owner, contest, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");

        // The subscription is long over.
        App.Clock.SetUtcNow(new DateTimeOffset(2028, 6, 1, 9, 0, 0, TimeSpan.Zero));
        await StartRefusedAsync(setup.Owner, contest, HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
    }

    // D14: both wait on the contest's row, so whichever runs second sees what the first committed.
    [Theory]
    [InlineData("cancel")]
    [InlineData("reschedule")]
    [InlineData("start")]
    public async Task A_start_and_another_change_at_once_never_both_succeed(string other)
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        await OverrideAsync(setup, contest, _overridable);
        App.Clock.SetUtcNow(_matchDay);
        Func<Task<HttpResponseMessage>> change = other switch
        {
            "start" => () => setup.Owner.PostAsync(StartPath(contest), null, Ct),
            "cancel" => () => setup.Owner.PostAsJsonAsync($"{FixturesPath(setup)}/{contest}/cancel", new { reason = "Both clubs agreed" }, Ct),
            _ => () => setup.Owner.PostAsJsonAsync(
                $"{FixturesPath(setup)}/{contest}/reschedule",
                new { date = "2027-02-07", time = "15:00", reason = "The ground is shared", conflictsReviewed = true }, Ct),
        };

        HttpResponseMessage[] answers = [];
        await ExecuteAsync(setup.Tenant, async holding =>
        {
            await using var held = await holding.Database.BeginTransactionAsync(Ct);
            await holding.Database.ExecuteSqlAsync($"SELECT 1 FROM operations.contests WHERE id = {contest} FOR UPDATE", Ct);
            Task<HttpResponseMessage>[] running = [setup.Owner.PostAsync(StartPath(contest), null, Ct), change()];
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

        // Rescheduled to another day, it is too early to start and its overrides have ended: refused either way.
        answers.Count(a => a.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        answers.Count(a => a.StatusCode == HttpStatusCode.Conflict).ShouldBe(1);
        (await InTenantAsync(setup.Tenant, context => context.Set<ContestStatusChange>().CountAsync(Ct)))
            .ShouldBe(other == "reschedule" && answers[0].StatusCode != HttpStatusCode.OK ? 0 : 1);
        Array.ForEach(answers, a => a.Dispose());
    }

    // What the start fixes comes together and never before it; only a move that needs none lacks its reason (D13).
    [Theory]
    [InlineData("UPDATE operations.contests SET started_at = now(), rules_version = 1, coverage = 'BASIC'", "ck_contests_started")]
    [InlineData("UPDATE operations.contests SET status = 'LIVE', started_at = now()", "ck_contests_started")]
    [InlineData("UPDATE operations.contests SET status = 'LIVE'", "ck_contests_started")]
    [InlineData("UPDATE operations.contests SET status = 'ENDED', ended_at = now()", "ck_contests_ended")]
    [InlineData(
        "INSERT INTO operations.contest_status_changes (id, tenant_id, contest_id, from_status, to_status, actor_kind, actor_id, occurred_at, created_at, created_by) " +
        "SELECT gen_random_uuid(), tenant_id, id, 'ENDED', 'LIVE', 'SYSTEM', gen_random_uuid(), now(), now(), gen_random_uuid() FROM operations.contests",
        "ck_contest_status_changes_reason")]
    public async Task The_database_refuses_a_start_or_a_move_that_is_incomplete(string sql, string constraint)
    {
        var setup = await PublishedAsync(entrants: 2);

        await ExecuteAsync(setup.Tenant, async context =>
            (await Should.ThrowAsync<Npgsql.PostgresException>(() => context.Database.ExecuteSqlRawAsync(sql, Ct))).Message.ShouldContain(constraint));
    }

    private static string StartPath(Guid contest) => $"/api/admin/v1/contests/{contest}/start";

    private static Task<JsonElement> StartedAsync(HttpClient client, Guid contest) => PostOkAsync(client, StartPath(contest), null);

    private static async Task<JsonElement> StartRefusedAsync(HttpClient client, Guid contest, HttpStatusCode status, string code)
    {
        using var response = await client.PostAsync(StartPath(contest), null, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    private static List<string?> FailedOf(JsonElement problem) =>
        [.. Items(problem.GetProperty("readiness"), "checks").Where(c => Text(c, "status") == "FAILED").Select(c => Text(c, "check"))];

    private static Task<JsonElement> OverrideAsync(Setup setup, Guid contest, params string[] checks) =>
        PostOkAsync(setup.Owner, OverridesPath(contest), new { checks, reason = _why });

    private async Task<List<SportsPlatform.Modules.Platform.Domain.Audit.AuditEntry>> StartAuditAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "contest.start")];
    }

    private async Task SetLiveScoringAsync(Setup setup, bool on)
    {
        await ExecuteAsync(
            DatabaseRoles.App,
            $"SELECT set_config('app.tenant_id', '{setup.Tenant}', false); " +
            (on
                ? "UPDATE tenancy.tenant_entitlement_overrides SET value = '{\"enabled\": true}' WHERE entitlement_code = 'LIVE_SCORING'"
                : "INSERT INTO tenancy.tenant_entitlement_overrides (id, tenant_id, entitlement_code, value, reason, " +
                  "created_at, created_by, updated_at, updated_by) " +
                  $"VALUES ('{Guid.CreateVersion7()}', '{setup.Tenant}', 'LIVE_SCORING', '{{\"enabled\": false}}', 'Results only this season', " +
                  $"now(), '{TenantTestData.StaffId}', now(), '{TenantTestData.StaffId}')"));
        App.Services.GetRequiredService<TenantAccessCache>().Clear(setup.Tenant);
    }
}
