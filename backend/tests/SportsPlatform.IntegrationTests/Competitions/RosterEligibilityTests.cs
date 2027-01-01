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
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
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
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using TenantConsent = SportsPlatform.Modules.Tenancy.Domain.Settings.MinorRegistrationConsent;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Eligibility v1 (S09-T4b1; D11, D16): each entry evaluated on add and again at submit, approve, lock and recheck, with
/// membership, age and minors' consent checks; submit refuses an <c>INELIGIBLE</c> entry, <c>CONDITIONAL</c> passes, and an
/// entry that becomes ineligible after submit stays, flagged. Overrides (T4b2) let an entry through until their last day
/// or a differing evaluation; a minor's missing consent under <c>REQUIRED</c> can't be overridden.
/// </summary>
public sealed class RosterEligibilityTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    // Eleven adults, 21 on the edition's start (6 February 2027): enough for roster.min.
    private static readonly PersonBiodata[] _squad =
    [
        Adult("John", "Ssekandi"), Adult("Denis", "Opoka"), Adult("Brian", "Mugisha"), Adult("Isaac", "Nsubuga"),
        Adult("Joseph", "Waiswa"), Adult("Patrick", "Ochieng"), Adult("Samuel", "Kato"), Adult("Emmanuel", "Lubega"),
        Adult("Hassan", "Wasswa"), Adult("Ivan", "Tumusiime"), Adult("Allan", "Mukasa"),
    ];

    /// <summary>26 on the edition's start.</summary>
    private static readonly PersonBiodata _ronaldKizito = new("Ronald", "Kizito", DateOfBirth: new DateOnly(2000, 5, 1));

    /// <summary>No date of birth: age unknown, so not known to be an adult either.</summary>
    private static readonly PersonBiodata _peterOkello = new("Peter", "Okello");

    /// <summary>15 on the edition's start: a minor.</summary>
    private static readonly PersonBiodata _arthurSsali = new("Arthur", "Ssali", DateOfBirth: new DateOnly(2011, 6, 1));

    /// <summary>16 on the edition's start: a minor whose guardian consented.</summary>
    private static readonly PersonBiodata _farukMuwonge = new("Faruk", "Muwonge", DateOfBirth: new DateOnly(2010, 8, 14));

    private static PersonBiodata Adult(string firstName, string lastName) => new(firstName, lastName, DateOfBirth: new DateOnly(2005, 1, 15));

    /// <summary>
    /// KMSA with football, Metro Football League's 2027 edition (<c>roster.min</c> 11, then <paramref name="eligibility"/>) and
    /// Kisaasi Kestrels FC entered with eleven adult players on its roster.
    /// </summary>
    private async Task<Setup> SetUpAsync(params (string Parameter, object? Value)[] eligibility)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        var overrides = (Dictionary<string, object?>)((Dictionary<string, object?>)body["rules"]!)["overrides"]!;
        overrides["roster.min"] = 11;
        foreach (var (parameter, value) in eligibility)
        {
            overrides[parameter] = value;
        }

        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        var kestrels = (await TeamRequests.SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC", Football)).Id;
        var registration = IdOf(await EnterTeamAsync(owner, league, edition, kestrels));
        var s = new Setup(kmsa, owner, league, edition, kestrels, await RosterIdAsync(owner, league, edition, registration), []);
        for (var i = 0; i < _squad.Length; i++)
        {
            var player = await PlayerAsync(s, _squad[i], $"{i + 1}");
            s.Players.Add(player);
            await AddEntryAsync(owner, s.Path, new { personId = player });
        }

        return s;
    }

    private sealed record Setup(Guid Tenant, HttpClient Owner, Guid League, Guid Edition, Guid Kestrels, Guid Roster, List<Guid> Players)
    {
        public string Path => RosterPath(League, Edition, Roster);
    }

    /// <summary>A player of Kisaasi Kestrels FC (not yet on the roster).</summary>
    private async Task<Guid> PlayerAsync(Setup s, PersonBiodata biodata, string shirtNumber)
    {
        var person = await SavePlayerAsync(App.Services, s.Tenant, biodata, Football);
        await SaveMembershipAsync(App.Services, s.Tenant, s.Kestrels, person.Id, Football, shirtNumber, null);
        return person.Id;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path) =>
        await client.PostAsJsonAsync(path, new { }, TestContext.Current.CancellationToken);

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        var ct = TestContext.Current.CancellationToken;
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>The entry's latest result and its reasons, as the roster read shows them: <c>RESULT [REASON, …]</c>.</summary>
    private static string EligibilityOf(JsonElement roster, Guid personId)
    {
        var eligibility = EntryOf(roster, personId).GetProperty("eligibility");
        var reasons = eligibility.GetProperty("reasons").EnumerateArray().Select(r => r.GetString());
        return $"{eligibility.GetProperty("result").GetString()} [{string.Join(", ", reasons)}]";
    }

    [Fact]
    public async Task An_over_age_player_one_without_a_date_of_birth_and_a_minor_without_consent_stop_the_submit()
    {
        var s = await SetUpAsync(("eligibility.max_age", 23), ("eligibility.minor_consent_required", "REQUIRED"));
        var ronald = await PlayerAsync(s, _ronaldKizito, "12");
        var peter = await PlayerAsync(s, _peterOkello, "13");
        var arthur = await PlayerAsync(s, _arthurSsali, "14");
        var faruk = await PlayerAsync(s, _farukMuwonge, "15");
        await RecordConsentAsync(s.Tenant, faruk);

        foreach (var person in new[] { ronald, peter, arthur })
        {
            await AddEntryAsync(s.Owner, s.Path, new { personId = person });
        }

        var added = await AddEntryAsync(s.Owner, s.Path, new { personId = faruk });

        // Each entry is evaluated when added, on the roster's day (the edition's start).
        EligibilityOf(added, ronald).ShouldBe("INELIGIBLE [AGE_OUT_OF_RANGE]");
        EligibilityOf(added, peter).ShouldBe("INELIGIBLE [AGE_UNKNOWN, CONSENT_MISSING]");
        EligibilityOf(added, arthur).ShouldBe("INELIGIBLE [CONSENT_MISSING]");
        EligibilityOf(added, faruk).ShouldBe("ELIGIBLE []");
        var evaluation = EntryOf(added, arthur).GetProperty("eligibility");
        (evaluation.GetProperty("consentRequirement").GetString(), evaluation.GetProperty("evaluatedOn").GetString())
            .ShouldBe(("REQUIRED", "2027-02-06"));

        using var refused = await PostAsync(s.Owner, $"{s.Path}/submit");
        var problem = await refused.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ROSTER_INELIGIBLE_ENTRIES");
        var listed = problem.GetProperty("ineligibleEntries").EnumerateArray()
            .ToDictionary(e => e.GetProperty("personId").GetGuid(), e => e.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).ToArray());
        listed.Keys.ShouldBe([ronald, peter, arthur], ignoreOrder: true);
        listed[peter].ShouldBe(["AGE_UNKNOWN", "CONSENT_MISSING"]);

        // The refused submit changed nothing: still a draft.
        var draft = await s.Owner.ReadJsonAsync(s.Path, Ct);
        draft.GetProperty("status").GetString().ShouldBe("DRAFT");

        foreach (var person in new[] { ronald, peter, arthur })
        {
            var entryId = EntryOf(draft, person).GetProperty("id").GetGuid();
            await OkAsync(await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entryId}/remove", new { reason = "Not eligible for the under-23 league" }, Ct));
        }

        var submitted = await OkAsync(await PostAsync(s.Owner, $"{s.Path}/submit"));
        submitted.GetProperty("status").GetString().ShouldBe("SUBMITTED");
        EligibilityOf(submitted, faruk).ShouldBe("ELIGIBLE []");
        EntryOf(submitted, faruk).GetProperty("eligibility").GetProperty("rulesVersion").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_minor_without_consent_under_RECOMMENDED_is_conditional_and_passes_the_submit()
    {
        var s = await SetUpAsync();
        var arthur = await PlayerAsync(s, _arthurSsali, "14");
        var added = await AddEntryAsync(s.Owner, s.Path, new { personId = arthur });

        EligibilityOf(added, arthur).ShouldBe("CONDITIONAL [CONSENT_MISSING]");
        EntryOf(added, arthur).GetProperty("eligibility").GetProperty("consentRequirement").GetString().ShouldBe("RECOMMENDED");

        var submitted = await OkAsync(await PostAsync(s.Owner, $"{s.Path}/submit"));
        submitted.GetProperty("status").GetString().ShouldBe("SUBMITTED");
        EligibilityOf(submitted, arthur).ShouldBe("CONDITIONAL [CONSENT_MISSING]");

        var list = await s.Owner.ReadJsonAsync(RostersPath(s.League, s.Edition), Ct);
        var counts = list.GetProperty("items").EnumerateArray().Single().GetProperty("eligibility");
        (counts.GetProperty("eligible").GetInt32(), counts.GetProperty("conditional").GetInt32(), counts.GetProperty("ineligible").GetInt32(),
            counts.GetProperty("notEvaluated").GetInt32()).ShouldBe((11, 1, 0, 0));
    }

    [Fact]
    public async Task An_edition_can_tighten_the_tenant_s_consent_rule_but_never_loosen_it()
    {
        var s = await SetUpAsync(("eligibility.minor_consent_required", "OFF"));
        await TenantTestData.SetMinorRegistrationConsentAsync(App.Services, s.Tenant, TenantConsent.Required, Ct);
        var arthur = await PlayerAsync(s, _arthurSsali, "14");

        var added = await AddEntryAsync(s.Owner, s.Path, new { personId = arthur });

        EligibilityOf(added, arthur).ShouldBe("INELIGIBLE [CONSENT_MISSING]");
        EntryOf(added, arthur).GetProperty("eligibility").GetProperty("consentRequirement").GetString().ShouldBe("REQUIRED");
    }

    [Fact]
    public async Task An_entry_whose_membership_ended_after_submit_stays_flagged_through_approval_lock_and_recheck()
    {
        var s = await SetUpAsync();
        (await OkAsync(await PostAsync(s.Owner, $"{s.Path}/submit"))).GetProperty("status").GetString().ShouldBe("SUBMITTED");
        var john = s.Players[0];

        // John's membership ends before the roster's day: approval evaluates again, keeps the entry and flags it.
        await EndMembershipAsync(s.Tenant, john, new DateOnly(2026, 10, 16));
        var approved = await OkAsync(await PostAsync(s.Owner, $"{s.Path}/approve"));
        approved.GetProperty("status").GetString().ShouldBe("APPROVED");
        EligibilityOf(approved, john).ShouldBe("INELIGIBLE [MEMBERSHIP_MISSING]");
        EligibilityOf(approved, s.Players[1]).ShouldBe("ELIGIBLE []");

        // Locking evaluates again and refuses nothing either.
        var locked = await OkAsync(await PostAsync(s.Owner, $"{s.Path}/lock"));
        EligibilityOf(locked, john).ShouldBe("INELIGIBLE [MEMBERSHIP_MISSING]");

        // The team manager rechecks through the team's door, in any status.
        var manager = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "joan.nansubuga@kmsa.example", Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, s.Kestrels))).UserId, s.Tenant);
        var rechecked = await OkAsync(await PostAsync(manager, $"{TeamRosterPath(s.Kestrels, s.Roster)}/eligibility/recheck"));
        rechecked.GetProperty("status").GetString().ShouldBe("LOCKED");
        EligibilityOf(rechecked, john).ShouldBe("INELIGIBLE [MEMBERSHIP_MISSING]");

        // Each add, then submit, approve, lock and recheck appended a row per active entry: none is rewritten.
        (await EvaluationCountAsync(s.Tenant)).ShouldBe(11 * 5);
    }

    [Fact]
    public async Task Moving_the_edition_s_start_evaluates_its_rosters_again()
    {
        var s = await SetUpAsync(("eligibility.max_age", 26));
        var ronald = await PlayerAsync(s, _ronaldKizito, "12");
        EligibilityOf(await AddEntryAsync(s.Owner, s.Path, new { personId = ronald }), ronald).ShouldBe("ELIGIBLE []");
        var body = Edition2027();
        var overrides = (Dictionary<string, object?>)((Dictionary<string, object?>)body["rules"]!)["overrides"]!;
        overrides["roster.min"] = 11;
        overrides["eligibility.max_age"] = 26;

        // After his birthday: 27 on the edition's new start.
        body["startDate"] = "2027-05-08";
        using var moved = await s.Owner.PutAsJsonAsync(EditionPath(s.League, s.Edition), body, TestContext.Current.CancellationToken);
        await OkAsync(moved);

        var roster = await s.Owner.GetFromJsonAsync<JsonElement>(s.Path, TestContext.Current.CancellationToken);
        EligibilityOf(roster, ronald).ShouldBe("INELIGIBLE [AGE_OUT_OF_RANGE]");
        EligibilityOf(roster, s.Players[0]).ShouldBe("ELIGIBLE []");
    }

    [Fact]
    public async Task A_recheck_records_a_consent_given_after_the_entry_was_added()
    {
        var s = await SetUpAsync(("eligibility.minor_consent_required", "REQUIRED"));
        var arthur = await PlayerAsync(s, _arthurSsali, "14");
        EligibilityOf(await AddEntryAsync(s.Owner, s.Path, new { personId = arthur }), arthur).ShouldBe("INELIGIBLE [CONSENT_MISSING]");

        // Registry announces no new consent (Q78): the roster sees it at the next evaluation.
        await RecordConsentAsync(s.Tenant, arthur);
        EligibilityOf(await s.Owner.ReadJsonAsync(s.Path, Ct), arthur).ShouldBe("INELIGIBLE [CONSENT_MISSING]");

        var rechecked = await OkAsync(await PostAsync(s.Owner, $"{s.Path}/eligibility/recheck"));

        EligibilityOf(rechecked, arthur).ShouldBe("ELIGIBLE []");
        (await OkAsync(await PostAsync(s.Owner, $"{s.Path}/submit"))).GetProperty("status").GetString().ShouldBe("SUBMITTED");
    }

    [Fact]
    public async Task A_recheck_needs_the_permission_and_a_roster_of_the_edition()
    {
        var s = await SetUpAsync();
        var outsider = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "moses.kigozi@kmsa.example", Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, Guid.CreateVersion7()))).UserId, s.Tenant);

        using var forbidden = await PostAsync(outsider, $"{TeamRosterPath(s.Kestrels, s.Roster)}/eligibility/recheck");
        await forbidden.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");

        using var unknown = await PostAsync(s.Owner, $"{RosterPath(s.League, s.Edition, Guid.CreateVersion7())}/eligibility/recheck");
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "ROSTER_NOT_FOUND");
    }

    [Fact]
    public async Task An_override_with_a_reason_passes_the_submit_and_a_required_consent_can_t_be_overridden()
    {
        var s = await SetUpAsync(("eligibility.max_age", 23), ("eligibility.minor_consent_required", "REQUIRED"));
        var ronald = await PlayerAsync(s, _ronaldKizito, "12");
        var arthur = await PlayerAsync(s, _arthurSsali, "14");
        await AddEntryAsync(s.Owner, s.Path, new { personId = ronald });
        var added = await AddEntryAsync(s.Owner, s.Path, new { personId = arthur });

        // A minor's missing consent under REQUIRED is a legal requirement; an eligible entry has nothing to override.
        using (var consent = await OverrideAsync(s.Owner, s.Path, EntryIdOf(added, arthur), new { reason = "Guardian is travelling" }))
        {
            await consent.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ELIGIBILITY_OVERRIDE_NOT_ALLOWED");
        }

        using (var eligible = await OverrideAsync(s.Owner, s.Path, EntryIdOf(added, s.Players[0]), new { reason = "Just in case" }))
        {
            await eligible.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ELIGIBILITY_OVERRIDE_NOT_ALLOWED");
        }

        const string reason = "Over-age player allowed by the league board's dispensation";
        var overridden = await OkAsync(await OverrideAsync(
            s.Owner, s.Path, EntryIdOf(added, ronald), new { reason, expiresOn = "2027-06-30" }));

        EligibilityOf(overridden, ronald).ShouldBe("OVERRIDDEN [AGE_OUT_OF_RANGE]");
        var holding = EntryOf(overridden, ronald).GetProperty("eligibility").GetProperty("override");
        (holding.GetProperty("overriddenResult").GetString(), holding.GetProperty("reason").GetString(),
            holding.GetProperty("expiresOn").GetString()).ShouldBe(("INELIGIBLE", reason, "2027-06-30"));

        // Submit evaluates again; the same result keeps the override, so only Arthur stops it.
        using (var refused = await PostAsync(s.Owner, $"{s.Path}/submit"))
        {
            var problem = await refused.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ROSTER_INELIGIBLE_ENTRIES");
            problem.GetProperty("ineligibleEntries").EnumerateArray().Select(e => e.GetProperty("personId").GetGuid()).ShouldBe([arthur]);
        }

        await OkAsync(await s.Owner.PostAsJsonAsync(
            $"{s.Path}/entries/{EntryIdOf(added, arthur)}/remove", new { reason = "No guardian consent yet" }, Ct));
        var submitted = await OkAsync(await PostAsync(s.Owner, $"{s.Path}/submit"));
        submitted.GetProperty("status").GetString().ShouldBe("SUBMITTED");
        EligibilityOf(submitted, ronald).ShouldBe("OVERRIDDEN [AGE_OUT_OF_RANGE]");

        var list = await s.Owner.ReadJsonAsync(RostersPath(s.League, s.Edition), Ct);
        var counts = list.GetProperty("items").EnumerateArray().Single().GetProperty("eligibility");
        (counts.GetProperty("eligible").GetInt32(), counts.GetProperty("ineligible").GetInt32(), counts.GetProperty("overridden").GetInt32())
            .ShouldBe((11, 0, 1));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "roster.eligibility.override").ToList();
        entries.Count(e => e.Outcome == AuditOutcome.Success).ShouldBe(1);
        entries.Single(e => e.Outcome == AuditOutcome.Success).ShouldSatisfyAllConditions(
            e => e.Reason.ShouldBe(reason),
            e => e.EntityType.ShouldBe("Roster"),
            e => e.EntityId.ShouldBe(s.Roster));
        entries.Count(e => e.ErrorCode == "ELIGIBILITY_OVERRIDE_NOT_ALLOWED").ShouldBe(2);
    }

    [Fact]
    public async Task An_override_ends_after_its_last_day_or_when_a_later_evaluation_differs()
    {
        var s = await SetUpAsync(("eligibility.max_age", 23));
        var ronald = await PlayerAsync(s, _ronaldKizito, "12");
        var entry = EntryIdOf(await AddEntryAsync(s.Owner, s.Path, new { personId = ronald }), ronald);

        // KMSA's today is 17 October 2026: a last day before it is refused.
        using (var past = await OverrideAsync(s.Owner, s.Path, entry, new { reason = "Dispensation", expiresOn = "2026-10-16" }))
        {
            await past.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        }

        await OkAsync(await OverrideAsync(s.Owner, s.Path, entry, new { reason = "Dispensation until the board meets", expiresOn = "2026-10-20" }));

        // A recheck with the same facts keeps it.
        EligibilityOf(await OkAsync(await PostAsync(s.Owner, $"{s.Path}/eligibility/recheck")), ronald).ShouldBe("OVERRIDDEN [AGE_OUT_OF_RANGE]");

        // After its last day, reads show the result it overrode and submit refuses the entry again.
        App.Clock.Advance(TimeSpan.FromDays(4));
        var expired = await s.Owner.ReadJsonAsync(s.Path, Ct);
        EligibilityOf(expired, ronald).ShouldBe("INELIGIBLE [AGE_OUT_OF_RANGE]");
        EntryOf(expired, ronald).GetProperty("eligibility").GetProperty("override").ValueKind.ShouldBe(JsonValueKind.Null);
        using (var refused = await PostAsync(s.Owner, $"{s.Path}/submit"))
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ROSTER_INELIGIBLE_ENTRIES");
        }

        // A new override without a last day holds until an evaluation differs: the membership ends, and it ends for good.
        EligibilityOf(await OkAsync(await OverrideAsync(s.Owner, s.Path, entry, new { reason = "Dispensation confirmed by the board" })), ronald)
            .ShouldBe("OVERRIDDEN [AGE_OUT_OF_RANGE]");
        await EndMembershipAsync(s.Tenant, ronald, new DateOnly(2026, 10, 20));
        var differs = await OkAsync(await PostAsync(s.Owner, $"{s.Path}/eligibility/recheck"));
        EligibilityOf(differs, ronald).ShouldBe("INELIGIBLE [MEMBERSHIP_MISSING, AGE_OUT_OF_RANGE]");
    }

    [Fact]
    public async Task A_conditional_entry_can_be_overridden_and_one_never_evaluated_can_t()
    {
        var s = await SetUpAsync();
        var arthur = await PlayerAsync(s, _arthurSsali, "14");
        var entry = EntryIdOf(await AddEntryAsync(s.Owner, s.Path, new { personId = arthur }), arthur);

        // A minor's missing consent under RECOMMENDED is conditional, and that can be overridden.
        var overridden = await OkAsync(await OverrideAsync(s.Owner, s.Path, entry, new { reason = "Consent form seen at the club office" }));
        EligibilityOf(overridden, arthur).ShouldBe("OVERRIDDEN [CONSENT_MISSING]");
        EntryOf(overridden, arthur).GetProperty("eligibility").GetProperty("override").GetProperty("overriddenResult").GetString()
            .ShouldBe("CONDITIONAL");

        // Every add evaluates its entry, so one never evaluated is written directly here.
        var unevaluated = await AddEntryDirectlyAsync(s, await PlayerAsync(s, _ronaldKizito, "12"));
        using var refused = await OverrideAsync(s.Owner, s.Path, unevaluated, new { reason = "Dispensation" });
        await refused.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ELIGIBILITY_OVERRIDE_NOT_ALLOWED");
    }

    [Fact]
    public async Task An_override_needs_the_competition_s_permission_and_an_active_entry()
    {
        var s = await SetUpAsync(("eligibility.max_age", 23));
        var ronald = await PlayerAsync(s, _ronaldKizito, "12");
        var entry = EntryIdOf(await AddEntryAsync(s.Owner, s.Path, new { personId = ronald }), ronald);
        var manager = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "joan.nansubuga@kmsa.example", Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, s.Kestrels))).UserId, s.Tenant);

        using (var forbidden = await OverrideAsync(manager, s.Path, entry, new { reason = "Our best striker" }))
        {
            await forbidden.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var unknown = await OverrideAsync(s.Owner, s.Path, Guid.CreateVersion7(), new { reason = "Dispensation" }))
        {
            await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "ROSTER_ENTRY_NOT_FOUND");
        }

        using (var noReason = await OverrideAsync(s.Owner, s.Path, entry, new { reason = " " }))
        {
            await noReason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        }

        await OkAsync(await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entry}/remove", new { reason = "Left the club" }, Ct));
        using var removed = await OverrideAsync(s.Owner, s.Path, entry, new { reason = "Dispensation" });
        await removed.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_ENTRY_REMOVED");
    }

    private static async Task<HttpResponseMessage> OverrideAsync(HttpClient client, string path, Guid entryId, object body) =>
        await client.PostAsJsonAsync($"{path}/entries/{entryId}/eligibility/override", body, TestContext.Current.CancellationToken);

    private static Guid EntryIdOf(JsonElement roster, Guid personId) => EntryOf(roster, personId).GetProperty("id").GetGuid();

    /// <summary>An entry added to the roster without the endpoint, so without an evaluation.</summary>
    private async Task<Guid> AddEntryDirectlyAsync(Setup s, Guid personId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(s.Tenant);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var roster = await context.Set<Roster>().Include(r => r.Entries).SingleAsync(r => r.Id == s.Roster, Ct);
        var entry = roster.AddEntry(personId, Guid.CreateVersion7(), "12", null, 30, new DateOnly(2026, 10, 17)).Value;
        await context.SaveChangesAsync(Ct);
        return entry.Id;
    }

    /// <summary>The number of evaluations stored for the tenant.</summary>
    private async Task<int> EvaluationCountAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<EligibilityEvaluation>().CountAsync(Ct);
    }

    /// <summary>A guardian's consent with <c>DATA_PROCESSING</c>, given on 10 October 2026.</summary>
    private async Task RecordConsentAsync(Guid tenantId, Guid personId)
    {
        await using var scope = RegistryTestData.ScopeFor(App.Services, tenantId, out var context);
        var person = await context.Set<Person>().Include(p => p.Consents).SingleAsync(p => p.Id == personId, Ct);
        var details = new GuardianConsentDetails(
            "Sarah Nakato", GuardianRelationship.Mother, "+256 701 552 980", [ConsentScope.DataProcessing], new DateOnly(2026, 10, 10));
        person.RecordConsent(details, AgeStatus.Minor, SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>Ends the person's membership in the team on <paramref name="lastDay"/>, directly.</summary>
    private async Task EndMembershipAsync(Guid tenantId, Guid personId, DateOnly lastDay)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        var membership = await context.Set<PlayerMembership>().Include(m => m.StatusHistory).SingleAsync(m => m.PersonId == personId, Ct);
        membership.End(new MembershipEnding(lastDay, MembershipEndReason.Released, null), SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }
}
