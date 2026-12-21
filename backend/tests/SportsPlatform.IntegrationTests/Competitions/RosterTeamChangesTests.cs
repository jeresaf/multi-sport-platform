using System.Net;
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
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Competitions.RosterRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// S09-T4c (D9, D11, D17): a membership change re-evaluates the person's entries through the <c>TeamMembershipChanged</c>
/// consumer, every approved roster of an edition is locked at once, and <see cref="IRosters"/> reads a roster on a day.
/// The roster's day is the edition's start, 6 February 2027; KMSA's today is 17 October 2026.
/// </summary>
public sealed class RosterTeamChangesTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly PersonBiodata _johnSsekandi = new("John", "Ssekandi", DateOfBirth: new DateOnly(2001, 3, 9));
    private static readonly PersonBiodata _denisOpoka = new("Denis", "Opoka", DateOfBirth: new DateOnly(2000, 7, 21));
    private static readonly PersonBiodata _brianMugisha = new("Brian", "Mugisha", DateOfBirth: new DateOnly(2002, 11, 2));

    private sealed record Setup(Guid Tenant, HttpClient Owner, Guid League, Guid Edition)
    {
        public string Rosters => RostersPath(League, Edition);
    }

    private sealed record TeamRoster(Guid Team, Guid Registration, Guid Roster, string Path, Guid[] Players, Guid[] Memberships);

    /// <summary>KMSA with football and Metro Football League's 2027 edition, whose rosters need one player (set in the stored snapshot), and <paramref name="eligibility"/>.</summary>
    private async Task<Setup> SetUpAsync(params (string Parameter, object? Value)[] eligibility)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        var overrides = (Dictionary<string, object?>)((Dictionary<string, object?>)body["rules"]!)["overrides"]!;
        foreach (var (parameter, value) in eligibility)
        {
            overrides[parameter] = value;
        }

        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        await LowerRosterMinimumAsync(kmsa, edition);
        return new Setup(kmsa, owner, league, edition);
    }

    /// <summary>
    /// The test's starting point: rosters of one player. <c>roster.min</c> can't go below 11 through the rules, so the
    /// stored snapshot is changed directly (as <c>RosterLifecycleTests</c> does for <c>requires_approval</c>).
    /// </summary>
    private async Task LowerRosterMinimumAsync(Guid tenantId, Guid editionId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var changed = await context.Database.ExecuteSqlAsync(
            $$"""
              UPDATE competition.editions
              SET rules_canonical_json = regexp_replace(rules_canonical_json, '("roster":\{[^}]*"min":)[0-9]+', '\1' || '1')
              WHERE id = {{editionId}} AND rules_canonical_json ~ '"roster":\{[^}]*"min":[0-9]+'
              """,
            Ct);
        changed.ShouldBe(1);
    }

    /// <summary><paramref name="name"/> entered in the edition, with <paramref name="squad"/> as its players and on its roster.</summary>
    private async Task<TeamRoster> EnterAsync(Setup s, string name, params PersonBiodata[] squad)
    {
        var team = (await TeamRequests.SaveTeamAsync(App.Services, s.Tenant, name, Football)).Id;
        var registration = IdOf(await EnterTeamAsync(s.Owner, s.League, s.Edition, team));
        var roster = await RosterIdAsync(s.Owner, s.League, s.Edition, registration);
        var path = RosterPath(s.League, s.Edition, roster);
        var players = new List<Guid>();
        var memberships = new List<Guid>();
        for (var i = 0; i < squad.Length; i++)
        {
            var person = await SavePlayerAsync(App.Services, s.Tenant, squad[i], Football);
            memberships.Add((await SaveMembershipAsync(App.Services, s.Tenant, team, person.Id, Football, $"{i + 1}", null)).Id);
            players.Add(person.Id);
            await AddEntryAsync(s.Owner, path, new { personId = person.Id });
        }

        return new TeamRoster(team, registration, roster, path, [.. players], [.. memberships]);
    }

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var ct = TestContext.Current.CancellationToken;
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object? body = null) =>
        client.PostAsJsonAsync(path, body ?? new { }, TestContext.Current.CancellationToken);

    private static string EligibilityOf(JsonElement roster, Guid personId)
    {
        var eligibility = EntryOf(roster, personId).GetProperty("eligibility");
        var reasons = eligibility.GetProperty("reasons").EnumerateArray().Select(r => r.GetString());
        return $"{eligibility.GetProperty("result").GetString()} [{string.Join(", ", reasons)}]";
    }

    private static async Task ApproveAsync(Setup s, TeamRoster roster)
    {
        await OkAsync(await PostAsync(s.Owner, $"{roster.Path}/submit"));
        (await OkAsync(await PostAsync(s.Owner, $"{roster.Path}/approve"))).GetProperty("status").GetString().ShouldBe("APPROVED");
    }

    [Fact]
    public async Task A_membership_ended_after_approval_makes_the_entry_ineligible_through_the_consumer_and_leaves_the_roster()
    {
        var s = await SetUpAsync();
        var kestrels = await EnterAsync(s, "Kisaasi Kestrels FC", _johnSsekandi, _denisOpoka, _brianMugisha);
        await ApproveAsync(s, kestrels);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var before = await EvaluationCountAsync(s.Tenant);

        // Team Operations ends John's membership today and suspends Denis's: each publishes TeamMembershipChanged.
        await OkAsync(await PostAsync(s.Owner, MembershipPath(kestrels.Team, kestrels.Memberships[0]) + "/end", new { endReason = "RELEASED" }));
        await OkAsync(await PostAsync(s.Owner, MembershipPath(kestrels.Team, kestrels.Memberships[1]) + "/suspend", new { reason = "Registration fee unpaid" }));
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);

        var roster = await s.Owner.ReadJsonAsync(kestrels.Path, Ct);
        roster.GetProperty("status").GetString().ShouldBe("APPROVED");
        EligibilityOf(roster, kestrels.Players[0]).ShouldBe("INELIGIBLE [MEMBERSHIP_MISSING]");
        EligibilityOf(roster, kestrels.Players[1]).ShouldBe("CONDITIONAL [MEMBERSHIP_SUSPENDED]");
        EligibilityOf(roster, kestrels.Players[2]).ShouldBe("ELIGIBLE []");

        // One evaluation per event, for that person only; delivering again changes nothing (the inbox).
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(before + 2);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(before + 2);
    }

    [Fact]
    public async Task A_cancelled_edition_s_rosters_aren_t_evaluated_again()
    {
        var s = await SetUpAsync();
        var kestrels = await EnterAsync(s, "Kisaasi Kestrels FC", _johnSsekandi);
        await CancelEditionAsync(s.Owner, s.League, s.Edition, "League postponed by the association");
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var before = await EvaluationCountAsync(s.Tenant);

        await OkAsync(await PostAsync(s.Owner, MembershipPath(kestrels.Team, kestrels.Memberships[0]) + "/end", new { endReason = "RELEASED" }));
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);

        (await EvaluationCountAsync(s.Tenant)).ShouldBe(before);
        EligibilityOf(await s.Owner.ReadJsonAsync(kestrels.Path, Ct), kestrels.Players[0]).ShouldBe("ELIGIBLE []");
    }

    [Fact]
    public async Task A_withdrawn_entrant_s_roster_and_an_ended_edition_s_rosters_aren_t_evaluated_again()
    {
        var s = await SetUpAsync();
        var kestrels = await EnterAsync(s, "Kisaasi Kestrels FC", _johnSsekandi);
        var swifts = await EnterAsync(s, "Ntinda Swifts FC", _denisOpoka);
        await DecideAsync(s.Owner, s.League, s.Edition, kestrels.Registration, "withdraw");
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var before = await EvaluationCountAsync(s.Tenant);

        // The Kestrels have withdrawn: John's end changes nothing on their roster.
        await OkAsync(await PostAsync(s.Owner, MembershipPath(kestrels.Team, kestrels.Memberships[0]) + "/end", new { endReason = "RELEASED" }));
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(before);

        // After the edition's last day (27 November 2027), Denis's end changes nothing either.
        App.Clock.SetUtcNow(new DateTimeOffset(2027, 11, 28, 9, 0, 0, TimeSpan.Zero));
        await OkAsync(await PostAsync(s.Owner, MembershipPath(swifts.Team, swifts.Memberships[0]) + "/end", new { endReason = "RELEASED" }));
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(before);
        EligibilityOf(await s.Owner.ReadJsonAsync(swifts.Path, Ct), swifts.Players[0]).ShouldBe("ELIGIBLE []");
    }

    [Fact]
    public async Task Lock_all_locks_every_approved_roster_and_leaves_the_others()
    {
        var s = await SetUpAsync();
        var kestrels = await EnterAsync(s, "Kisaasi Kestrels FC", _johnSsekandi);
        var swifts = await EnterAsync(s, "Ntinda Swifts FC", _denisOpoka);
        var comets = await EnterAsync(s, "Bukoto Comets FC", _brianMugisha);
        var rockets = await EnterAsync(s, "Kawempe Rockets FC", new PersonBiodata("Ronald", "Kizito", DateOfBirth: new DateOnly(2003, 5, 14)));
        await ApproveAsync(s, kestrels);
        await ApproveAsync(s, swifts);
        await ApproveAsync(s, rockets);
        await DecideAsync(s.Owner, s.League, s.Edition, rockets.Registration, "withdraw");
        var evaluations = await EvaluationCountAsync(s.Tenant);

        var manager = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "joan.nansubuga@kmsa.example", Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, kestrels.Team))).UserId, s.Tenant);
        using (var forbidden = await PostAsync(manager, $"{s.Rosters}/lock"))
        {
            await forbidden.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        var list = await OkAsync(await PostAsync(s.Owner, $"{s.Rosters}/lock"));

        var statuses = list.GetProperty("items").EnumerateArray()
            .ToDictionary(r => r.GetProperty("id").GetGuid(), r => r.GetProperty("status").GetString());
        statuses.ShouldBe(new Dictionary<Guid, string?>
        {
            [kestrels.Roster] = "LOCKED",
            [swifts.Roster] = "LOCKED",
            [comets.Roster] = "DRAFT",
            [rockets.Roster] = "APPROVED",
        }, ignoreOrder: true);
        (await RosterLockedAsync(s.Tenant)).ShouldBe([kestrels.Roster, swifts.Roster], ignoreOrder: true);
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(evaluations + 2);

        // Again: nothing approved is left, so nothing changes.
        var again = await OkAsync(await PostAsync(s.Owner, $"{s.Rosters}/lock"));
        again.GetProperty("items").GetArrayLength().ShouldBe(4);
        (await RosterLockedAsync(s.Tenant)).Count.ShouldBe(2);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "edition.rosters.lock" && e.Outcome == AuditOutcome.Success).ToList();
        audit.Count.ShouldBe(2);
        audit.ShouldAllBe(e => e.EntityType == "Edition" && e.EntityId == s.Edition);
        var locked = audit.Select(e => JsonDocument.Parse(e.Metadata!).RootElement.GetProperty("lockedRosterIds")
            .EnumerateArray().Select(id => id.GetGuid()).ToList()).ToList();
        locked.ShouldContain(ids => ids.Count == 2 && ids.Contains(kestrels.Roster) && ids.Contains(swifts.Roster));
        locked.ShouldContain(ids => ids.Count == 0);
    }

    [Fact]
    public async Task Lock_all_refuses_a_cancelled_edition_an_edition_of_another_competition_and_an_archived_competition()
    {
        var s = await SetUpAsync();
        var cup = await LeagueAsync(s.Owner, "Metro Football Cup");
        var cupEdition = IdOf(await CreateEditionAsync(s.Owner, cup, Edition2027()));

        using (var elsewhere = await PostAsync(s.Owner, $"{RostersPath(s.League, cupEdition)}/lock"))
        {
            await elsewhere.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        }

        await MoveCompetitionAsync(s.Owner, cup, "ARCHIVED", "Merged into the league");
        using (var archived = await PostAsync(s.Owner, $"{RostersPath(cup, cupEdition)}/lock"))
        {
            await archived.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
        }

        await CancelEditionAsync(s.Owner, s.League, s.Edition, "League postponed by the association");

        using (var cancelled = await PostAsync(s.Owner, $"{s.Rosters}/lock"))
        {
            await cancelled.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        }

        using var unknown = await PostAsync(s.Owner, $"{RostersPath(s.League, Guid.CreateVersion7())}/lock");
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
    }

    [Fact]
    public async Task IRosters_reads_the_entries_active_on_a_day_with_their_eligibility_on_it()
    {
        // Under 25 on the edition's start: John (25) and Denis (26) are over age, Brian (24) isn't.
        var s = await SetUpAsync(("eligibility.max_age", 24));
        var kestrels = await EnterAsync(s, "Kisaasi Kestrels FC", _johnSsekandi, _denisOpoka, _brianMugisha);
        var read = await s.Owner.ReadJsonAsync(kestrels.Path, Ct);
        Guid EntryIdOf(Guid person) => EntryOf(read, person).GetProperty("id").GetGuid();

        // John is overridden until 31 October; Denis is removed today; Ronald's entry was never evaluated.
        await OkAsync(await PostAsync(s.Owner, $"{kestrels.Path}/entries/{EntryIdOf(kestrels.Players[0])}/eligibility/override",
            new { reason = "Over-age player allowed by the league board", expiresOn = "2026-10-31" }));
        await OkAsync(await PostAsync(s.Owner, $"{kestrels.Path}/entries/{EntryIdOf(kestrels.Players[1])}/remove",
            new { reason = "Left for another club" }));
        var ronald = await SavePlayerAsync(App.Services, s.Tenant, new PersonBiodata("Ronald", "Kizito"), Football);
        await AddEntryDirectlyAsync(s, kestrels.Roster, ronald.Id);

        var today = new DateOnly(2026, 10, 17);
        var onToday = (await RosterOnAsync(s, kestrels.Team, today)).ShouldNotBeNull();
        (onToday.RosterId, onToday.Status).ShouldBe((kestrels.Roster, RosterState.Draft));
        onToday.Entries.Select(e => (e.PersonId, e.ShirtNumber, e.Eligibility)).ShouldBe([
            (kestrels.Players[0], "1", RosterEligibilityState.Overridden),
            (kestrels.Players[2], "3", RosterEligibilityState.Eligible),
            (ronald.Id, "4", RosterEligibilityState.NotEvaluated),
        ]);

        // After the override's last day John is ineligible again; before the entries were added, there were none.
        var later = (await RosterOnAsync(s, kestrels.Team, new DateOnly(2026, 11, 1))).ShouldNotBeNull();
        later.Entries.Single(e => e.PersonId == kestrels.Players[0]).Eligibility.ShouldBe(RosterEligibilityState.Ineligible);
        (await RosterOnAsync(s, kestrels.Team, today.AddDays(-1))).ShouldNotBeNull().Entries.ShouldBeEmpty();

        (await RosterOnAsync(s, Guid.CreateVersion7(), today)).ShouldBeNull();
    }

    /// <summary>An entry added without the endpoint, so never evaluated.</summary>
    private async Task AddEntryDirectlyAsync(Setup s, Guid rosterId, Guid personId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(s.Tenant);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var roster = await context.Set<Roster>().Include(r => r.Entries).SingleAsync(r => r.Id == rosterId, Ct);
        roster.AddEntry(personId, Guid.CreateVersion7(), "4", null, 30, new DateOnly(2026, 10, 17)).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    private async Task<RosterView?> RosterOnAsync(Setup s, Guid teamId, DateOnly onDate)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(s.Tenant);
        return await scope.ServiceProvider.GetRequiredService<IRosters>().GetRosterAsync(s.Edition, teamId, onDate, Ct);
    }

    private async Task<int> EvaluationCountAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<EligibilityEvaluation>().CountAsync(Ct);
    }

    /// <summary>The rosters a <c>RosterLocked</c> message was queued for.</summary>
    private async Task<List<Guid>> RosterLockedAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.EventName == "RosterLocked")
            .Select(m => m.AggregateId)
            .ToListAsync(Ct);
    }
}
