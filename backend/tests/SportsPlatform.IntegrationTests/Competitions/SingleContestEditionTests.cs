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
using SportsPlatform.IntegrationTests.MatchOperations;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.TeamOperations;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using RegistryTeamStatus = SportsPlatform.Modules.Registry.Domain.Teams.TeamStatus;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// <c>edition.quick_create</c> (S10 D20, T4a): one request gives a started edition whose one contest is ready to generate; a
/// refusal leaves only its audit entry; two at once; and who may.
/// </summary>
public sealed class SingleContestEditionTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    [Fact]
    public async Task One_request_gives_a_started_edition_with_its_contest_drawn_as_sent_and_ready_to_generate()
    {
        var (tenant, owner, league, home, away) = await FriendliesAsync();

        using var response = await PostAsync(owner, league, Body(home, away));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var edition = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = IdOf(edition);
        response.Headers.Location!.ToString().ShouldBe(EditionPath(league, id));
        response.Headers.ETag.ShouldNotBeNull();
        (Text(edition, "label"), Text(edition, "startDate"), Text(edition, "endDate"), Text(edition, "entryMode"), Text(edition, "status"))
            .ShouldBe(("Ntinda Swifts – Kisaasi Kestrels FC 2027-02-06", "2027-02-06", "2027-02-06", "DIRECT", "IN_PROGRESS"));
        Text(edition, "slug").ShouldBe("ntinda-swifts-kisaasi-kestrels-fc-2027-02-06");
        var rules = edition.GetProperty("rules");
        (Text(rules.GetProperty("template"), "code"), Text(rules.GetProperty("format"), "code"), rules.GetProperty("currentVersion").GetInt32())
            .ShouldBe(("FOOTBALL_CUP", "SINGLE_CONTEST", 1));
        (await owner.ReadJsonAsync(EditionPath(league, id), Ct)).GetRawText().ShouldBe(edition.GetRawText());

        var structure = await owner.ReadJsonAsync($"{EditionPath(league, id)}/structure", Ct);
        (Text(structure, "status"), structure.GetProperty("stale").GetBoolean()).ShouldBe(("PUBLISHED", false));

        // The histories and events are those of the same steps taken one by one.
        await using (ScopeFor(App.Services, tenant, out var context))
        {
            (await context.Set<EditionStatusChange>().OrderBy(c => c.OccurredAt).ThenBy(c => c.ToStatus).Select(c => c.ToStatus).ToListAsync(Ct))
                .ShouldBe([EditionStatus.Draft, EditionStatus.InProgress], ignoreOrder: true);
            (await context.Set<StructureStatusChange>().Select(c => c.ToStatus).ToListAsync(Ct))
                .ShouldBe([StructureStatus.Draft, StructureStatus.Published], ignoreOrder: true);
            (await context.Set<Registration>().Select(r => new { r.TeamId, r.Status, r.Source }).ToListAsync(Ct))
                .Select(r => (r.TeamId, r.Status, r.Source))
                .ShouldBe([(home, RegistrationStatus.Approved, RegistrationSource.Direct), (away, RegistrationStatus.Approved, RegistrationSource.Direct)], ignoreOrder: true);
            (await context.Set<Roster>().CountAsync(Ct)).ShouldBe(2);
            var events = await context.Set<OutboxMessage>().Where(m => m.EventName != "AuditRecorded").OrderBy(m => m.Sequence).ToListAsync(Ct);
            events.Where(m => m.AggregateId == id).Select(m => m.EventName).ShouldBe(["EditionRulesFrozen", "StageStructurePublished"]);
            events.Count(m => m.EventName == "RegistrationApproved").ShouldBe(2);
        }

        var setup = new Setup(tenant, owner, league, id, [home, away], []);
        (await GenerateAsync(setup)).GetProperty("created").GetInt32().ShouldBe(1);
        (await GenerateAsync(setup)).GetProperty("created").GetInt32().ShouldBe(0);
        var contest = (await ContestsAsync(tenant)).ShouldHaveSingleItem();
        contest.Participants.OrderBy(p => p.Side).Select(p => p.TeamId).ShouldBe([home, away]);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "edition.quick_create");
        (entry.EntityType, entry.EntityId, entry.Outcome).ShouldBe(("Edition", id, AuditOutcome.Success));
        entry.Metadata.ShouldNotBeNull().ShouldContain(home.ToString());
    }

    [Fact]
    public async Task The_order_sent_decides_who_is_at_home_and_an_inactive_team_and_a_past_day_are_taken()
    {
        var (tenant, owner, league, home, away) = await FriendliesAsync();
        var resting = await TeamAsync(tenant, "Bukoto Comets FC", RegistryTeamStatus.Inactive);
        foreach (var (first, second) in new[] { (home, away), (away, home), (resting, home) })
        {
            var edition = await CreatedAsync(owner, league, Body(first, second, date: "2025-03-01"));
            await GenerateAsync(new Setup(tenant, owner, league, IdOf(edition), [], []));
            (await ContestsAsync(tenant)).Single(c => c.EditionId == IdOf(edition)).Participants
                .OrderBy(p => p.Side).Select(p => p.TeamId).ShouldBe([first, second]);
        }
    }

    [Fact]
    public async Task A_refusal_leaves_nothing_but_its_audit_entry()
    {
        var (tenant, owner, league, home, away) = await FriendliesAsync();
        var testball = IdOf(await CreateCompetitionAsync(owner, MetroFootballLeague()));
        var inactive = await SaveCompetitionAsync(App.Services, tenant, "Metro Summer Series", status: CompetitionStatus.Inactive);
        var otherSport = (await TeamRequests.SaveTeamAsync(App.Services, tenant, "Kireka Kingfishers TC")).Id;
        var suspended = await TeamAsync(tenant, "Nakawa Nomads FC", RegistryTeamStatus.Suspended);
        var disbanded = await TeamAsync(tenant, "Kansanga Harriers FC", RegistryTeamStatus.Disbanded);
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var foreign = await TeamAsync(elssc, "Bugolobi School FC");
        var before = await CountsAsync(tenant);

        var refusals = new List<(Guid Competition, object Body, HttpStatusCode Status, string Code, string? Field)>
        {
            (Guid.CreateVersion7(), Body(home, away), HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND", null),
            (inactive.Id, Body(home, away), HttpStatusCode.Conflict, "COMPETITION_UNAVAILABLE", null),
            (league, Body(home, away, template: "FOOTBALL_FESTIVAL"), HttpStatusCode.UnprocessableEntity, "EDITION_TEMPLATE_NOT_FOUND", "template.code"),
            (testball, Body(home, away), HttpStatusCode.UnprocessableEntity, "EDITION_TEMPLATE_VARIANT_MISMATCH", "template.code"),
            (league, Body(Guid.CreateVersion7(), away), HttpStatusCode.UnprocessableEntity, "REGISTRATION_TEAM_NOT_FOUND", "homeTeamId"),
            (league, Body(home, foreign), HttpStatusCode.UnprocessableEntity, "REGISTRATION_TEAM_NOT_FOUND", "awayTeamId"),
            (league, Body(home, otherSport), HttpStatusCode.UnprocessableEntity, "REGISTRATION_TEAM_VARIANT_MISMATCH", "awayTeamId"),
            (league, Body(suspended, away), HttpStatusCode.Conflict, "REGISTRATION_TEAM_UNAVAILABLE", "homeTeamId"),
            (league, Body(home, disbanded), HttpStatusCode.Conflict, "REGISTRATION_TEAM_UNAVAILABLE", "awayTeamId"),
        };
        foreach (var (competition, body, status, code, field) in refusals)
        {
            using var response = await PostAsync(owner, competition, body);
            var problem = await response.ShouldBeProblemAsync(status, code);
            if (field is not null)
            {
                FieldsOf(problem).ShouldBe([field]);
            }
        }

        (await CountsAsync(tenant)).ShouldBe(before);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "edition.quick_create")
            .Select(e => (e.Outcome, e.ErrorCode))
            .ShouldBe(refusals.Select(r => (AuditOutcome.Failure, (string?)r.Code)), ignoreOrder: true);
    }

    [Fact]
    public async Task The_same_teams_on_one_day_need_another_label()
    {
        var (tenant, owner, league, home, away) = await FriendliesAsync();
        var first = await CreatedAsync(owner, league, Body(home, away));
        var before = await CountsAsync(tenant);

        using var second = await PostAsync(owner, league, Body(home, away));

        var problem = await second.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_LABEL_TAKEN");
        FieldsOf(problem).ShouldBe(["label"]);
        IdOf(problem.GetProperty("heldBy")).ShouldBe(IdOf(first));
        (await CountsAsync(tenant)).ShouldBe(before);
        await ShouldHaveOneRefusalAsync(AuditOutcome.Failure, "EDITION_LABEL_TAKEN");
        Text(await CreatedAsync(owner, league, Body(home, away, label: " Return match ")), "label").ShouldBe("Return match");
    }

    [Theory]
    [InlineData("""{ "homeTeamId": "H", "awayTeamId": "A", "template": { "code": "FOOTBALL_CUP" } }""", "date")]
    [InlineData("""{ "date": "2027-02-06", "awayTeamId": "A", "template": { "code": "FOOTBALL_CUP" } }""", "homeTeamId")]
    [InlineData("""{ "date": "2027-02-06", "homeTeamId": "H", "template": { "code": "FOOTBALL_CUP" } }""", "awayTeamId")]
    [InlineData("""{ "date": "2027-02-06", "homeTeamId": "H", "awayTeamId": "H", "template": { "code": "FOOTBALL_CUP" } }""", "awayTeamId")]
    [InlineData("""{ "date": "2027-02-06", "homeTeamId": "H", "awayTeamId": "A" }""", "template.code")]
    [InlineData("""{ "date": "2027-02-06", "homeTeamId": "H", "awayTeamId": "A", "template": { "code": " " } }""", "template.code")]
    [InlineData("""{ "date": "2027-02-06", "homeTeamId": "H", "awayTeamId": "A", "template": { "code": "FOOTBALL_CUP" }, "label": " " }""", "label")]
    [InlineData("""{ "date": "2027-02-06", "homeTeamId": "H", "awayTeamId": "A", "template": { "code": "FOOTBALL_CUP", "version": 1 } }""", null, "VALIDATION_MALFORMED_REQUEST")]
    public async Task The_body_is_checked_on_each_field(string body, string? field, string code = "VALIDATION_INVALID_REQUEST")
    {
        var (_, owner, league, home, away) = await FriendliesAsync();
        var json = body.Replace("\"H\"", $"\"{home}\"", StringComparison.Ordinal).Replace("\"A\"", $"\"{away}\"", StringComparison.Ordinal);

        using var response = await PostAsync(owner, league, JsonSerializer.Deserialize<JsonElement>(json));

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code);
        if (field is not null)
        {
            FieldsOf(problem).ShouldBe([field]);
        }
    }

    // STANDARD allows eight active editions; both requests wait on the editions' lock before counting.
    [Fact]
    public async Task Two_at_once_with_one_place_left_give_one_edition()
    {
        var (tenant, owner, league, home, away) = await FriendliesAsync();
        for (var year = 2020; year < 2027; year++)
        {
            await SaveEditionAsync(App.Services, tenant, league, $"{year}");
        }

        var answers = await MembershipRequests.AllUnderLockAsync(
            App.Services, tenant, $"competition.editions:{tenant}",
            () => PostAsync(owner, league, Body(home, away)),
            () => PostAsync(owner, league, Body(away, home)));

        answers.Select(a => a.StatusCode).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Forbidden], ignoreOrder: true);
        await answers.Single(a => a.StatusCode == HttpStatusCode.Forbidden)
            .ShouldBeProblemAsync(HttpStatusCode.Forbidden, "ENTITLEMENT_QUOTA_EXCEEDED");
        (await CountsAsync(tenant)).ShouldBe((8, 2, 1));
        await ShouldHaveOneRefusalAsync(AuditOutcome.Denied, "ENTITLEMENT_QUOTA_EXCEEDED");
        Array.ForEach(answers, a => a.Dispose());
    }

    // The competition is read again once the editions' lock is held.
    [Fact]
    public async Task A_competition_that_stops_being_active_meanwhile_takes_no_edition()
    {
        var (tenant, owner, league, home, away) = await FriendliesAsync();
        await using var scope = ScopeFor(App.Services, tenant, out var holding);
        await using var held = await holding.Database.BeginTransactionAsync(Ct);
        var key = $"competition.editions:{tenant}";
        await holding.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", Ct);

        var request = PostAsync(owner, league, Body(home, away));
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (await holding.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())").SingleAsync(Ct) == 0)
        {
            request.IsCompleted.ShouldBeFalse("The request finished without waiting for the lock.");
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The request never waited for the lock.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }

        await MoveCompetitionAsync(owner, league, "INACTIVE", "No friendlies this month");
        await held.CommitAsync(Ct);

        using var refused = await request;
        await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_UNAVAILABLE");
        (await CountsAsync(tenant)).ShouldBe((0, 0, 0));
        await ShouldHaveOneRefusalAsync(AuditOutcome.Failure, "COMPETITION_UNAVAILABLE");
    }

    [Fact]
    public async Task A_competition_manager_adds_one_in_their_competition_alone_and_others_can_t()
    {
        var (tenant, owner, league, home, away) = await FriendliesAsync();
        var other = await LeagueAsync(owner, "Metro Women's League");
        using var manager = App.ClientFor((await CreateMemberAsync(
            App.Services, tenant, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, league))).UserId, tenant);
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        using (var elsewhere = await PostAsync(manager, other, Body(home, away)))
        {
            await elsewhere.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        foreach (var role in new[] { IdentityRoles.Registrar, IdentityRoles.Viewer })
        {
            using var denied = await PostAsync(await MemberAsync(tenant, "kmsa", role), league, Body(home, away));
            await denied.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var foreign = await PostAsync(stranger, league, Body(home, away)))
        {
            await foreign.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
        }

        Text(await CreatedAsync(manager, league, Body(home, away)), "status").ShouldBe("IN_PROGRESS");
    }

    private static Dictionary<string, object?> Body(
        Guid home, Guid away, string date = "2027-02-06", string template = "FOOTBALL_CUP", string? label = null) => new()
        {
            ["date"] = date,
            ["homeTeamId"] = home,
            ["awayTeamId"] = away,
            ["template"] = new { code = template },
            ["label"] = label,
        };

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid competition, object body) =>
        client.PostAsJsonAsync($"{EditionsPath(competition)}/single-contest", body, Ct);

    private static async Task<JsonElement> CreatedAsync(HttpClient client, Guid competition, object body)
    {
        using var response = await PostAsync(client, competition, body);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>KMSA, its owner, the competition "Friendlies" and two teams, the first with a short name.</summary>
    private async Task<(Guid Tenant, HttpClient Owner, Guid League, Guid Home, Guid Away)> FriendliesAsync()
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var home = (await TeamRequests.SaveTeamAsync(App.Services, tenant, "Ntinda Swifts FC", Football, shortName: "Ntinda Swifts")).Id;
        return (tenant, owner, await LeagueAsync(owner, "Friendlies"), home, await TeamAsync(tenant, "Kisaasi Kestrels FC"));
    }

    private async Task<Guid> TeamAsync(Guid tenant, string name, RegistryTeamStatus status = RegistryTeamStatus.Active) =>
        (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, Football, status: status)).Id;

    private async Task ShouldHaveOneRefusalAsync(AuditOutcome outcome, string code)
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var refused = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Single(e => e.ActionCode == "edition.quick_create" && e.Outcome != AuditOutcome.Success);
        (refused.Outcome, refused.ErrorCode).ShouldBe((outcome, code));
    }

    private async Task<(int Editions, int Registrations, int Draws)> CountsAsync(Guid tenant)
    {
        await using var scope = ScopeFor(App.Services, tenant, out var context);
        return (await context.Set<Edition>().CountAsync(Ct), await context.Set<Registration>().CountAsync(Ct), await context.Set<Draw>().CountAsync(Ct));
    }
}
