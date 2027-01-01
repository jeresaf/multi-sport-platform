using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Competitions.RosterRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The roster's lifecycle (S09-T4a2; D9, D14, D15): submit from <c>roster.min</c>, approve, return with notes, lock with
/// <c>RosterLocked.V1</c>, reopen with a reason; straight to approved when the rules don't require approval; who may move it.
/// </summary>
public sealed class RosterLifecycleTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly PersonBiodata[] _squad =
    [
        new("John", "Ssekandi"), new("Denis", "Opoka"), new("Brian", "Mugisha"), new("Isaac", "Nsubuga"),
        new("Joseph", "Waiswa"), new("Patrick", "Ochieng"), new("Samuel", "Kato"), new("Emmanuel", "Lubega"),
        new("Hassan", "Wasswa"), new("Ivan", "Tumusiime"), new("Allan", "Mukasa"), new("Geoffrey", "Byaruhanga"),
    ];

    /// <summary>
    /// KMSA with football, Metro Football League's 2027 edition (<c>roster.min</c> 11) and Kisaasi Kestrels FC entered,
    /// with twelve players: the first <paramref name="onRoster"/> are on its roster.
    /// </summary>
    private async Task<Setup> SetUpAsync(int onRoster, bool openRegistration = false)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = openRegistration ? RegistrationEdition() : Edition2027();
        var overrides = (Dictionary<string, object?>)((Dictionary<string, object?>)body["rules"]!)["overrides"]!;
        overrides["roster.min"] = 11;
        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        if (openRegistration)
        {
            await OpenRegistrationAsync(owner, league, edition);
        }

        var kestrels = (await TeamRequests.SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC", Football)).Id;
        var registration = IdOf(await EnterTeamAsync(owner, league, edition, kestrels));
        var roster = await RosterIdAsync(owner, league, edition, registration);
        var path = RosterPath(league, edition, roster);
        var players = new List<Guid>();
        for (var i = 0; i < _squad.Length; i++)
        {
            var person = await SavePlayerAsync(App.Services, kmsa, _squad[i], Football);
            await SaveMembershipAsync(App.Services, kmsa, kestrels, person.Id, Football, $"{i + 1}", null);
            players.Add(person.Id);
            if (i < onRoster)
            {
                await AddEntryAsync(owner, path, new { personId = person.Id });
            }
        }

        return new(kmsa, owner, league, edition, kestrels, registration, roster, players);
    }

    private sealed record Setup(
        Guid Tenant, HttpClient Owner, Guid League, Guid Edition, Guid Kestrels, Guid Registration, Guid Roster, List<Guid> Players)
    {
        public string Path => RosterPath(League, Edition, Roster);
    }

    /// <summary>POSTs a move with <c>If-Match</c> when given.</summary>
    private static async Task<HttpResponseMessage> MoveAsync(HttpClient client, string path, string move, object? body = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{path}/{move}") { Content = JsonContent.Create(body ?? new { }) };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue(ifMatch));
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> MovedAsync(HttpClient client, string path, string move, object? body = null)
    {
        using var response = await MoveAsync(client, path, move, body);
        var ct = TestContext.Current.CancellationToken;
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    private static string?[] HistoryOf(JsonElement roster) =>
        [.. roster.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("toStatus").GetString())];

    [Fact]
    public async Task A_roster_is_submitted_from_its_minimum_then_approved_and_locked_publishing_RosterLocked()
    {
        var s = await SetUpAsync(onRoster: 10);

        using var tooSmall = await MoveAsync(s.Owner, s.Path, "submit");
        await tooSmall.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ROSTER_TOO_SMALL");

        var full = await AddEntryAsync(s.Owner, s.Path, new { personId = s.Players[10] });
        using var stale = await MoveAsync(s.Owner, s.Path, "submit", ifMatch: "\"1\"");
        await stale.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_CONCURRENCY_CONFLICT");

        using var submit = await MoveAsync(s.Owner, s.Path, "submit", ifMatch: $"\"{full.GetProperty("version").GetUInt32()}\"");
        submit.StatusCode.ShouldBe(HttpStatusCode.OK, await submit.Content.ReadAsStringAsync(Ct));
        var submitted = await submit.Content.ReadFromJsonAsync<JsonElement>(Ct);
        submitted.GetProperty("status").GetString().ShouldBe("SUBMITTED");
        submitted.GetProperty("checkedRulesVersion").ValueKind.ShouldBe(JsonValueKind.Null);
        submit.Headers.ETag!.Tag.ShouldBe($"\"{submitted.GetProperty("version").GetUInt32()}\"");

        using var changed = await s.Owner.PostAsJsonAsync($"{s.Path}/entries", new { personId = s.Players[11] }, Ct);
        await changed.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_STATUS_INVALID");
        using var lockSubmitted = await MoveAsync(s.Owner, s.Path, "lock");
        await lockSubmitted.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_STATUS_INVALID");

        (await MovedAsync(s.Owner, s.Path, "approve")).GetProperty("status").GetString().ShouldBe("APPROVED");
        var locked = await MovedAsync(s.Owner, s.Path, "lock", new { version = (uint?)null });

        locked.GetProperty("status").GetString().ShouldBe("LOCKED");
        HistoryOf(locked).ShouldBe(["DRAFT", "SUBMITTED", "APPROVED", "LOCKED"]);
        var message = (await RosterEventsAsync(s.Tenant)).ShouldHaveSingleItem();
        message.EventName.ShouldBe("RosterLocked");
        message.EventVersion.ShouldBe(1);
        message.AggregateType.ShouldBe("Roster");
        message.AggregateId.ShouldBe(s.Roster);
        var payload = JsonDocument.Parse(message.Payload).RootElement;
        payload.GetProperty("competitionId").GetGuid().ShouldBe(s.League);
        payload.GetProperty("editionId").GetGuid().ShouldBe(s.Edition);
        payload.GetProperty("registrationId").GetGuid().ShouldBe(s.Registration);
        payload.GetProperty("teamId").GetGuid().ShouldBe(s.Kestrels);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.EntityId == s.Roster).ToList();
        audit.ShouldContain(e => e.ActionCode == "roster.submit" && e.Outcome == AuditOutcome.Success);
        audit.ShouldContain(e => e.ActionCode == "roster.approve");
        audit.ShouldContain(e => e.ActionCode == "roster.lock");
    }

    [Fact]
    public async Task A_returned_roster_takes_changes_again_and_a_locked_one_only_once_reopened_with_a_reason()
    {
        var s = await SetUpAsync(onRoster: 11);
        await MovedAsync(s.Owner, s.Path, "submit");

        using var noNotes = await MoveAsync(s.Owner, s.Path, "return", new { notes = " " });
        await noNotes.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        var returned = await MovedAsync(s.Owner, s.Path, "return", new { notes = "Add the goalkeepers' numbers" });
        returned.GetProperty("status").GetString().ShouldBe("DRAFT");
        returned.GetProperty("history").EnumerateArray().Last().GetProperty("reason").GetString().ShouldBe("Add the goalkeepers' numbers");
        await AddEntryAsync(s.Owner, s.Path, new { personId = s.Players[11] });

        await MovedAsync(s.Owner, s.Path, "submit");
        await MovedAsync(s.Owner, s.Path, "approve");
        var locked = await MovedAsync(s.Owner, s.Path, "lock");
        var entry = EntryOf(locked, s.Players[0]).GetProperty("id").GetGuid();
        using var removeLocked = await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entry}/remove", new { reason = "Injured" }, Ct);
        await removeLocked.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_STATUS_INVALID");
        using var noReason = await MoveAsync(s.Owner, s.Path, "reopen", new { });
        await noReason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");

        var reopened = await MovedAsync(s.Owner, s.Path, "reopen", new { reason = "A registration error" });
        reopened.GetProperty("status").GetString().ShouldBe("REOPENED");
        using var remove = await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entry}/remove", new { reason = "Injured" }, Ct);
        remove.StatusCode.ShouldBe(HttpStatusCode.OK, await remove.Content.ReadAsStringAsync(Ct));
        var resubmitted = await MovedAsync(s.Owner, s.Path, "submit");

        resubmitted.GetProperty("status").GetString().ShouldBe("SUBMITTED");
        HistoryOf(resubmitted).ShouldBe(["DRAFT", "SUBMITTED", "DRAFT", "SUBMITTED", "APPROVED", "LOCKED", "REOPENED", "SUBMITTED"]);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.EntityId == s.Roster).ToList();
        audit.ShouldContain(e => e.ActionCode == "roster.return" && e.Reason == "Add the goalkeepers' numbers");
        audit.ShouldContain(e => e.ActionCode == "roster.reopen" && e.Reason == "A registration error");
    }

    [Fact]
    public async Task Without_required_approval_submit_goes_straight_to_approved_recording_the_frozen_rules_version()
    {
        var s = await SetUpAsync(onRoster: 11, openRegistration: true);
        await RequireNoApprovalAsync(s.Tenant, s.Edition);

        var approved = await MovedAsync(s.Owner, s.Path, "submit");

        approved.GetProperty("status").GetString().ShouldBe("APPROVED");
        approved.GetProperty("limits").GetProperty("requiresApproval").GetBoolean().ShouldBeFalse();
        approved.GetProperty("checkedRulesVersion").GetInt32().ShouldBe(1);
        HistoryOf(approved).ShouldBe(["DRAFT", "SUBMITTED", "APPROVED"]);
    }

    [Fact]
    public async Task A_roster_above_an_amended_maximum_is_not_submitted_until_players_are_removed()
    {
        var s = await SetUpAsync(onRoster: 12, openRegistration: true);
        // The least roster.max football takes with no bench: its eleven starters.
        using var amended = await s.Owner.PostAsJsonAsync(
            AmendmentsPath(s.League, s.Edition),
            new
            {
                overrides = new Dictionary<string, object> { ["roster.min"] = 11, ["roster.max"] = 11, ["lineup.bench_max"] = 0 },
                reason = "Smaller squads",
            },
            Ct);
        amended.StatusCode.ShouldBe(HttpStatusCode.OK, await amended.Content.ReadAsStringAsync(Ct));

        using var refused = await MoveAsync(s.Owner, s.Path, "submit");

        await refused.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ROSTER_TOO_LARGE");
        var entry = (await s.Owner.GetFromJsonAsync<JsonElement>(s.Path, Ct)).GetProperty("entries")[0].GetProperty("id").GetGuid();
        using var removed = await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entry}/remove", new { reason = "Smaller squads" }, Ct);
        removed.StatusCode.ShouldBe(HttpStatusCode.OK, await removed.Content.ReadAsStringAsync(Ct));
        (await MovedAsync(s.Owner, s.Path, "submit")).GetProperty("status").GetString().ShouldBe("SUBMITTED");
    }

    [Fact]
    public async Task A_team_manager_submits_through_the_team_s_door_and_only_the_competition_decides()
    {
        var s = await SetUpAsync(onRoster: 11);
        var manager = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "joan.nansubuga@kmsa.example", Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, s.Kestrels))).UserId, s.Tenant);
        var teamPath = TeamRosterPath(s.Kestrels, s.Roster);

        (await MovedAsync(manager, teamPath, "submit")).GetProperty("status").GetString().ShouldBe("SUBMITTED");
        using var approve = await MoveAsync(manager, s.Path, "approve");
        await approve.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        using var teamApprove = await MoveAsync(manager, teamPath, "approve");
        teamApprove.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // A competition manager of another competition can't approve this one's roster.
        var cup = await LeagueAsync(s.Owner, "Metro Under-17 Cup");
        var cupManager = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, cup))).UserId, s.Tenant);
        using var other = await MoveAsync(cupManager, s.Path, "approve");
        await other.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");

        await MovedAsync(s.Owner, s.Path, "return", new { notes = "Wrong numbers" });
        await DecideAsync(s.Owner, s.League, s.Edition, s.Registration, "withdraw");
        using var withdrawn = await MoveAsync(manager, teamPath, "submit");
        await withdrawn.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_ENTRANT_REMOVED");
    }

    /// <summary>
    /// The test's starting point: the edition's current rules with <c>roster.requires_approval</c> false. No v1 template
    /// sets it false and it isn't a parameter, so the stored snapshot is changed directly.
    /// </summary>
    private async Task RequireNoApprovalAsync(Guid tenantId, Guid editionId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var changed = await context.Database.ExecuteSqlAsync(
            $$"""
              UPDATE competition.editions
              SET rules_canonical_json = regexp_replace(rules_canonical_json, '("roster":\{[^}]*"requires_?[aA]pproval":)true', '\1false')
              WHERE id = {{editionId}} AND rules_canonical_json ~ '"roster":\{[^}]*"requires_?[aA]pproval":true'
              """,
            Ct);
        changed.ShouldBe(1);
    }

    /// <summary>The tenant's roster events in the Competitions outbox, in order.</summary>
    private async Task<List<OutboxMessage>> RosterEventsAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.AggregateType == "Roster")
            .OrderBy(m => m.Sequence)
            .ToListAsync(Ct);
    }
}
