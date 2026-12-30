using System.Net;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary><c>GET /contests/{contestId}</c> (S11-T2b1; D2): who reads a contest, what it shows and what it derives.</summary>
public sealed class ContestReadTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    // An allow-list: a new field must be added here on purpose.
    private static readonly string[] _fields =
    [
        "id", "competition", "edition", "stage", "round", "home", "away", "schedule", "venue", "status", "startingSoon", "late",
        "startedAt", "endedAt", "rulesVersion", "coverage", "readiness", "scheduleVersions", "statusChanges", "version",
    ];

    // Spec T2: a scorer of one contest reads it and gets 403 at another; the competition's people read both.
    [Fact]
    public async Task A_scorer_of_one_contest_reads_it_alone()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        var (own, other) = (contests[0].Id, contests[1].Id);
        using var scorer = await ScopedAsync("patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, own);
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        Id(await ContestAsync(scorer, own)).ShouldBe(own);
        await RefusedAsync(scorer, other, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(scorer, Guid.CreateVersion7(), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        foreach (var reader in new[] { manager, viewer })
        {
            Id(await ContestAsync(reader, own)).ShouldBe(own);
            Id(await ContestAsync(reader, other)).ShouldBe(other);
        }

        // Their team plays in it, but a contest isn't under its teams (D1).
        await RefusedAsync(teamManager, own, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(stranger, own, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    [Fact]
    public async Task A_draft_or_unknown_contest_is_not_found_and_an_archived_competitions_stays()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { contests[0].Id } });

        await RefusedAsync(setup.Owner, contests[1].Id, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(setup.Owner, Guid.CreateVersion7(), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");

        // Nothing is above a draft, so its competition's own manager is refused as for an unknown contest.
        var moses = await CreateMemberAsync(
            App.Services, setup.Tenant, "moses.okello@kmsa.example", Ct,
            (IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League));
        using var manager = App.ClientFor(moses.UserId, setup.Tenant);
        await RefusedAsync(manager, contests[1].Id, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        Id(await ContestAsync(setup.Owner, contests[0].Id)).ShouldBe(contests[0].Id);
    }

    [Fact]
    public async Task A_contest_shows_its_place_schedule_and_history_as_the_fixture_read_gives_them()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        await MoveAsync(setup, contest.Id, "postpone", new { reason = "The ground is flooded" });
        await MoveAsync(setup, contest.Id, "reschedule", new { date = "2027-02-06", time = "15:00", venueId = ground, reason = "It has dried out" });

        using var response = await setup.Owner.GetAsync(PathOf(contest.Id), Ct);
        var shown = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
        var fixture = await ReadAsync(setup, $"/{contest.Id}");

        shown.EnumerateObject().Select(p => p.Name).ShouldBe(_fields);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{shown.GetProperty("version").GetUInt32()}\"");
        shown.GetProperty("competition").EnumerateObject().Select(p => p.Name).ShouldBe(["id", "name", "shortName", "variant"]);
        shown.GetProperty("edition").EnumerateObject().Select(p => p.Name).ShouldBe(["id", "label"]);
        (Id(shown.GetProperty("competition")), Text(shown.GetProperty("competition"), "variant"), Id(shown.GetProperty("edition")))
            .ShouldBe((setup.League, Football, setup.Edition));
        foreach (var same in new[] { "id", "stage", "round", "home", "away", "schedule", "venue", "status", "scheduleVersions", "statusChanges", "version" })
        {
            shown.GetProperty(same).GetRawText().ShouldBe(fixture.GetProperty(same).GetRawText(), same);
        }

        (Items(shown, "scheduleVersions").Count, Items(shown, "statusChanges").Count).ShouldBe((2, 2));
    }

    // D2, D23: the tenant's own setting opens the window; late from the first instant past 15 minutes.
    [Fact]
    public async Task Starting_soon_and_late_follow_the_clock()
    {
        var setup = await PublishedAsync(entrants: 2);
        await TenantTestData.SetStartingSoonMinutesAsync(App.Services, setup.Tenant, 60, Ct);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var start = new DateTimeOffset(2027, 2, 6, 11, 0, 0, TimeSpan.Zero);

        foreach (var (seconds, soon, late) in new[]
                 {
                     (-3601, false, false), (-3600, true, false), (0, false, false), (900, false, false), (901, false, true),
                 })
        {
            App.Clock.SetUtcNow(start.AddSeconds(seconds));
            var shown = await ContestAsync(setup.Owner, contest);
            (shown.GetProperty("startingSoon").GetBoolean(), shown.GetProperty("late").GetBoolean()).ShouldBe((soon, late), $"{seconds} s");
        }
    }

    // D6: an amendment reaches the contests that start after it, a late one too; one without a date has the current version.
    [Fact]
    public async Task The_rules_version_is_the_one_in_force_at_the_planned_start()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 2, 8, 9, 0, 0, TimeSpan.Zero));
        await PostOkAsync(setup.Owner, AmendmentsPath(setup.League, setup.Edition), new
        {
            overrides = new Dictionary<string, object?> { ["contest.period_seconds.FIRST_HALF"] = 1800, ["contest.period_seconds.SECOND_HALF"] = 1800 },
            reason = "Shorter halves in the heat",
        });

        (await VersionAsync(contests[0].Id)).ShouldBe(2, "planned before the amendment, still to start");
        (await VersionAsync(contests[1].Id)).ShouldBe(2);
        await MoveAsync(setup, contests[0].Id, "postpone", new { reason = "The ground is flooded" });
        (await VersionAsync(contests[0].Id)).ShouldBe(2);
        await MoveAsync(setup, contests[0].Id, "cancel", new { reason = "Both clubs agreed" });
        (await VersionAsync(contests[0].Id)).ShouldBe(2, "cancelled without a date");

        async Task<int> VersionAsync(Guid id) => (await ContestAsync(setup.Owner, id)).GetProperty("rulesVersion").GetInt32();
    }

    private static string PathOf(Guid contest) => $"/api/admin/v1/contests/{contest}";

    private static Task<JsonElement> ContestAsync(HttpClient client, Guid contest) => client.ReadJsonAsync(PathOf(contest), Ct);

    private async Task MoveAsync(Setup setup, Guid contest, string move, object body)
    {
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contest}/{move}", body);
    }

    private static async Task RefusedAsync(HttpClient client, Guid contest, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(PathOf(contest), Ct);
        await response.ShouldBeProblemAsync(status, code);
    }
}
