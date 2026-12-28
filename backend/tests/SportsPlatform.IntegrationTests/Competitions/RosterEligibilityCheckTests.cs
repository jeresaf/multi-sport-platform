using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Consents;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Competitions.RosterRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.Modules.Competitions.Contracts.Rosters.RosterEligibilityState;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// <see cref="IRosters.CheckEligibilityAsync"/> (S11 D3): entries judged afresh on a contest's day, so what changed since
/// the roster's approval shows, overrides honoured and nothing stored. KMSA's today is 17 October 2026; the edition
/// runs from 6 February 2027.
/// </summary>
public sealed class RosterEligibilityCheckTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly DateOnly _matchDay = new(2027, 2, 13);

    /// <summary>22 on the edition's start.</summary>
    private static readonly PersonBiodata _johnSsekandi = new("John", "Ssekandi", DateOfBirth: new DateOnly(2005, 1, 15));

    /// <summary>26 on the edition's start.</summary>
    private static readonly PersonBiodata _ronaldKizito = new("Ronald", "Kizito", DateOfBirth: new DateOnly(2000, 5, 1));

    /// <summary>16 on the edition's start: a minor.</summary>
    private static readonly PersonBiodata _farukMuwonge = new("Faruk", "Muwonge", DateOfBirth: new DateOnly(2010, 8, 14));

    private sealed record Setup(Guid Tenant, HttpClient Owner, Guid League, Guid Edition, Guid Team, Guid Registration, Guid Roster)
    {
        public string Path => RosterPath(League, Edition, Roster);
    }

    [Fact]
    public async Task A_consent_withdrawn_after_approval_is_seen_and_nothing_is_stored()
    {
        var s = await SetUpAsync(("eligibility.minor_consent_required", "REQUIRED"));
        var john = await PlayerAsync(s, _johnSsekandi, "7");
        var faruk = await PlayerAsync(s, _farukMuwonge, "9");
        await RecordConsentAsync(s.Tenant, faruk);
        await AddEntryAsync(s.Owner, s.Path, new { personId = john });
        await AddEntryAsync(s.Owner, s.Path, new { personId = faruk });
        await ApproveAsync(s);
        (await CheckAsync(s, _matchDay, john, faruk)).ShouldBe([(john, Eligible), (faruk, Eligible)], ignoreOrder: true);
        var before = await EvaluationCountAsync(s.Tenant);

        await WithdrawConsentAsync(s.Tenant, faruk);

        (await CheckAsync(s, _matchDay, john, faruk)).ShouldBe([(john, Eligible), (faruk, Ineligible)], ignoreOrder: true);

        // The stored evaluation, which the roster shows until a recheck, is as it was.
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(before);
        var stored = await InTenantAsync(s.Tenant, rosters => rosters.GetRosterAsync(s.Edition, s.Team, _matchDay, Ct));
        stored.ShouldNotBeNull().Entries.Single(e => e.PersonId == faruk).Eligibility.ShouldBe(Eligible);
    }

    [Fact]
    public async Task A_membership_ended_since_the_approval_is_seen()
    {
        var s = await SetUpAsync();
        var john = await PlayerAsync(s, _johnSsekandi, "7");
        await AddEntryAsync(s.Owner, s.Path, new { personId = john });
        await ApproveAsync(s);
        (await CheckAsync(s, _matchDay, john)).ShouldBe([(john, Eligible)]);

        // Directly, so no event has evaluated the entry again.
        await EndMembershipAsync(s.Tenant, john);

        (await CheckAsync(s, _matchDay, john)).ShouldBe([(john, Ineligible)]);
    }

    [Fact]
    public async Task The_contest_s_day_decides_not_the_roster_s()
    {
        // Allan turns 18 on 10 February 2027, after the edition's start and before the match, and has no guardian's consent.
        var s = await SetUpAsync(("eligibility.minor_consent_required", "REQUIRED"));
        var allan = await PlayerAsync(s, new PersonBiodata("Allan", "Mukasa", DateOfBirth: new DateOnly(2009, 2, 10)), "11");
        await AddEntryAsync(s.Owner, s.Path, new { personId = allan });

        (await CheckAsync(s, new DateOnly(2027, 2, 9), allan)).ShouldBe([(allan, Ineligible)]);
        (await CheckAsync(s, _matchDay, allan)).ShouldBe([(allan, Eligible)]);
    }

    [Fact]
    public async Task An_override_counts_through_its_last_day_and_only_for_the_result_it_overrode()
    {
        var s = await SetUpAsync(("eligibility.max_age", 23));
        var ronald = await PlayerAsync(s, _ronaldKizito, "12");
        var entry = EntryOf(await AddEntryAsync(s.Owner, s.Path, new { personId = ronald }), ronald).GetProperty("id").GetGuid();
        (await CheckAsync(s, _matchDay, ronald)).ShouldBe([(ronald, Ineligible)]);

        await OkAsync(await s.Owner.PostAsJsonAsync(
            $"{s.Path}/entries/{entry}/eligibility/override", new { reason = "Dispensation by the board", expiresOn = _matchDay }, Ct));

        (await CheckAsync(s, _matchDay, ronald)).ShouldBe([(ronald, Overridden)]);
        (await CheckAsync(s, _matchDay.AddDays(1), ronald)).ShouldBe([(ronald, Ineligible)]);

        // The membership's end gives another reason, which the override never covered.
        await EndMembershipAsync(s.Tenant, ronald);
        (await CheckAsync(s, _matchDay, ronald)).ShouldBe([(ronald, Ineligible)]);
    }

    [Fact]
    public async Task A_stored_evaluation_that_differs_ends_an_override_for_good()
    {
        var s = await SetUpAsync(("eligibility.max_age", 15), ("eligibility.minor_consent_required", "REQUIRED"));
        var faruk = await PlayerAsync(s, _farukMuwonge, "9");
        await RecordConsentAsync(s.Tenant, faruk);
        var entry = EntryOf(await AddEntryAsync(s.Owner, s.Path, new { personId = faruk }), faruk).GetProperty("id").GetGuid();
        await OkAsync(await s.Owner.PostAsJsonAsync(
            $"{s.Path}/entries/{entry}/eligibility/override", new { reason = "Dispensation by the board" }, Ct));
        (await CheckAsync(s, _matchDay, faruk)).ShouldBe([(faruk, Overridden)]);

        // Only judged, a differing result leaves the override to count again once the facts are back.
        await WithdrawConsentAsync(s.Tenant, faruk);
        (await CheckAsync(s, _matchDay, faruk)).ShouldBe([(faruk, Ineligible)]);
        await RecordConsentAsync(s.Tenant, faruk);
        (await CheckAsync(s, _matchDay, faruk)).ShouldBe([(faruk, Overridden)]);

        // Stored by a recheck, it ends the override.
        await WithdrawConsentAsync(s.Tenant, faruk);
        await OkAsync(await s.Owner.PostAsJsonAsync($"{s.Path}/eligibility/recheck", new { }, Ct));
        await RecordConsentAsync(s.Tenant, faruk);
        (await CheckAsync(s, _matchDay, faruk)).ShouldBe([(faruk, Ineligible)]);
    }

    [Fact]
    public async Task A_team_that_withdrew_and_entered_again_answers_the_roster_of_its_place()
    {
        var s = await SetUpAsync();
        var john = await PlayerAsync(s, _johnSsekandi, "7");
        var ronald = await PlayerAsync(s, _ronaldKizito, "12");
        await AddEntryAsync(s.Owner, s.Path, new { personId = john });
        await WithdrawAsync(s, s.Registration);

        // Withdrawn, the team still answers its only roster.
        (await RosterIdOnMatchDayAsync(s)).ShouldBe(s.Roster);

        var again = IdOf(await EnterTeamAsync(s.Owner, s.League, s.Edition, s.Team));
        var second = await RosterIdAsync(s.Owner, s.League, s.Edition, again);
        await AddEntryAsync(s.Owner, RosterPath(s.League, s.Edition, second), new { personId = ronald });

        second.ShouldNotBe(s.Roster);
        (await RosterIdOnMatchDayAsync(s)).ShouldBe(second);
        (await CheckAsync(s, _matchDay, john, ronald)).ShouldBe([(ronald, Eligible)]);
    }

    [Fact]
    public async Task Only_entries_active_on_the_day_are_judged_one_never_evaluated_too()
    {
        var s = await SetUpAsync();
        var john = await PlayerAsync(s, _johnSsekandi, "7");
        var removed = await PlayerAsync(s, _ronaldKizito, "12");
        var offRoster = await PlayerAsync(s, _farukMuwonge, "9");
        await AddEntryDirectlyAsync(s, john);
        var entry = EntryOf(await AddEntryAsync(s.Owner, s.Path, new { personId = removed }), removed).GetProperty("id").GetGuid();
        await OkAsync(await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entry}/remove", new { reason = "Left the club" }, Ct));
        var before = await EvaluationCountAsync(s.Tenant);

        (await CheckAsync(s, _matchDay, john, john, removed, offRoster, Guid.CreateVersion7())).ShouldBe([(john, Eligible)]);
        (await CheckAsync(s, new DateOnly(2026, 10, 16), john)).ShouldBeEmpty();
        (await CheckAsync(s, _matchDay)).ShouldBeEmpty();
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(before);
    }

    [Fact]
    public async Task A_team_without_a_roster_and_another_tenant_s_roster_answer_null()
    {
        var s = await SetUpAsync();
        var john = await PlayerAsync(s, _johnSsekandi, "7");
        await AddEntryAsync(s.Owner, s.Path, new { personId = john });
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        (await InTenantAsync(s.Tenant, r => r.CheckEligibilityAsync(s.Edition, Guid.CreateVersion7(), [john], _matchDay, Ct))).ShouldBeNull();
        (await InTenantAsync(elssc, r => r.CheckEligibilityAsync(s.Edition, s.Team, [john], _matchDay, Ct))).ShouldBeNull();
    }

    /// <summary>KMSA with Metro Football League's 2027 edition (a roster needs one player) and Kisaasi Kestrels FC in it.</summary>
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
        await LowerRosterMinimumAsync(App.Services, kmsa, edition);
        var team = (await TeamRequests.SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC", Football)).Id;
        var registration = IdOf(await EnterTeamAsync(owner, league, edition, team));
        return new Setup(kmsa, owner, league, edition, team, registration, await RosterIdAsync(owner, league, edition, registration));
    }

    private async Task<Guid> PlayerAsync(Setup s, PersonBiodata biodata, string shirtNumber)
    {
        var person = await SavePlayerAsync(App.Services, s.Tenant, biodata, Football);
        await SaveMembershipAsync(App.Services, s.Tenant, s.Team, person.Id, Football, shirtNumber, null);
        return person.Id;
    }

    private static async Task WithdrawAsync(Setup s, Guid registration) =>
        await OkAsync(await s.Owner.PostAsJsonAsync(
            DecisionPath(s.League, s.Edition, registration, "withdraw"), new { }, TestContext.Current.CancellationToken));

    private async Task<Guid> RosterIdOnMatchDayAsync(Setup s) =>
        (await InTenantAsync(s.Tenant, r => r.GetRosterAsync(s.Edition, s.Team, _matchDay, Ct))).ShouldNotBeNull().RosterId;

    private static async Task ApproveAsync(Setup s)
    {
        await OkAsync(await s.Owner.PostAsJsonAsync($"{s.Path}/submit", new { }, TestContext.Current.CancellationToken));
        (await OkAsync(await s.Owner.PostAsJsonAsync($"{s.Path}/approve", new { }, TestContext.Current.CancellationToken)))
            .GetProperty("status").GetString().ShouldBe("APPROVED");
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

    private async Task<IReadOnlyList<(Guid Person, RosterEligibilityState Eligibility)>> CheckAsync(
        Setup s, DateOnly onDate, params Guid[] personIds)
    {
        var checks = await InTenantAsync(s.Tenant, r => r.CheckEligibilityAsync(s.Edition, s.Team, personIds, onDate, Ct));
        return [.. checks.ShouldNotBeNull().Select(c => (c.PersonId, c.Eligibility))];
    }

    private async Task<T> InTenantAsync<T>(Guid tenantId, Func<IRosters, Task<T>> read)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var answer = await read(scope.ServiceProvider.GetRequiredService<IRosters>());

        // Nothing waits in the module's context for someone else's save either.
        scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().ChangeTracker.HasChanges().ShouldBeFalse();
        return answer;
    }

    /// <summary>An entry added without the endpoint, so never evaluated.</summary>
    private async Task AddEntryDirectlyAsync(Setup s, Guid personId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(s.Tenant);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var roster = await context.Set<Roster>().Include(r => r.Entries).SingleAsync(r => r.Id == s.Roster, Ct);
        roster.AddEntry(personId, Guid.CreateVersion7(), "7", null, 30, new DateOnly(2026, 10, 17)).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    private async Task<int> EvaluationCountAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<EligibilityEvaluation>().CountAsync(Ct);
    }

    private async Task RecordConsentAsync(Guid tenantId, Guid personId)
    {
        await using var scope = RegistryTestData.ScopeFor(App.Services, tenantId, out var context);
        var person = await context.Set<Person>().Include(p => p.Consents).SingleAsync(p => p.Id == personId, Ct);
        var details = new GuardianConsentDetails(
            "Sarah Nakato", GuardianRelationship.Mother, "+256 701 552 980", [ConsentScope.DataProcessing], new DateOnly(2026, 10, 10));
        person.RecordConsent(details, AgeStatus.Minor, SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    private async Task WithdrawConsentAsync(Guid tenantId, Guid personId)
    {
        await using var scope = RegistryTestData.ScopeFor(App.Services, tenantId, out var context);
        var person = await context.Set<Person>().Include(p => p.Consents).SingleAsync(p => p.Id == personId, Ct);
        person.WithdrawConsent(
                person.Consents.Single(c => c.Status == ConsentStatus.Active).Id, [ConsentScope.DataProcessing], "Withdrawn by the guardian", SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>Ends the person's membership in the team today (an end is never in the future), directly.</summary>
    private async Task EndMembershipAsync(Guid tenantId, Guid personId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        var membership = await context.Set<PlayerMembership>().Include(m => m.StatusHistory).SingleAsync(m => m.PersonId == personId, Ct);
        membership.End(new MembershipEnding(new DateOnly(2026, 10, 17), MembershipEndReason.Released, null), SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }
}
