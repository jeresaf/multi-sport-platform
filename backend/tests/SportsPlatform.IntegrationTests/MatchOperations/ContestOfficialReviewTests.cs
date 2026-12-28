using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Competitions;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>What a manager confirms before assigning an official, and the search that shows it (S11-T3b1; D5).</summary>
public sealed class ContestOfficialReviewTests(PostgresFixture fixture) : OfficialsTest(fixture)
{
    // PublishedAsync's first round is played on this day; the tests' today is 17 October 2026.
    private static readonly DateOnly _matchday = new(2027, 2, 6);

    // Spec T3: an expired licence needs confirming.
    [Fact]
    public async Task A_licence_that_has_expired_by_the_contests_day_needs_confirming()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var expired = await LicensedAsync(setup.Tenant, "Richard", "Ekwaro", _matchday.AddDays(-1), Referee);
        var lastDay = await LicensedAsync(setup.Tenant, "Winnie", "Nambooze", _matchday, Referee);
        var undated = await LicensedAsync(setup.Tenant, "Agnes", "Nambooze", null, Referee);

        await AssignedAsync(setup.Owner, contest, lastDay, Referee);
        await AssignedAsync(setup.Owner, contest, undated, Referee);
        foreach (var body in new object[] { Body(expired), new { personId = expired, role = Referee, reviewed = false } })
        {
            var problem = await RefusedAsync(setup.Owner, OfficialsPath(contest), body, HttpStatusCode.UnprocessableEntity, "OFFICIAL_REVIEW_REQUIRED");
            FieldOf(problem).ShouldBe("reviewed");
            Reviews(problem).ShouldBe([("LICENCE_EXPIRED", null)]);
        }

        var assigned = await ConfirmedAsync(setup.Owner, contest, expired);
        Text(assigned, "licenceValidUntil").ShouldBe("2027-02-05");

        // The audit says what was found, refused or confirmed.
        var entries = (await AuditEntriesAsync()).Where(e => e.Metadata!.Contains(expired.ToString(), StringComparison.Ordinal)).ToList();
        entries.Select(e => (e.Outcome, e.ErrorCode)).ShouldBe(
            [
                (AuditOutcome.Failure, "OFFICIAL_REVIEW_REQUIRED"),
                (AuditOutcome.Failure, "OFFICIAL_REVIEW_REQUIRED"),
                (AuditOutcome.Success, null),
            ],
            ignoreOrder: true);
        foreach (var entry in entries)
        {
            using var metadata = JsonDocument.Parse(entry.Metadata!);
            metadata.RootElement.GetProperty("reviewed").GetBoolean().ShouldBe(entry.Outcome == AuditOutcome.Success);
            metadata.RootElement.GetProperty("reviews").EnumerateArray().Select(r => Text(r, "code")).ShouldBe(["LICENCE_EXPIRED"]);
        }
    }

    // Spec T3: a tie to a team needs confirming.
    [Fact]
    public async Task A_player_or_staff_member_of_one_of_the_teams_on_the_day_needs_confirming()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var contest = contests[0].Id;
        var (home, away) = await SidesAsync(setup.Owner, contest);
        var elsewhere = setup.Teams.First(t => t != home.Id && t != away.Id);

        var player = await OfficialAsync(setup.Tenant, "Denis", "Opoka", Referee);
        await PlaysAsync(player, home.Id);
        var coach = await OfficialAsync(setup.Tenant, "Charles", "Mwesigwa", Referee);
        await CoachesAsync(coach, away.Id);
        var both = await LicensedAsync(setup.Tenant, "Agnes", "Opoka", _matchday.AddDays(-1), Referee);
        await PlaysAsync(both, away.Id);
        await PlaysAsync(both, home.Id);
        await CoachesAsync(both, home.Id);
        var other = await OfficialAsync(setup.Tenant, "Esther", "Opoka", Referee);
        await PlaysAsync(other, elsewhere);
        var none = await OfficialAsync(setup.Tenant, "Winnie", "Nambooze", Referee);

        Reviews(await ReviewRequiredAsync(setup.Owner, contest, player)).ShouldBe([("TEAM_INVOLVED", home.Name)]);
        Reviews(await ReviewRequiredAsync(setup.Owner, contest, coach)).ShouldBe([("TEAM_INVOLVED", away.Name)]);
        Reviews(await ReviewRequiredAsync(setup.Owner, contest, both))
            .ShouldBe([("LICENCE_EXPIRED", null), ("TEAM_INVOLVED", home.Name), ("TEAM_INVOLVED", away.Name)]);
        await AssignedAsync(setup.Owner, contest, other, Referee);
        await AssignedAsync(setup.Owner, contest, none, Referee);

        await ConfirmedAsync(setup.Owner, contest, both);
        (await ListAsync(setup.Owner, contest)).Count.ShouldBe(3);

        // The audit entry is the only record of which ties were confirmed.
        var confirmed = (await AuditEntriesAsync()).Single(e =>
            e.Outcome == AuditOutcome.Success && e.Metadata!.Contains(both.ToString(), StringComparison.Ordinal));
        using var metadata = JsonDocument.Parse(confirmed.Metadata!);
        metadata.RootElement.GetProperty("reviews").EnumerateArray().Select(r => (Text(r, "code"), Text(r, "teamId"))).ShouldBe(
            [("LICENCE_EXPIRED", null), ("TEAM_INVOLVED", home.Id.ToString()), ("TEAM_INVOLVED", away.Id.ToString())]);

        Task PlaysAsync(Guid person, Guid team) => RosterRequests.SaveMembershipAsync(App.Services, setup.Tenant, team, person, Football, null, null);

        async Task CoachesAsync(Guid person, Guid team)
        {
            await using var scope = App.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
            var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
            context.Add(StaffAssignment.Start(
                team, person, Football, "HEAD_COACH", new DateOnly(2026, 1, 10), MembershipSource.Manual, SystemActor.Instance, RegistryTestData.Now));
            await context.SaveChangesAsync(Ct);
        }
    }

    // The contest's day counts, and today when it has none.
    [Fact]
    public async Task A_postponed_contest_is_judged_on_today()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var (home, _) = await SidesAsync(setup.Owner, contest);
        var today = new DateOnly(2026, 10, 17);
        var valid = await LicensedAsync(setup.Tenant, "Richard", "Ekwaro", today, Referee);
        var expired = await LicensedAsync(setup.Tenant, "Winnie", "Nambooze", today.AddDays(-1), Referee);
        var left = await OfficialAsync(setup.Tenant, "Denis", "Opoka", Referee);
        await RosterRequests.SaveMembershipAsync(App.Services, setup.Tenant, home.Id, left, Football, null, null, lastDay: today.AddDays(-1));
        var leaving = await OfficialAsync(setup.Tenant, "Agnes", "Opoka", Referee);
        await RosterRequests.SaveMembershipAsync(App.Services, setup.Tenant, home.Id, leaving, Football, null, null, lastDay: today);

        await ReviewRequiredAsync(setup.Owner, contest, valid);
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contest}/postpone", new { reason = "The ground is flooded" });

        await AssignedAsync(setup.Owner, contest, valid, Referee);
        await AssignedAsync(setup.Owner, contest, left, Referee);
        Reviews(await ReviewRequiredAsync(setup.Owner, contest, expired)).ShouldBe([("LICENCE_EXPIRED", null)]);
        Reviews(await ReviewRequiredAsync(setup.Owner, contest, leaving)).ShouldBe([("TEAM_INVOLVED", home.Name)]);
    }

    [Fact]
    public async Task Confirming_gets_past_no_refusal()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (first, sameTime) = (contests[0].Id, contests[1].Id);
        var expired = await LicensedAsync(setup.Tenant, "Richard", "Ekwaro", _matchday.AddDays(-1), Referee, Assistant);
        await ConfirmedAsync(setup.Owner, first, expired);
        foreach (var name in new[] { "Agnes", "Charles" })
        {
            await AssignedAsync(setup.Owner, sameTime, await OfficialAsync(setup.Tenant, name, "Ekwaro", Assistant), Assistant);
        }

        await StillRefusedAsync(first, expired, Referee, HttpStatusCode.Conflict, "OFFICIAL_ALREADY_ASSIGNED");
        await StillRefusedAsync(sameTime, expired, Referee, HttpStatusCode.Conflict, "OFFICIAL_CONFLICT");
        await StillRefusedAsync(sameTime, expired, Assistant, HttpStatusCode.Conflict, "OFFICIAL_ROLE_FULL");
        await StillRefusedAsync(sameTime, expired, "FOURTH_OFFICIAL", HttpStatusCode.UnprocessableEntity, "OFFICIAL_NOT_QUALIFIED");

        Task StillRefusedAsync(Guid contest, Guid person, string role, HttpStatusCode status, string code) =>
            RefusedAsync(setup.Owner, OfficialsPath(contest), new { personId = person, role, reviewed = true }, status, code);
    }

    [Fact]
    public async Task The_search_shows_who_holds_the_role_and_what_stands_against_them()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (contest, sameTime) = (contests[0].Id, contests[1].Id);
        var (home, _) = await SidesAsync(setup.Owner, contest);
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await OfficialAsync(elssc, "Henry", "Ekwaro", Referee);
        await OfficialAsync(setup.Tenant, "Winnie", "Ekwaro", Assistant);
        var busy = await OfficialAsync(setup.Tenant, "Agnes", "Ekwaro", Referee);
        await AssignedAsync(setup.Owner, sameTime, busy, Referee);
        var here = await OfficialAsync(setup.Tenant, "Charles", "Ekwaro", Referee, Assistant);
        await AssignedAsync(setup.Owner, contest, here, Assistant);
        var tied = await LicensedAsync(setup.Tenant, "Denis", "Ekwaro", _matchday.AddDays(-1), Referee);
        await RosterRequests.SaveMembershipAsync(App.Services, setup.Tenant, home.Id, tied, Football, null, null);
        var retired = await OfficialAsync(setup.Tenant, "Moses", "Ekwaro", Referee);
        await ChangeAsync(setup.Tenant, retired, person => person.ChangeOfficialProfileStatus(
            person.OfficialProfiles.Single().Id, ProfileStatus.Retired, "Stepped down", SystemActor.Instance, RegistryTestData.Now));
        var archived = await OfficialAsync(setup.Tenant, "Florence", "Ekwaro", Referee);
        await ChangeAsync(setup.Tenant, archived, person => person.ChangeStatus(
            PersonTransition.Archive, "Recorded twice", SystemActor.Instance, RegistryTestData.Now));

        var found = await setup.Owner.ReadJsonAsync(CandidatesPath(contest, Referee, "ekwaro"), Ct);

        found.GetProperty("hasMore").GetBoolean().ShouldBeFalse();
        var items = Items(found);
        items.Select(Describe).ShouldBe(
        [
            ("Agnes Ekwaro", "ACTIVE", "ACTIVE", "2027-06-30", null),
            ("Charles Ekwaro", "ACTIVE", "ACTIVE", "2027-06-30", Assistant),
            ("Denis Ekwaro", "ACTIVE", "ACTIVE", "2027-02-05", null),
            ("Moses Ekwaro", "ACTIVE", "RETIRED", "2027-06-30", null),
        ]);
        items[0].EnumerateObject().Select(p => p.Name).ShouldBe(
            ["person", "status", "profileStatus", "grade", "licenceValidUntil", "assignedRole", "conflict", "reviews"]);
        items[0].GetProperty("person").EnumerateObject().Select(p => p.Name).ShouldBe(["id", "displayName"]);
        found.GetRawText().ShouldNotContain(LicenceNumber);
        Id(items[0].GetProperty("conflict").GetProperty("contest")).ShouldBe(sameTime);
        items.Skip(1).ShouldAllBe(i => i.GetProperty("conflict").ValueKind == JsonValueKind.Null);
        items.Select(Reviews).Select(r => r.Count).ShouldBe([0, 0, 2, 0]);
        Reviews(items[2]).ShouldBe([("LICENCE_EXPIRED", null), ("TEAM_INVOLVED", home.Name)]);

        Items(await setup.Owner.ReadJsonAsync(CandidatesPath(contest, Assistant, "Winnie"), Ct)).ShouldHaveSingleItem();
        Items(await setup.Owner.ReadJsonAsync(CandidatesPath(contest, Referee, "Nakato"), Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_search_answers_twenty_people_and_refuses_what_it_cant_look_for()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        for (var i = 0; i < 21; i++)
        {
            await OfficialAsync(setup.Tenant, $"Richard {(char)('A' + i)}", "Ekwaro", Referee);
        }

        var found = await setup.Owner.ReadJsonAsync(CandidatesPath(contest, Referee, "Ekwaro"), Ct);
        (Items(found).Count, found.GetProperty("hasMore").GetBoolean()).ShouldBe((20, true));

        foreach (var query in new[] { "", "?role=REFEREE", "?q=Ekwaro", "?role=REFEREE&q=%20", $"?role=REFEREE&q={new string('a', 101)}", "?role=REFEREE&q=a%00b" })
        {
            await SearchRefusedAsync(setup.Owner, $"{OfficialsPath(contest)}/candidates{query}", HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
        }

        await SearchRefusedAsync(setup.Owner, CandidatesPath(contest, "UMPIRE", "Ekwaro"), HttpStatusCode.UnprocessableEntity, "OFFICIAL_ROLE_UNKNOWN");
        await SearchRefusedAsync(setup.Owner, CandidatesPath(Guid.CreateVersion7(), Referee, "Ekwaro"), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");

        // It answers for a contest that is over; a draft isn't found, as everywhere under /contests.
        await PublishContestAsync(setup, contest, "ENDED");
        Items(await setup.Owner.ReadJsonAsync(CandidatesPath(contest, Referee, "Ekwaro"), Ct)).Count.ShouldBe(20);
        var cup = await SecondEditionAsync(setup);
        var draft = (await ContestsAsync(setup.Tenant)).First(c => c.EditionId == cup.Edition).Id;
        await SearchRefusedAsync(setup.Owner, CandidatesPath(draft, Referee, "Ekwaro"), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
    }

    [Fact]
    public async Task The_number_of_queries_doesnt_grow_with_the_people_found()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        foreach (var name in new[] { "Richard", "Agnes", "Charles", "Esther" })
        {
            await LicensedAsync(setup.Tenant, name, "Ekwaro", _matchday.AddDays(-1), Referee);
        }

        var one = await QueriesAsync("Richard");
        var many = await QueriesAsync("Ekwaro");

        (one.Found, many.Found).ShouldBe((1, 4));
        one.Queries.ShouldBeGreaterThan(0);
        many.Queries.ShouldBe(one.Queries);

        async Task<(int Found, int Queries)> QueriesAsync(string text)
        {
            using var request = new Activity("official-candidates-queries").SetIdFormat(ActivityIdFormat.W3C);
            var queries = 0;
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Npgsql",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStarted = started => queries += started.TraceId == request.TraceId ? 1 : 0,
            };
            ActivitySource.AddActivityListener(listener);
            request.Start();
            await using var scope = App.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
            var (found, _) = await scope.ServiceProvider.GetRequiredService<ListOfficialCandidatesHandler>().HandleAsync(contest, Referee, text, Ct);
            return (found!.Items.Count, queries);
        }
    }

    // D19: a manager of the competition alone searches; a contest of another competition is a time to them.
    [Fact]
    public async Task A_competitions_manager_searches_without_reading_people_and_a_scorer_doesnt()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var cupTie = (await ContestsAsync(setup.Tenant)).First(c => c.EditionId == cup.Edition);
        await ScheduleAsync(cup, cupTie.Id, "2027-03-20", "14:00");
        await PostOkAsync(cup.Owner, PublishPath(cup), new { contestIds = new[] { cupTie.Id } });
        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"""
             UPDATE operations.contests SET starts_at = o.starts_at, planned_end_at = o.planned_end_at, local_date = o.local_date
             FROM operations.contests o WHERE operations.contests.id = {cupTie.Id} AND o.id = {contest.Id}
             """,
            Ct));
        await AssignedAsync(setup.Owner, contest.Id, await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", Referee), Referee);
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, cup.League);
        using var scorer = await ScopedAsync("patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, cupTie.Id);

        var hidden = Items(await manager.ReadJsonAsync(CandidatesPath(cupTie.Id, Referee, "Ekwaro"), Ct)).ShouldHaveSingleItem().GetProperty("conflict");
        hidden.GetProperty("contest").ValueKind.ShouldBe(JsonValueKind.Null);
        Text(hidden.GetProperty("schedule"), "localTime").ShouldBe("14:00");
        await SearchRefusedAsync(manager, CandidatesPath(contest.Id, Referee, "Ekwaro"), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await SearchRefusedAsync(scorer, CandidatesPath(cupTie.Id, Referee, "Ekwaro"), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    private static object Body(Guid person) => new { personId = person, role = Referee };

    private static string CandidatesPath(Guid contest, string role, string q) => $"{OfficialsPath(contest)}/candidates?role={role}&q={q}";

    private static List<(string?, string?)> Reviews(JsonElement element) =>
        [.. Items(element, "reviews").Select(r => (Text(r, "code"), r.GetProperty("team") is { ValueKind: JsonValueKind.Object } team ? Text(team, "name") : null))];

    private static (string?, string?, string?, string?, string?) Describe(JsonElement candidate) => (
        Text(candidate.GetProperty("person"), "displayName"), Text(candidate, "status"), Text(candidate, "profileStatus"),
        Text(candidate, "licenceValidUntil"), Text(candidate, "assignedRole"));

    private static Task<JsonElement> ReviewRequiredAsync(HttpClient client, Guid contest, Guid person) =>
        RefusedAsync(client, OfficialsPath(contest), Body(person), HttpStatusCode.UnprocessableEntity, "OFFICIAL_REVIEW_REQUIRED");

    private static async Task<JsonElement> ConfirmedAsync(HttpClient client, Guid contest, Guid person)
    {
        using var response = await client.PostAsJsonAsync(
            OfficialsPath(contest), new { personId = person, role = Referee, reviewed = true }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task SearchRefusedAsync(HttpClient client, string path, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(path, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }

    private static async Task<((Guid Id, string? Name) Home, (Guid Id, string? Name) Away)> SidesAsync(HttpClient client, Guid contest)
    {
        var read = await client.ReadJsonAsync($"/api/admin/v1/contests/{contest}", Ct);
        return (Side("home"), Side("away"));

        (Guid, string?) Side(string side) => (Id(read.GetProperty(side).GetProperty("team")), Text(read.GetProperty(side).GetProperty("team"), "name"));
    }
}
