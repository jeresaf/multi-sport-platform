using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.ListContests;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.Registry.Domain.Venues;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>What a contest still misses before it can start, and a manager's overrides (S11-T5a; D10, D11).</summary>
public sealed class ContestReadinessTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    private const string _lineups = "LINEUPS_APPROVED";
    private const string _officials = "OFFICIALS_MINIMUM";
    private const string _venueSet = "VENUE_SET";
    private const string _why = "The council agreed by phone";

    private static readonly string[] _statuses = ["DELAYED", "LIVE", "ENDED", "POSTPONED", "CANCELLED"];

    [Fact]
    public async Task Each_check_says_what_is_missing_until_it_is_there()
    {
        var team = await TeamAsync();
        var (setup, contest) = (team.Side.Setup, team.Contest);

        var bare = await ReadinessAsync(setup, contest);
        bare.EnumerateObject().Select(p => p.Name).ShouldBe(["ready", "checks"]);
        bare.GetProperty("ready").GetBoolean().ShouldBeFalse();
        var queries = await BoardQueriesAsync();
        Items(bare, "checks")[0].EnumerateObject().Select(p => p.Name).ShouldBe(["check", "status", "overridable", "problems", "override"]);
        Items(bare, "checks").Select(c => (Text(c, "check"), Text(c, "status"), c.GetProperty("overridable").GetBoolean())).ShouldBe(
        [
            ("PARTICIPANTS_CONFIRMED", "PASSED", false), ("EDITION_IN_PROGRESS", "PASSED", false),
            (_lineups, "FAILED", true), (_officials, "FAILED", true), (_venueSet, "FAILED", true),
        ]);
        ProblemsOf(bare, _lineups).ShouldBe([("LINEUP_MISSING", "HOME"), ("LINEUP_MISSING", "AWAY")]);
        var few = Items(CheckOf(bare, _officials), "problems").ShouldHaveSingleItem();
        (Text(few, "code"), Text(few, "role"), few.GetProperty("count").GetInt32(), few.GetProperty("min").GetInt32())
            .ShouldBe(("OFFICIALS_TOO_FEW", "REFEREE", 0, 1));
        ProblemsOf(bare, _venueSet).ShouldBe([("VENUE_MISSING", null)]);

        // A draft isn't approved; an approved lineup passes until a player in it can no longer play.
        var draft = await SavedAsync(setup.Owner, team.Path, Selection(Starters(team.Players)));
        ProblemsOf(await ReadinessAsync(setup, contest), _lineups).ShouldBe([("LINEUP_NOT_APPROVED", "HOME"), ("LINEUP_MISSING", "AWAY")]);
        Text(await MovedAsync(setup.Owner, team.Path, "submit", draft), "status").ShouldBe("APPROVED");
        ProblemsOf(await ReadinessAsync(setup, contest), _lineups).ShouldBe([("LINEUP_MISSING", "AWAY")]);
        await EndMembershipAsync(team.Side, team.Players[1]);
        var invalid = await ReadinessAsync(setup, contest);
        ProblemsOf(invalid, _lineups).ShouldBe([("LINEUP_INVALID", "HOME"), ("LINEUP_MISSING", "AWAY")]);
        Items(Items(CheckOf(invalid, _lineups), "problems")[0], "lineupProblems").Select(p => (Text(p, "code"), Text(p, "field")))
            .ShouldBe([("LINEUP_PLAYER_INELIGIBLE", "starters[1].personId")]);

        // The board counts an approved lineup as it is: the away side's is approved, and the home side's invalid one passes there.
        await ApproveAwayAsync(setup, contest);
        ProblemsOf(await ReadinessAsync(setup, contest), _lineups).ShouldBe([("LINEUP_INVALID", "HOME")]);
        (await FailedOnBoardAsync(setup, contest)).ShouldBe([_officials, _venueSet]);
        (await BoardQueriesAsync()).ShouldBe(queries, "an approved lineup costs the board no query");

        await AssignAsync(setup, contest, await RefereeAsync(setup));
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        await RescheduleAsync(setup, contest, "15:00", ground);
        StatusesOf(await ReadinessAsync(setup, contest)).ShouldBe(["PASSED", "PASSED", "FAILED", "PASSED", "PASSED"]);

        // Unavailable for a while is still a venue; a closed one isn't.
        await SetVenueAsync(setup, ground, VenueStatus.TemporarilyUnavailable);
        ProblemsOf(await ReadinessAsync(setup, contest), _venueSet).ShouldBeEmpty();
        await SetVenueAsync(setup, ground, VenueStatus.Closed);
        ProblemsOf(await ReadinessAsync(setup, contest), _venueSet).ShouldBe([("VENUE_CLOSED", null)]);

        async Task<int> BoardQueriesAsync() => (await CountQueriesAsync(setup.Tenant, services => services.GetRequiredService<ListContestsHandler>()
            .HandleAsync(null, new ContestsQuery(new DateOnly(2027, 1, 1), null, null, null, null, 100, null), Ct))).Queries;
    }

    [Fact]
    public async Task An_official_at_two_contests_counts_at_neither_and_a_removed_entrant_can_t_be_overridden()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = (await ContestsAsync(setup.Tenant)).OrderBy(c => c.RoundNumber).ToList();
        var (one, later) = (contests[0], contests.First(c => c.RoundNumber == 2));
        var referee = await RefereeAsync(setup);
        foreach (var contest in new[] { one, later })
        {
            await AssignAsync(setup, contest.Id, referee);
            ProblemsOf(await ReadinessAsync(setup, contest.Id), _officials).ShouldBeEmpty();
        }

        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"UPDATE operations.contests SET starts_at = {one.StartsAt}, planned_end_at = {one.PlannedEndAt} WHERE id = {later.Id}", Ct));
        foreach (var contest in new[] { one, later })
        {
            ProblemsOf(await ReadinessAsync(setup, contest.Id), _officials).ShouldBe([("OFFICIALS_TOO_FEW", null)]);
            (await FailedOnBoardAsync(setup, contest.Id)).ShouldContain(_officials);
        }

        var home = one.Participants.Single(p => p.Side == ContestSide.Home).RegistrationId!.Value;
        await DecideAsync(setup.Owner, setup.League, setup.Edition, home, "disqualify", "Fielded an unregistered player");
        ProblemsOf(await ReadinessAsync(setup, one.Id), "PARTICIPANTS_CONFIRMED").ShouldBe([("ENTRANT_REMOVED", "HOME")]);
        (await FailedOnBoardAsync(setup, one.Id))[0].ShouldBe("PARTICIPANTS_CONFIRMED");
        ErrorsOf(await RefusedAsync(
                setup.Owner, OverridesPath(one.Id), new { checks = new[] { _venueSet, "PARTICIPANTS_CONFIRMED" }, reason = _why },
                HttpStatusCode.UnprocessableEntity, "CONTEST_CHECK_NOT_OVERRIDABLE"))
            .ShouldBe([("checks[1]", "CONTEST_CHECK_NOT_OVERRIDABLE")]);
        CheckOf(await ReadinessAsync(setup, one.Id), _venueSet).GetProperty("status").GetString().ShouldBe("FAILED", "nothing is overridden when one is refused");
    }

    [Fact]
    public async Task An_override_lets_a_failing_check_pass_until_the_contest_is_rescheduled()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;

        // The edition is running, so it isn't open to an override; twice in one request is a wrong request.
        await NotOverridableAsync("EDITION_IN_PROGRESS");
        await RefusedAsync(
            setup.Owner, OverridesPath(contest), new { checks = new[] { _venueSet, _venueSet }, reason = _why }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        ErrorsOf(await RefusedAsync(
            setup.Owner, OverridesPath(contest), new { checks = new[] { _venueSet } }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("reason", "VALIDATION_REASON_REQUIRED")]);
        await RefusedAsync(setup.Owner, OverridesPath(contest), new { reason = _why }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");

        var answer = await PostOkAsync(setup.Owner, OverridesPath(contest), new { checks = new[] { _venueSet, _lineups }, reason = $" {_why} " });
        StatusesOf(answer).ShouldBe(["PASSED", "PASSED", "OVERRIDDEN", "FAILED", "OVERRIDDEN"]);
        answer.GetProperty("ready").GetBoolean().ShouldBeFalse();
        ProblemsOf(answer, _venueSet).ShouldBe([("VENUE_MISSING", null)], "what is missing still shows");
        var given = CheckOf(answer, _venueSet).GetProperty("override");
        given.EnumerateObject().Select(p => p.Name).ShouldBe(["reason", "actorKind", "actorId", "occurredAt"]);
        (Text(given, "reason"), Text(given, "actorKind")).ShouldBe((_why, "USER"));
        await NotOverridableAsync(_venueSet);

        answer = await PostOkAsync(setup.Owner, OverridesPath(contest), new { checks = new[] { _officials }, reason = _why });
        answer.GetProperty("ready").GetBoolean().ShouldBeTrue();
        (await FailedOnBoardAsync(setup, contest)).ShouldBeEmpty();

        // It covers the check, whatever fails it; passing, it shows PASSED and keeps the word given.
        var home = LineupPath(contest);
        await SavedAsync(setup.Owner, home, Selection());
        CheckOf(await ReadinessAsync(setup, contest), _lineups).GetProperty("status").GetString().ShouldBe("OVERRIDDEN");
        await AssignAsync(setup, contest, await RefereeAsync(setup));
        var passed = CheckOf(await ReadinessAsync(setup, contest), _officials);
        (Text(passed, "status"), passed.GetProperty("override").ValueKind).ShouldBe(("PASSED", JsonValueKind.Object));
        await NotOverridableAsync(_officials);

        await RescheduleAsync(setup, contest, "16:00", null);
        var moved = await ReadinessAsync(setup, contest);
        StatusesOf(moved).ShouldBe(["PASSED", "PASSED", "FAILED", "PASSED", "FAILED"]);
        Items(moved, "checks").ShouldAllBe(c => c.GetProperty("override").ValueKind == JsonValueKind.Null);
        await PostOkAsync(setup.Owner, OverridesPath(contest), new { checks = new[] { _venueSet }, reason = _why });

        (await InTenantAsync(setup.Tenant, context => context.Set<ContestReadinessOverride>().OrderBy(o => o.ScheduleVersion).ThenBy(o => o.Check)
                .Select(o => new { o.ScheduleVersion, o.Check }).ToListAsync(Ct)))
            .Select(o => (o.ScheduleVersion, o.Check)).ShouldBe(
                [
                    (1, ContestCheck.LineupsApproved), (1, ContestCheck.OfficialsMinimum), (1, ContestCheck.VenueSet), (2, ContestCheck.VenueSet),
                ],
                ignoreOrder: true);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "contest.readiness.override").ToList();
        audit.Count(e => e.Outcome == AuditOutcome.Success).ShouldBe(3);
        audit.Where(e => e.ErrorCode != "VALIDATION_INVALID_REQUEST").ShouldAllBe(e => e.EntityId == contest && e.EntityType == "Contest");
        audit.Count(e => e.Outcome == AuditOutcome.Failure && e.ErrorCode == "CONTEST_CHECK_NOT_OVERRIDABLE").ShouldBe(3);
        audit.Where(e => e.Outcome == AuditOutcome.Success).ShouldAllBe(e => e.Reason!.Trim() == _why && e.Metadata!.Contains("scheduleVersion"));
        audit.Count(e => e.Outcome == AuditOutcome.Success && e.Metadata!.Contains(_venueSet)).ShouldBe(2);
        audit.Count(e => e.Outcome == AuditOutcome.Success && e.Metadata!.Contains(_officials)).ShouldBe(1);

        async Task NotOverridableAsync(string check) => ErrorsOf(await RefusedAsync(
                setup.Owner, OverridesPath(contest), new { checks = new[] { check }, reason = _why },
                HttpStatusCode.UnprocessableEntity, "CONTEST_CHECK_NOT_OVERRIDABLE"))
            .ShouldBe([("checks[0]", "CONTEST_CHECK_NOT_OVERRIDABLE")]);
    }

    [Fact]
    public async Task Only_managers_override_and_only_before_the_start()
    {
        var setup = await GeneratedAsync(entrants: 4);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = contests.Take(6).Select(c => c.Id).ToArray() });
        var body = new { checks = new[] { _venueSet }, reason = _why };
        var contest = contests[0].Id;
        using var scorer = await MemberAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, contest);
        using var viewer = await MemberAsync(setup, "ruth.akello@kmsa.example", IdentityRoles.Viewer, AssignmentScope.Tenant);
        using var manager = await MemberAsync(setup, "moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        await RefusedAsync(scorer, OverridesPath(contest), body, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(viewer, OverridesPath(contest), body, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(stranger, OverridesPath(contest), body, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(setup.Owner, OverridesPath(Guid.CreateVersion7()), body, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(setup.Owner, OverridesPath(contests[6].Id), body, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await PostOkAsync(manager, OverridesPath(contest), body);

        // Delayed, it is still to start; in any other status there is nothing to be ready for.
        foreach (var (index, status) in _statuses.Index())
        {
            var other = contests[index + 1].Id;
            await PublishContestAsync(setup, other, status);
            var open = status == "DELAYED";
            (await ReadinessAsync(setup, other)).ValueKind.ShouldBe(open ? JsonValueKind.Object : JsonValueKind.Null, status);
            if (!open)
            {
                await RefusedAsync(setup.Owner, OverridesPath(other), body, HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
            }
        }

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(
            setup.Owner, OverridesPath(contest), new { checks = new[] { _lineups }, reason = _why }, HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
    }

    [Fact]
    public async Task A_cancelled_edition_and_a_read_only_tenant_take_no_override()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        var body = new { checks = new[] { _venueSet }, reason = _why };

        // Before the edition's cancellation reaches the contests.
        await PostOkAsync(setup.Owner, $"{EditionPath(setup.League, setup.Edition)}/cancel", new { reason = "Too few teams" });
        ProblemsOf(await ReadinessAsync(setup, contests[0].Id), "EDITION_IN_PROGRESS").ShouldBe([("EDITION_NOT_IN_PROGRESS", null)]);
        await RefusedAsync(setup.Owner, OverridesPath(contests[0].Id), body, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");

        // The subscription is long over.
        App.Clock.SetUtcNow(new DateTimeOffset(2028, 6, 1, 9, 0, 0, TimeSpan.Zero));
        await RefusedAsync(setup.Owner, OverridesPath(contests[0].Id), body, HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
        (await ReadinessAsync(setup, contests[0].Id)).ValueKind.ShouldBe(JsonValueKind.Object);
    }

    // A late contest starts now at the earliest, so what it needs follows the rules in force now.
    [Fact]
    public async Task A_late_contest_is_judged_by_the_rules_in_force_now()
    {
        var team = await TeamAsync();
        var (setup, contest) = (team.Side.Setup, team.Contest);
        await MovedAsync(setup.Owner, team.Path, "submit", await SavedAsync(setup.Owner, team.Path, Selection(Starters(team.Players))));
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 6, 12, 0, 0, TimeSpan.Zero));
        ProblemsOf(await ReadinessAsync(setup, contest), _lineups).ShouldBe([("LINEUP_MISSING", "AWAY")]);
        await AmendAsync(setup, "starters", 12);

        ProblemsOf(await ReadinessAsync(setup, contest), _lineups).ShouldBe([("LINEUP_INVALID", "HOME"), ("LINEUP_MISSING", "AWAY")]);
        (await ContestAsync(setup, contest)).GetProperty("rulesVersion").GetInt32().ShouldBe(2);
        await PublishContestAsync(setup, contest, "LIVE");
        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"UPDATE operations.contests SET starts_at = '2027-02-06T11:00:00Z', planned_end_at = '2027-02-06T12:45:00Z' WHERE id = {contest}", Ct));
        (await ContestAsync(setup, contest)).GetProperty("rulesVersion").GetInt32().ShouldBe(1);
    }

    private static string OverridesPath(Guid contest) => $"/api/admin/v1/contests/{contest}/readiness/overrides";

    private static async Task AssignAsync(Setup setup, Guid contest, Guid person)
    {
        using var response = await setup.Owner.PostAsJsonAsync($"/api/admin/v1/contests/{contest}/officials", new { personId = person, role = "REFEREE" }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private static Task<JsonElement> ContestAsync(Setup setup, Guid contest) => setup.Owner.ReadJsonAsync($"/api/admin/v1/contests/{contest}", Ct);

    private static async Task<JsonElement> ReadinessAsync(Setup setup, Guid contest) => (await ContestAsync(setup, contest)).GetProperty("readiness");

    private static JsonElement CheckOf(JsonElement readiness, string check) => Items(readiness, "checks").Single(c => Text(c, "check") == check);

    private static List<(string?, string?)> ProblemsOf(JsonElement readiness, string check) =>
        [.. Items(CheckOf(readiness, check), "problems").Select(p => (Text(p, "code"), Text(p, "side")))];

    private static List<string?> StatusesOf(JsonElement readiness) => [.. Items(readiness, "checks").Select(c => Text(c, "status"))];

    private static async Task<List<string?>> FailedOnBoardAsync(Setup setup, Guid contest)
    {
        var board = await setup.Owner.ReadJsonAsync($"/api/admin/v1/contests?from=2027-01-01&limit=100", Ct);
        return [.. Items(Items(board).Single(c => Id(c) == contest), "failedChecks").Select(c => c.GetString())];
    }

    private static async Task RescheduleAsync(Setup setup, Guid contest, string time, Guid? venue) => await PostOkAsync(
        setup.Owner,
        $"{FixturesPath(setup)}/{contest}/reschedule",
        new { date = "2027-02-06", time, venueId = venue, reason = "The ground is shared", conflictsReviewed = true });

    private async Task ApproveAwayAsync(Setup setup, Guid contest)
    {
        var away = SideOf(setup, (await ContestsAsync(setup.Tenant)).Single(c => c.Id == contest), ContestSide.Away);
        var players = new List<Guid>();
        foreach (var name in new[] { "Allan", "Faruk", "Denis", "Peter", "Simon", "Martin", "George" })
        {
            players.Add(await PlayerAsync(away, name, "Mugisha", $"{players.Count + 1}", new DateOnly(1999, 8, 14)));
        }

        await ApproveRosterAsync(away);
        var path = LineupPath(contest, "away");
        object[] starters = [Player(players[0], "1", "GK", "CAPTAIN"), .. players[1..].Select(p => Player(p))];
        var saved = await SavedAsync(setup.Owner, path, Selection(starters));
        Text(await PostOkAsync(setup.Owner, $"{path}/submit", new { shortConfirmed = true, version = VersionOf(saved) }), "status").ShouldBe("APPROVED");
    }

    private async Task<Guid> RefereeAsync(Setup setup)
    {
        var person = RegistryTestData.NewPerson(new PersonBiodata("Hassan", "Lubega"));
        person.AddOfficialProfile(
            [new OfficialCapabilityDetails(Football, "REFEREE", "Class 1", "KMSA-REF-0417", new DateOnly(2027, 6, 30))],
            SystemActor.Instance,
            RegistryTestData.Now).IsSuccess.ShouldBeTrue();
        await using var scope = RegistryTestData.ScopeFor(App.Services, setup.Tenant, out var context);
        context.Add(person);
        await context.SaveChangesAsync(Ct);
        return person.Id;
    }

    private async Task SetVenueAsync(Setup setup, Guid id, VenueStatus status)
    {
        await using var scope = RegistryTestData.ScopeFor(App.Services, setup.Tenant, out var context);
        (await context.Set<Venue>().Include(v => v.StatusHistory).SingleAsync(v => v.Id == id, Ct)).ChangeStatus(status, "Works on the pitch", SystemActor.Instance, RegistryTestData.Now)
            .IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }
}
