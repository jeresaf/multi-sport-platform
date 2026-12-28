using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Platform.Domain.Audit;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary><c>/contests/{contestId}/officials</c> (S11-T3a; D4, D5): assigning, removing and reading a contest's officials.</summary>
public sealed class ContestOfficialTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _referee = "REFEREE";
    private const string _assistant = "ASSISTANT_REFEREE";
    private const string _licenceNumber = "KMSA-REF-0417";

    private static readonly DateOnly _validUntil = new(2027, 6, 30);

    // Spec T3: the assignment keeps the grade and licence day it was made with when the profile changes later.
    [Fact]
    public async Task An_official_is_assigned_removed_and_assigned_again_and_each_keeps_what_it_was_judged_on()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee, _assistant);
        var winnie = await OfficialAsync(setup.Tenant, "Winnie", "Nambooze", _assistant);
        var version = (await setup.Owner.ReadJsonAsync($"/api/admin/v1/contests/{contest}", Ct)).GetProperty("version").GetUInt32();

        var first = await AssignedAsync(setup.Owner, contest, richard, _referee);
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await AssignedAsync(setup.Owner, contest, winnie, _assistant);
        await ChangeAsync(setup.Tenant, richard, person => person.UpdateOfficialProfile(
            person.OfficialProfiles.Single().Id, [new(Football, _referee, "Class 2", null, null), new(Football, _assistant, "Class 3", null, null)]));

        first.EnumerateObject().Select(p => p.Name).ShouldBe(
            ["id", "person", "role", "status", "grade", "licenceValidUntil", "assignedByKind", "assignedById", "assignedAt", "removal"]);
        first.GetProperty("person").EnumerateObject().Select(p => p.Name).ShouldBe(["id", "displayName"]);
        var listed = await ListAsync(setup.Owner, contest);
        listed.Select(Summary).ShouldBe(
        [
            ("Richard Ekwaro", _referee, "ASSIGNED", "Class 1", "2027-06-30", null),
            ("Winnie Nambooze", _assistant, "ASSIGNED", "Class 1", "2027-06-30", null),
        ]);
        listed[0].GetRawText().ShouldBe(first.GetRawText());

        App.Clock.Advance(TimeSpan.FromMinutes(1));
        var removed = await PostOkAsync(setup.Owner, RemovePath(contest, Id(first)), new { reason = " Travelling that day " });
        Summary(removed).ShouldBe(("Richard Ekwaro", _referee, "REMOVED", "Class 1", "2027-06-30", "Travelling that day"));
        await RefusedAsync(setup.Owner, RemovePath(contest, Id(first)), new { reason = "Twice" }, HttpStatusCode.Conflict, "OFFICIAL_ASSIGNMENT_REMOVED");
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await AssignedAsync(setup.Owner, contest, richard, _assistant);

        (await ListAsync(setup.Owner, contest)).Select(Summary).ShouldBe(
        [
            ("Winnie Nambooze", _assistant, "ASSIGNED", "Class 1", "2027-06-30", null),
            ("Richard Ekwaro", _assistant, "ASSIGNED", "Class 3", null, null),
            ("Richard Ekwaro", _referee, "REMOVED", "Class 1", "2027-06-30", "Travelling that day"),
        ]);

        // Officials aren't the contest's own row: someone editing the contest isn't disturbed.
        (await setup.Owner.ReadJsonAsync($"/api/admin/v1/contests/{contest}", Ct)).GetProperty("version").GetUInt32().ShouldBe(version);

        var entries = await AuditEntriesAsync();
        entries.ShouldAllBe(e => e.EntityType == "ContestOfficial" && !e.Metadata!.Contains("Ekwaro") && !e.Metadata.Contains(_licenceNumber));
        entries.Where(e => e.EntityId == Id(first)).Select(e => (e.ActionCode, e.Outcome, e.Reason)).ShouldBe(
            [
                ("contest.official.assign", AuditOutcome.Success, null),
                ("contest.official.remove", AuditOutcome.Success, "Travelling that day"),
                ("contest.official.remove", AuditOutcome.Failure, "Twice"),
            ],
            ignoreOrder: true);
        entries.Where(e => e.EntityId == Id(first)).ShouldAllBe(e => e.Metadata!.Contains(richard.ToString()) && e.Metadata.Contains(contest.ToString()));
    }

    // Spec T3: a person without the capability is refused.
    [Fact]
    public async Task Only_an_active_person_with_the_role_in_an_active_profile_is_assigned()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var retired = await OfficialAsync(setup.Tenant, "Moses", "Ekwaro", _referee);
        await ChangeAsync(setup.Tenant, retired, person => person.ChangeOfficialProfileStatus(
            person.OfficialProfiles.Single().Id, ProfileStatus.Retired, "Stepped down", SystemActor.Instance, RegistryTestData.Now));
        var archived = await OfficialAsync(setup.Tenant, "Florence", "Ekwaro", _referee);
        await ChangeAsync(setup.Tenant, archived, person => person.ChangeStatus(
            PersonTransition.Archive, "Recorded twice", SystemActor.Instance, RegistryTestData.Now));
        var unqualified = new Dictionary<string, Guid>
        {
            ["no profile"] = (await RegistryTestData.SavePersonAsync(App.Services, setup.Tenant, RegistryTestData.IvanMukasa, Ct)).Id,
            ["another role"] = await OfficialAsync(setup.Tenant, "Winnie", "Nambooze", _assistant),
            ["retired"] = retired,
            ["archived"] = archived,
            ["another tenant's"] = await OfficialAsync(elssc, "Henry", "Ekwaro", _referee),
            ["unknown"] = Guid.CreateVersion7(),
        };

        foreach (var (why, person) in unqualified)
        {
            var problem = await RefusedAsync(
                setup.Owner, OfficialsPath(contest), new { personId = person, role = _referee }, HttpStatusCode.UnprocessableEntity, "OFFICIAL_NOT_QUALIFIED");
            FieldOf(problem).ShouldBe("personId", why);
        }

        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee);
        FieldOf(await RefusedAsync(
            setup.Owner, OfficialsPath(contest), new { personId = richard, role = "UMPIRE" }, HttpStatusCode.UnprocessableEntity, "OFFICIAL_ROLE_UNKNOWN"))
            .ShouldBe("role");
        foreach (var invalid in new object[] { new { role = _referee }, new { personId = richard } })
        {
            await RefusedAsync(setup.Owner, OfficialsPath(contest), invalid, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        }

        await RefusedAsync(
            setup.Owner, OfficialsPath(contest), new { personId = richard, role = _referee, grade = "FIFA" }, HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");

        (await ListAsync(setup.Owner, contest)).ShouldBeEmpty();
        (await AuditEntriesAsync()).Count(e => e.ErrorCode == "OFFICIAL_NOT_QUALIFIED" && e.Metadata!.Contains(contest.ToString())).ShouldBe(unqualified.Count);
    }

    // Spec T3: a full role is refused. The definition has at most two assistants and no maximum for referees.
    [Fact]
    public async Task A_role_takes_the_definitions_maximum_and_a_person_one_role()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var people = new List<Guid>();
        foreach (var name in new[] { "Richard", "Agnes", "Charles", "Esther" })
        {
            people.Add(await OfficialAsync(setup.Tenant, name, "Ekwaro", _referee, _assistant));
        }

        var first = await AssignedAsync(setup.Owner, contest, people[0], _assistant);
        await AssignedAsync(setup.Owner, contest, people[1], _assistant);
        FieldOf(await AssignRefusedAsync(setup.Owner, contest, people[2], _assistant, "OFFICIAL_ROLE_FULL")).ShouldBe("role");
        await AssignRefusedAsync(setup.Owner, contest, people[0], _referee, "OFFICIAL_ALREADY_ASSIGNED");
        await AssignedAsync(setup.Owner, contest, people[2], _referee);
        await AssignedAsync(setup.Owner, contest, people[3], _referee);

        await PostOkAsync(setup.Owner, RemovePath(contest, Id(first)), new { reason = "Injured" });
        await AssignedAsync(setup.Owner, contest, await OfficialAsync(setup.Tenant, "Winnie", "Nambooze", _assistant), _assistant);
    }

    // Spec T3: an overlap is refused, across competitions, and the other contest is named only to who may read it.
    [Fact]
    public async Task An_official_is_at_one_contest_at_a_time()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (first, sameTime) = (contests[0], contests[1]);
        var cup = await SecondEditionAsync(setup);
        await StartAsync(cup);
        var cupTie = (await ContestsAsync(setup.Tenant)).First(c => c.EditionId == cup.Edition);
        await ScheduleAsync(cup, cupTie.Id, "2027-02-06", "19:00");
        await PostOkAsync(cup.Owner, PublishPath(cup), new { contestIds = new[] { cupTie.Id } });
        var moses = await CreateMemberAsync(
            App.Services, setup.Tenant, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, cup.League));
        using var cupManager = App.ClientFor(moses.UserId, setup.Tenant);
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee);
        await AssignedAsync(setup.Owner, first.Id, richard, _referee);
        await AssignedAsync(cupManager, cupTie.Id, richard, _referee);

        var clash = (await AssignRefusedAsync(setup.Owner, sameTime.Id, richard, _referee, "OFFICIAL_CONFLICT")).GetProperty("conflict");
        (Id(clash.GetProperty("contest")), Text(clash.GetProperty("contest"), "competitionName")).ShouldBe((first.Id, "Metro Football League"));
        Text(clash.GetProperty("schedule"), "localTime").ShouldBe("14:00");

        // The cup has the league's teams: let them clash, so only the official is refused.
        using var policy = await setup.Owner.PutAsJsonAsync(
            "/api/admin/v1/fixture-policies",
            new { entrantConflict = "WARN", entrantGapMinutes = 0, venueConflict = "WARN", venueBufferMinutes = 0, version = 0 },
            Ct);
        policy.StatusCode.ShouldBe(HttpStatusCode.OK, await policy.Content.ReadAsStringAsync(Ct));

        // One minute into the first, then from the minute it ends.
        var end = TimeZoneInfo.ConvertTime(first.PlannedEndAt!.Value, TimeZoneInfo.FindSystemTimeZoneById("Africa/Kampala"));
        await RemoveAllAsync(setup.Owner, cupTie.Id);
        await RescheduleAsync(cup, cupTie.Id, end.AddMinutes(-1));
        var hidden = (await AssignRefusedAsync(cupManager, cupTie.Id, richard, _referee, "OFFICIAL_CONFLICT")).GetProperty("conflict");
        hidden.GetProperty("contest").ValueKind.ShouldBe(JsonValueKind.Null, "the league isn't theirs");
        Text(hidden.GetProperty("schedule"), "localTime").ShouldBe("14:00");
        await RescheduleAsync(cup, cupTie.Id, end);
        await AssignedAsync(cupManager, cupTie.Id, richard, _referee);
    }

    [Fact]
    public async Task A_contest_that_is_off_holds_no_official_and_a_postponed_one_keeps_and_takes_them()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (first, sameTime) = (contests[0].Id, contests[1].Id);
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee);
        await AssignedAsync(setup.Owner, first, richard, _referee);

        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{first}/postpone", new { reason = "The ground is flooded" });
        await AssignedAsync(setup.Owner, sameTime, richard, _referee);
        (await ListAsync(setup.Owner, first)).ShouldHaveSingleItem();
        await RemoveAllAsync(setup.Owner, first);
        await AssignedAsync(setup.Owner, first, richard, _referee);

        await RemoveAllAsync(setup.Owner, sameTime);
        foreach (var (status, holds) in new[] { ("ABANDONED", false), ("CANCELLED", false), ("LIVE", true), ("ENDED", true) })
        {
            await PublishContestAsync(setup, first, status);
            await SameTimeAsync(first, sameTime);
            if (holds)
            {
                await AssignRefusedAsync(setup.Owner, sameTime, richard, _referee, "OFFICIAL_CONFLICT");
            }
            else
            {
                await AssignedAsync(setup.Owner, sameTime, richard, _referee);
                await RemoveAllAsync(setup.Owner, sameTime);
            }
        }

        Task SameTimeAsync(Guid contest, Guid other) => ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"""
             UPDATE operations.contests SET starts_at = o.starts_at, planned_end_at = o.planned_end_at, local_date = o.local_date
             FROM operations.contests o WHERE operations.contests.id = {contest} AND o.id = {other}
             """,
            Ct));
    }

    [Fact]
    public async Task Officials_change_until_the_contest_is_over_or_off()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0].Id;
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee);
        foreach (var status in new[] { "NOT_STARTED", "POSTPONED", "DELAYED", "LIVE", "INTERRUPTED", "SUSPENDED" })
        {
            await PublishContestAsync(setup, contest, status);
            await AssignedAsync(setup.Owner, contest, richard, _referee);
            await RemoveAllAsync(setup.Owner, contest);
        }

        await AssignedAsync(setup.Owner, contest, richard, _referee);
        foreach (var status in new[] { "ENDED", "CLOSED", "ABANDONED", "CANCELLED" })
        {
            await PublishContestAsync(setup, contest, status);
            await BothRefusedAsync(HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        }

        await PublishContestAsync(setup, contest, "NOT_STARTED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await BothRefusedAsync(HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await BothRefusedAsync(HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
        (await ListAsync(setup.Owner, contest)).Count(o => Text(o, "status") == "ASSIGNED").ShouldBe(1);

        async Task BothRefusedAsync(HttpStatusCode status, string code)
        {
            var assignment = Id((await ListAsync(setup.Owner, contest))[0]);
            await RefusedAsync(setup.Owner, OfficialsPath(contest), new { personId = richard, role = _referee }, status, code);
            await RefusedAsync(setup.Owner, RemovePath(contest, assignment), new { reason = "Injured" }, status, code);
        }
    }

    // Spec T3: two assignments at once can't book one official twice, nor fill a role past its maximum.
    [Fact]
    public async Task Assignments_at_once_book_an_official_and_a_place_once()
    {
        var setup = await PublishedAsync(entrants: 6);
        var contests = (await ContestsAsync(setup.Tenant)).Where(c => c.RoundNumber == 1).Select(c => c.Id).ToList();
        contests.Count.ShouldBe(3);
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee);
        var assistants = new List<Guid>();
        foreach (var name in new[] { "Agnes", "Charles", "Esther", "Winnie" })
        {
            assistants.Add(await OfficialAsync(setup.Tenant, name, "Nambooze", _assistant));
        }

        (await CodesAsync(contests.Select(contest => (contest, richard, _referee)))).ShouldBe([null, "OFFICIAL_CONFLICT", "OFFICIAL_CONFLICT"], ignoreOrder: true);
        (await CodesAsync(assistants.Select(person => (contests[0], person, _assistant))))
            .ShouldBe([null, null, "OFFICIAL_ROLE_FULL", "OFFICIAL_ROLE_FULL"], ignoreOrder: true);
        var twice = await OfficialAsync(setup.Tenant, "Florence", "Nambooze", _assistant);
        (await CodesAsync(Enumerable.Repeat((contests[1], twice, _assistant), 2))).ShouldBe([null, "OFFICIAL_ALREADY_ASSIGNED"], ignoreOrder: true);

        async Task<string?[]> CodesAsync(IEnumerable<(Guid Contest, Guid Person, string Role)> asked) =>
            await Task.WhenAll(asked.Select(async a =>
            {
                using var response = await setup.Owner.PostAsJsonAsync(OfficialsPath(a.Contest), new { personId = a.Person, role = a.Role }, Ct);
                var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
                return response.StatusCode == HttpStatusCode.Created ? null : Text(body, "code");
            }));
    }

    // D19: the manager changes officials, the scorer reads them.
    [Fact]
    public async Task A_manager_changes_their_competitions_officials_and_a_scorer_only_reads_them()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        var (contest, other) = (contests[0].Id, contests[1].Id);
        var women = await LeagueAsync(setup.Owner, "Metro Women's League");
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var elsewhere = await ScopedAsync("grace.atim@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, women);
        using var scorer = await ScopedAsync("patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, contest);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee);
        var body = new { personId = richard, role = _referee };
        var assignment = Id(await AssignedAsync(manager, contest, richard, _referee));

        foreach (var denied in new[] { elsewhere, scorer, teamManager })
        {
            await RefusedAsync(denied, OfficialsPath(contest), body, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await RefusedAsync(denied, RemovePath(contest, assignment), new { reason = "Injured" }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        (await ListAsync(scorer, contest)).ShouldHaveSingleItem();
        await ReadRefusedAsync(scorer, other, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await ReadRefusedAsync(teamManager, contest, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await ReadRefusedAsync(stranger, contest, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(stranger, OfficialsPath(contest), body, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await RefusedAsync(stranger, RemovePath(contest, assignment), new { reason = "Injured" }, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");

        // An assignment is reached through its own contest, and removed with a reason.
        await RefusedAsync(manager, RemovePath(other, assignment), new { reason = "Injured" }, HttpStatusCode.NotFound, "OFFICIAL_ASSIGNMENT_NOT_FOUND");
        await RefusedAsync(manager, RemovePath(contest, assignment), new { }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        await PostOkAsync(manager, RemovePath(contest, assignment), new { reason = "Injured" });

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    [Fact]
    public async Task A_draft_has_no_officials()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var draft = (await ContestsAsync(setup.Tenant))[0].Id;
        var richard = await OfficialAsync(setup.Tenant, "Richard", "Ekwaro", _referee);

        await RefusedAsync(setup.Owner, OfficialsPath(draft), new { personId = richard, role = _referee }, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await ReadRefusedAsync(setup.Owner, draft, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
    }

    private static string OfficialsPath(Guid contest) => $"/api/admin/v1/contests/{contest}/officials";

    private static string RemovePath(Guid contest, Guid assignment) => $"{OfficialsPath(contest)}/{assignment}/remove";

    private static async Task<List<JsonElement>> ListAsync(HttpClient client, Guid contest) =>
        Items(await client.ReadJsonAsync(OfficialsPath(contest), Ct));

    private static (string?, string?, string?, string?, string?, string?) Summary(JsonElement official) => (
        Text(official.GetProperty("person"), "displayName"), Text(official, "role"), Text(official, "status"), Text(official, "grade"),
        Text(official, "licenceValidUntil"), official.GetProperty("removal") is { ValueKind: JsonValueKind.Object } removal ? Text(removal, "reason") : null);

    private static string? FieldOf(JsonElement problem) => Text(Items(problem, "errors").ShouldHaveSingleItem(), "field");

    private static async Task<JsonElement> AssignedAsync(HttpClient client, Guid contest, Guid person, string role)
    {
        using var response = await client.PostAsJsonAsync(OfficialsPath(contest), new { personId = person, role }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static Task<JsonElement> AssignRefusedAsync(HttpClient client, Guid contest, Guid person, string role, string code) =>
        RefusedAsync(client, OfficialsPath(contest), new { personId = person, role }, HttpStatusCode.Conflict, code);

    private static async Task<JsonElement> RefusedAsync(HttpClient client, string path, object body, HttpStatusCode status, string code)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    private static async Task ReadRefusedAsync(HttpClient client, Guid contest, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(OfficialsPath(contest), Ct);
        await response.ShouldBeProblemAsync(status, code);
    }

    private static async Task RemoveAllAsync(HttpClient client, Guid contest)
    {
        foreach (var official in (await ListAsync(client, contest)).Where(o => Text(o, "status") == "ASSIGNED"))
        {
            await PostOkAsync(client, RemovePath(contest, Id(official)), new { reason = "Reassigned" });
        }
    }

    private static Task<JsonElement> RescheduleAsync(Setup setup, Guid contest, DateTimeOffset local) => PostOkAsync(
        setup.Owner,
        $"{FixturesPath(setup)}/{contest}/reschedule",
        new { date = $"{local:yyyy-MM-dd}", time = $"{local:HH:mm}", reason = "The ground is shared", conflictsReviewed = true });

    private async Task<Guid> OfficialAsync(Guid tenant, string firstName, string lastName, params string[] roles)
    {
        var person = RegistryTestData.NewPerson(new PersonBiodata(firstName, lastName));
        person.AddOfficialProfile(
            [.. roles.Select(role => new OfficialCapabilityDetails(Football, role, "Class 1", _licenceNumber, _validUntil))],
            SystemActor.Instance,
            RegistryTestData.Now).IsSuccess.ShouldBeTrue();
        await using var scope = RegistryTestData.ScopeFor(App.Services, tenant, out var context);
        context.Add(person);
        await context.SaveChangesAsync(Ct);
        return person.Id;
    }

    private async Task ChangeAsync(Guid tenant, Guid personId, Func<Person, SportsPlatform.BuildingBlocks.Results.Result> change)
    {
        await using var scope = RegistryTestData.ScopeFor(App.Services, tenant, out var context);
        var person = await context.Set<Person>().Include(p => p.OfficialProfiles).ThenInclude(o => o.Capabilities).SingleAsync(p => p.Id == personId, Ct);
        change(person).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    private async Task<List<AuditEntry>> AuditEntriesAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode.StartsWith("contest.official.", StringComparison.Ordinal))];
    }
}
