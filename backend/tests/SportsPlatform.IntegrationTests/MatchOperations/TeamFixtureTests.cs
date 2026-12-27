using System.Net;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>GET /api/admin/v1/teams/{teamId}/fixtures</c>, the team's door (S10-T5c; D19): a team manager reads their own team's
/// published fixtures, with what fans see and the planned end.
/// </summary>
public sealed class TeamFixtureTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _reason = "The groundsman is unwell";

    // An allow-list: a new field must be added here on purpose.
    private static readonly string[] _fields =
    [
        "id", "competition", "edition", "stageCode", "roundCode", "home", "away", "localDate", "timeZone", "schedule", "venue", "status",
        "rescheduled", "previousStartsAt", "publicNote",
    ];

    // Spec T5: their own team's, and 403 for another's.
    [Fact]
    public async Task A_team_manager_reads_their_own_team_s_fixtures_alone()
    {
        var setup = await PublishedAsync(entrants: 4);
        var team = setup.Teams[0];
        using var manager = await ScopedAsync(setup, "joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, team);
        using var competitionManager = await ScopedAsync(
            setup, "moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var expected = (await ContestsAsync(setup.Tenant)).Where(c => c.Participants.Any(p => p.TeamId == team))
            .OrderBy(c => c.LocalDate).Select(c => c.Id).ToList();
        expected.Count.ShouldBe(6);

        Ids(await ListAsync(manager, team)).ShouldBe(expected);
        Ids(await ListAsync(viewer, team)).ShouldBe(expected);
        await RefusedAsync(manager, setup.Teams[1], HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(competitionManager, team, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(stranger, team, HttpStatusCode.NotFound, "FIXTURE_TEAM_NOT_FOUND");
        await RefusedAsync(setup.Owner, Guid.CreateVersion7(), HttpStatusCode.NotFound, "FIXTURE_TEAM_NOT_FOUND");
    }

    // Owner, T5 plan: no drafts and no internal reason, but archived competitions' fixtures stay.
    [Fact]
    public async Task Drafts_are_left_out_and_archived_competitions_fixtures_stay()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await PlanAsync(setup, contests);
        await PostOkAsync(setup.Owner, PublishPath(setup), new { contestIds = new[] { contests[0].Id } });

        Ids(await ListAsync(setup.Owner, setup.Teams[0])).ShouldBe([contests[0].Id]);
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        Ids(await ListAsync(setup.Owner, setup.Teams[0])).ShouldBe([contests[0].Id]);
    }

    [Fact]
    public async Task A_fixture_shows_what_changed_and_its_planned_end_without_the_reason()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var ground = await GroundAsync(setup, "Bukoto Community Stadium");
        await MoveAsync("reschedule", new { date = "2027-02-06", time = "15:00", venueId = ground, reason = _reason, publicNote = "One hour later" });

        var answer = await ListAsync(setup.Owner, setup.Teams[0]);

        answer.GetRawText().ShouldNotContain(_reason);
        var moved = Items(answer)[0];
        FieldsOf(moved).ShouldBe(_fields);
        FieldsOf(moved.GetProperty("competition")).ShouldBe(["id", "name", "shortName"]);
        FieldsOf(moved.GetProperty("edition")).ShouldBe(["id", "label"]);
        FieldsOf(moved.GetProperty("home")).ShouldBe(["kind", "team", "sourcePairingCode"]);
        FieldsOf(moved.GetProperty("home").GetProperty("team")).ShouldBe(["id", "name", "shortName", "code"]);
        FieldsOf(moved.GetProperty("venue")).ShouldBe(["id", "name", "shortName", "city", "status"]);
        FieldsOf(moved.GetProperty("schedule")).ShouldBe(["startsAt", "localDate", "localTime", "timeZone", "plannedEndAt"]);
        (Id(moved), Id(moved.GetProperty("competition")), Id(moved.GetProperty("edition")), Id(moved.GetProperty("venue")))
            .ShouldBe((contest.Id, setup.League, setup.Edition, ground));
        new[] { moved.GetProperty("home"), moved.GetProperty("away") }.Select(side => Id(side.GetProperty("team")))
            .ShouldBe(contest.Participants.OrderBy(p => p.Side).Select(p => p.TeamId!.Value));
        (Text(moved, "status"), Text(moved, "localDate"), moved.GetProperty("rescheduled").GetBoolean(), Text(moved, "publicNote"))
            .ShouldBe(("NOT_STARTED", "2027-02-06", true, "One hour later"));
        moved.GetProperty("previousStartsAt").GetDateTimeOffset().ShouldBe(new DateTimeOffset(2027, 2, 6, 11, 0, 0, TimeSpan.Zero));

        // The schedule reads as the edition's own list gives it, planned end included.
        moved.GetProperty("schedule").GetRawText()
            .ShouldBe(Items(await ReadAsync(setup)).Single(f => Id(f) == contest.Id).GetProperty("schedule").GetRawText());

        await MoveAsync("postpone", new { reason = _reason });
        var after = await ListAsync(setup.Owner, setup.Teams[0]);
        after.GetRawText().ShouldNotContain(_reason);
        var postponed = Items(after)[0];
        (Id(postponed), Text(postponed, "status"), postponed.GetProperty("schedule").ValueKind, Text(postponed, "localDate"), Text(postponed, "publicNote"))
            .ShouldBe((contest.Id, "POSTPONED", JsonValueKind.Null, "2027-02-06", null));
        postponed.GetProperty("previousStartsAt").GetDateTimeOffset().ShouldBe(new DateTimeOffset(2027, 2, 6, 12, 0, 0, TimeSpan.Zero));

        Task MoveAsync(string move, object body)
        {
            App.Clock.Advance(TimeSpan.FromMinutes(1));
            return PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contest.Id}/{move}", body);
        }
    }

    [Fact]
    public async Task The_list_is_paged_and_kept_between_days_and_refuses_a_bad_query()
    {
        var setup = await PublishedAsync(entrants: 4);
        var team = setup.Teams[0];
        var all = Ids(await ListAsync(setup.Owner, team));

        var first = await ListAsync(setup.Owner, team, "?limit=4");
        var cursor = Text(first.GetProperty("page"), "nextCursor").ShouldNotBeNull();
        var second = await ListAsync(setup.Owner, team, $"?limit=4&cursor={cursor}");

        Ids(first).ShouldBe(all[..4]);
        Ids(second).ShouldBe(all[4..]);
        (second.GetProperty("page").GetProperty("hasMore").GetBoolean(), Text(second.GetProperty("page"), "nextCursor")).ShouldBe((false, null));
        Ids(await ListAsync(setup.Owner, team, "?from=2027-02-13&to=2027-02-20")).ShouldBe(all[1..3]);
        foreach (var query in new[] { "?from=soon", "?to=2027-02-30", "?from=2027-02-07&to=2027-02-06", "?limit=0", "?limit=101", "?cursor=next" })
        {
            await RefusedAsync(setup.Owner, team, HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY", query);
        }
    }

    private static string TeamPath(Guid team) => $"/api/admin/v1/teams/{team}/fixtures";

    private static Task<JsonElement> ListAsync(HttpClient client, Guid team, string query = "") => client.ReadJsonAsync(TeamPath(team) + query, Ct);

    private static IEnumerable<string> FieldsOf(JsonElement item) => item.EnumerateObject().Select(property => property.Name);

    private static List<Guid> Ids(JsonElement answer) => [.. Items(answer).Select(Id)];

    private async Task<HttpClient> ScopedAsync(Setup setup, string email, string role, AssignmentScope scope, Guid id) =>
        App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);

    private static async Task RefusedAsync(HttpClient client, Guid team, HttpStatusCode status, string code, string query = "")
    {
        using var response = await client.GetAsync(TeamPath(team) + query, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }
}
