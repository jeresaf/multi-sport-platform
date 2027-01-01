using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Competitions.RosterRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Rosters (S09-T4a1; D9, D10, D15, D18): created with the approval, built from the team's players through both doors,
/// with their numbers, the other rosters of the edition and the limit; the reads; who may build them.
/// </summary>
public sealed class RosterTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    /// <summary>
    /// KMSA with football, Metro Football League's 2027 edition (direct entry, a draft, <c>roster.max</c> as given),
    /// Kisaasi Kestrels FC entered (so its roster exists) and John Ssekandi, a Kestrels player wearing 9 as a CM.
    /// </summary>
    private async Task<Setup> SetUpAsync(int rosterMax = 30)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        var overrides = (Dictionary<string, object?>)((Dictionary<string, object?>)body["rules"]!)["overrides"]!;
        overrides["roster.min"] = 11;
        overrides["roster.max"] = rosterMax;
        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var registration = IdOf(await EnterTeamAsync(owner, league, edition, kestrels));
        var roster = await RosterIdAsync(owner, league, edition, registration);
        var john = await PlayerAsync(kmsa, kestrels, JohnSsekandi, "9", "CM");
        return new(kmsa, owner, league, edition, kestrels, registration, roster, john);
    }

    private sealed record Setup(
        Guid Tenant, HttpClient Owner, Guid League, Guid Edition, Guid Kestrels, Guid Registration, Guid Roster, Guid John)
    {
        public string Path => RosterPath(League, Edition, Roster);
    }

    private async Task<Guid> TeamAsync(Guid tenant, string name) =>
        (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, Football)).Id;

    /// <summary>A footballer of the tenant with an open membership of <paramref name="teamId"/>.</summary>
    private async Task<Guid> PlayerAsync(Guid tenant, Guid teamId, PersonBiodata biodata, string? number, string? position)
    {
        var person = await SavePlayerAsync(App.Services, tenant, biodata, Football);
        await SaveMembershipAsync(App.Services, tenant, teamId, person.Id, Football, number, position);
        return person.Id;
    }

    private async Task<HttpClient> TeamManagerAsync(Guid tenant, Guid teamId, string mailbox) =>
        App.ClientFor((await CreateMemberAsync(
            App.Services, tenant, mailbox, Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, teamId))).UserId, tenant);

    [Fact]
    public async Task An_entrant_gets_a_draft_roster_shown_in_the_edition_the_list_and_the_team_s_entries()
    {
        var s = await SetUpAsync();

        using var read = await s.Owner.GetAsync(s.Path, Ct);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        var roster = await read.Content.ReadFromJsonAsync<JsonElement>(Ct);
        read.Headers.ETag!.Tag.ShouldBe($"\"{roster.GetProperty("version").GetUInt32()}\"");
        (roster.GetProperty("status").GetString(), roster.GetProperty("registrationStatus").GetString())
            .ShouldBe(("DRAFT", "APPROVED"));
        roster.GetProperty("team").GetProperty("name").GetString().ShouldBe("Kisaasi Kestrels FC");
        roster.GetProperty("limits").GetProperty("min").GetInt32().ShouldBe(11);
        roster.GetProperty("limits").GetProperty("max").GetInt32().ShouldBe(30);
        roster.GetProperty("limits").GetProperty("requiresApproval").GetBoolean().ShouldBeTrue();
        roster.GetProperty("entries").GetArrayLength().ShouldBe(0);
        roster.GetProperty("history").EnumerateArray().Single().GetProperty("toStatus").GetString().ShouldBe("DRAFT");

        using var edition = await s.Owner.GetAsync(EditionPath(s.League, s.Edition), Ct);
        (await edition.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rosters").GetProperty("draft").GetInt32().ShouldBe(1);

        using var entries = await s.Owner.GetAsync(CompetitionEntriesPath(s.Kestrels), Ct);
        var entry = (await entries.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray().Single();
        entry.GetProperty("roster").GetProperty("id").GetGuid().ShouldBe(s.Roster);
        entry.GetProperty("roster").GetProperty("status").GetString().ShouldBe("DRAFT");
    }

    [Fact]
    public async Task An_application_approved_by_the_competition_gets_its_roster_and_a_draft_has_none()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = IdOf(await CreateEditionAsync(owner, league, RegistrationEdition()));
        await OpenRegistrationAsync(owner, league, edition);
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var ntinda = await TeamAsync(kmsa, "Ntinda United FC");
        var applied = IdOf(await ApplyAsync(owner, kestrels, edition));
        await ChangeAsTeamAsync(owner, kestrels, applied, "submit");
        IdOf(await ApplyAsync(owner, ntinda, edition));

        await DecideAsync(owner, league, edition, applied, "approve");

        using var list = await owner.GetAsync(RostersPath(league, edition), Ct);
        var items = (await list.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray().ToList();
        items.ShouldHaveSingleItem().GetProperty("registrationId").GetGuid().ShouldBe(applied);
        items[0].GetProperty("activeEntries").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task Only_the_team_s_current_players_are_added_with_their_membership_s_number_and_position_by_default()
    {
        var s = await SetUpAsync();
        var outsider = (await SavePlayerAsync(App.Services, s.Tenant, DenisOpoka, Football)).Id;
        var released = (await SavePlayerAsync(App.Services, s.Tenant, IvanMukasa, Football)).Id;

        // Released before the roster's day (the edition's start, 6 February 2027): no longer a candidate.
        await SaveMembershipAsync(App.Services, s.Tenant, s.Kestrels, released, Football, "4", "CB", lastDay: new DateOnly(2027, 1, 31));

        using var candidates = await s.Owner.GetAsync($"{s.Path}/candidates", Ct);
        var list = await candidates.Content.ReadFromJsonAsync<JsonElement>(Ct);
        list.GetProperty("onDate").GetString().ShouldBe("2027-02-06");
        var john = list.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        (john.GetProperty("person").GetProperty("id").GetGuid(), john.GetProperty("shirtNumber").GetString(), john.GetProperty("position").GetString())
            .ShouldBe((s.John, "9", "CM"));
        john.GetProperty("entryId").ValueKind.ShouldBe(JsonValueKind.Null);

        var roster = await AddEntryAsync(s.Owner, s.Path, new { personId = s.John });

        var entry = EntryOf(roster, s.John);
        (entry.GetProperty("shirtNumber").GetString(), entry.GetProperty("position").GetString(), entry.GetProperty("addedOn").GetString())
            .ShouldBe(("9", "CM", "2026-10-17"));
        entry.GetProperty("person").GetProperty("displayName").GetString().ShouldBe("John Ssekandi");

        foreach (var person in new[] { outsider, released })
        {
            using var refused = await s.Owner.PostAsJsonAsync($"{s.Path}/entries", new { personId = person }, Ct);
            FieldsOf(await refused.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ROSTER_PERSON_NOT_A_MEMBER")).ShouldBe(["personId"]);
        }

        using var again = await s.Owner.PostAsJsonAsync($"{s.Path}/entries", new { personId = s.John, shirtNumber = "10" }, Ct);
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_PERSON_ALREADY_ADDED");

        using var after = await s.Owner.GetAsync($"{s.Path}/candidates", Ct);
        (await after.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items")[0].GetProperty("entryId").GetGuid()
            .ShouldBe(entry.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_taken_number_a_person_on_another_roster_of_the_edition_and_a_full_roster_are_refused()
    {
        var s = await SetUpAsync(rosterMax: 18);
        await AddEntryAsync(s.Owner, s.Path, new { personId = s.John });
        var denis = await PlayerAsync(s.Tenant, s.Kestrels, DenisOpoka, "9", "LW");

        using var taken = await s.Owner.PostAsJsonAsync($"{s.Path}/entries", new { personId = denis }, Ct);

        var problem = await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_SHIRT_NUMBER_TAKEN");
        FieldsOf(problem).ShouldBe(["shirtNumber"]);
        problem.GetProperty("heldBy").GetProperty("name").GetString().ShouldBe("John Ssekandi");
        await AddEntryAsync(s.Owner, s.Path, new { personId = denis, shirtNumber = "11" });

        // John also plays for Ntinda United FC, entered in the same edition: one roster per person and edition.
        var ntinda = await TeamAsync(s.Tenant, "Ntinda United FC");
        await SaveMembershipAsync(App.Services, s.Tenant, ntinda, s.John, Football, "9", null);
        var ntindaRegistration = IdOf(await EnterTeamAsync(s.Owner, s.League, s.Edition, ntinda));
        var ntindaRoster = RosterPath(s.League, s.Edition, await RosterIdAsync(s.Owner, s.League, s.Edition, ntindaRegistration));
        using var elsewhere = await s.Owner.PostAsJsonAsync($"{ntindaRoster}/entries", new { personId = s.John }, Ct);
        var held = await elsewhere.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_PERSON_ON_ANOTHER_ROSTER");
        held.GetProperty("heldBy").GetProperty("rosterId").GetGuid().ShouldBe(s.Roster);
        held.GetProperty("heldBy").GetProperty("name").GetString().ShouldBe("Kisaasi Kestrels FC");

        // roster.max is 18 (football's least: 11 starters and 7 on the bench): sixteen more fill it.
        string[] givenNames = ["Ronald", "Brian", "Isaac", "Joseph", "Patrick", "Samuel", "Emmanuel", "Hassan",
            "Ivan", "Allan", "Geoffrey", "Martin", "Simon", "Paul", "Robert", "Fred"];
        string[] familyNames = ["Kizza", "Mugisha", "Nsubuga", "Waiswa", "Ochieng", "Kato", "Lubega", "Wasswa",
            "Tumusiime", "Mukasa", "Byaruhanga", "Odongo", "Kintu", "Ssali", "Ouma", "Kyeyune"];
        for (var i = 0; i < 16; i++)
        {
            var player = await PlayerAsync(s.Tenant, s.Kestrels, new PersonBiodata(givenNames[i], familyNames[i]), $"{20 + i}", null);
            await AddEntryAsync(s.Owner, s.Path, new { personId = player });
        }

        var nineteenth = await PlayerAsync(s.Tenant, s.Kestrels, new PersonBiodata("Moses", "Okello"), "40", null);
        using var full = await s.Owner.PostAsJsonAsync($"{s.Path}/entries", new { personId = nineteenth }, Ct);
        await full.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_FULL");
    }

    [Theory]
    [InlineData("withdraw")]
    [InlineData("disqualify")]
    public async Task A_removed_entrant_s_player_can_join_a_team_still_in(string move)
    {
        var s = await SetUpAsync();
        await AddEntryAsync(s.Owner, s.Path, new { personId = s.John });
        using var removed = await s.Owner.PostAsJsonAsync(
            DecisionPath(s.League, s.Edition, s.Registration, move),
            move == "withdraw" ? new { } : (object)new { reason = "Broke the entry rules" },
            Ct);
        removed.StatusCode.ShouldBe(HttpStatusCode.OK, await removed.Content.ReadAsStringAsync(Ct));

        var ntinda = await TeamAsync(s.Tenant, "Ntinda United FC");
        await SaveMembershipAsync(App.Services, s.Tenant, ntinda, s.John, Football, "9", null);
        var registration = IdOf(await EnterTeamAsync(s.Owner, s.League, s.Edition, ntinda));
        var roster = RosterPath(s.League, s.Edition, await RosterIdAsync(s.Owner, s.League, s.Edition, registration));
        using var added = await s.Owner.PostAsJsonAsync($"{roster}/entries", new { personId = s.John }, Ct);

        added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_membership_s_position_the_edition_s_sport_version_lacks_is_left_out_not_refused()
    {
        var s = await SetUpAsync();
        var denis = await PlayerAsync(s.Tenant, s.Kestrels, DenisOpoka, "11", "LIBERO");

        var roster = await AddEntryAsync(s.Owner, s.Path, new { personId = denis });

        roster.GetProperty("entries").EnumerateArray().Single().GetProperty("position").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task An_entry_s_number_and_position_change_a_removed_entry_stays_and_the_person_may_be_added_again()
    {
        var s = await SetUpAsync();
        var entryId = EntryOf(await AddEntryAsync(s.Owner, s.Path, new { personId = s.John }), s.John).GetProperty("id").GetGuid();

        using var unknown = await s.Owner.PutAsJsonAsync($"{s.Path}/entries/{entryId}", new { shirtNumber = "8", position = "TB_STRIKER" }, Ct);
        FieldsOf(await unknown.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "ROSTER_POSITION_UNKNOWN")).ShouldBe(["position"]);
        using var updated = await s.Owner.PutAsJsonAsync($"{s.Path}/entries/{entryId}", new { shirtNumber = "8", position = "DM" }, Ct);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var changed = EntryOf(await updated.Content.ReadFromJsonAsync<JsonElement>(Ct), s.John);
        (changed.GetProperty("shirtNumber").GetString(), changed.GetProperty("position").GetString()).ShouldBe(("8", "DM"));

        using var noReason = await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entryId}/remove", new { reason = " " }, Ct);
        await noReason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        using var removed = await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entryId}/remove", new { reason = "Injured for the season" }, Ct);
        removed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var roster = await removed.Content.ReadFromJsonAsync<JsonElement>(Ct);
        roster.GetProperty("entries").GetArrayLength().ShouldBe(0);
        var gone = roster.GetProperty("removedEntries").EnumerateArray().Single();
        (gone.GetProperty("status").GetString(), gone.GetProperty("removalReason").GetString(), gone.GetProperty("removedOn").GetString())
            .ShouldBe(("REMOVED", "Injured for the season", "2026-10-17"));

        using var twice = await s.Owner.PostAsJsonAsync($"{s.Path}/entries/{entryId}/remove", new { reason = "Again" }, Ct);
        await twice.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_ENTRY_REMOVED");
        using var missing = await s.Owner.PutAsJsonAsync($"{s.Path}/entries/{Guid.CreateVersion7()}", new { shirtNumber = "8" }, Ct);
        await missing.ShouldBeProblemAsync(HttpStatusCode.NotFound, "ROSTER_ENTRY_NOT_FOUND");

        var again = await AddEntryAsync(s.Owner, s.Path, new { personId = s.John });
        EntryOf(again, s.John).GetProperty("id").GetGuid().ShouldNotBe(entryId);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.EntityId == s.Roster).ToList();
        audit.Count(e => e.ActionCode == "roster.entry.add").ShouldBe(2);
        audit.ShouldContain(e => e.ActionCode == "roster.entry.remove" && e.Reason == "Injured for the season");
    }

    [Fact]
    public async Task A_withdrawn_team_s_roster_and_a_cancelled_edition_s_take_no_change()
    {
        var s = await SetUpAsync();
        await DecideAsync(s.Owner, s.League, s.Edition, s.Registration, "withdraw");

        using var withdrawn = await s.Owner.PostAsJsonAsync($"{s.Path}/entries", new { personId = s.John }, Ct);
        await withdrawn.ShouldBeProblemAsync(HttpStatusCode.Conflict, "ROSTER_ENTRANT_REMOVED");

        // The roster stays readable, with its registration's status.
        using var read = await s.Owner.GetAsync(s.Path, Ct);
        (await read.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("registrationStatus").GetString().ShouldBe("WITHDRAWN");
        using var edition = await s.Owner.GetAsync(EditionPath(s.League, s.Edition), Ct);
        (await edition.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rosters").GetProperty("draft").GetInt32().ShouldBe(0);

        var ntinda = await TeamAsync(s.Tenant, "Ntinda United FC");
        var ntindaRegistration = IdOf(await EnterTeamAsync(s.Owner, s.League, s.Edition, ntinda));
        var ntindaRoster = RosterPath(s.League, s.Edition, await RosterIdAsync(s.Owner, s.League, s.Edition, ntindaRegistration));
        await CancelEditionAsync(s.Owner, s.League, s.Edition, "Not held this year");
        using var cancelled = await s.Owner.PostAsJsonAsync($"{ntindaRoster}/entries", new { personId = s.John }, Ct);
        await cancelled.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
    }

    [Fact]
    public async Task A_team_manager_builds_the_team_s_roster_through_its_door_only()
    {
        var s = await SetUpAsync();
        var joan = await TeamManagerAsync(s.Tenant, s.Kestrels, "joan.nansubuga@kmsa.example");
        var ntinda = await TeamAsync(s.Tenant, "Ntinda United FC");
        var ntindaRoster = await RosterIdAsync(s.Owner, s.League, s.Edition, IdOf(await EnterTeamAsync(s.Owner, s.League, s.Edition, ntinda)));
        var teamPath = TeamRosterPath(s.Kestrels, s.Roster);

        using var candidates = await joan.GetAsync($"{teamPath}/candidates", Ct);
        candidates.StatusCode.ShouldBe(HttpStatusCode.OK);
        var roster = await AddEntryAsync(joan, teamPath, new { personId = s.John, shirtNumber = "7" });
        EntryOf(roster, s.John).GetProperty("shirtNumber").GetString().ShouldBe("7");
        using var read = await joan.GetAsync(teamPath, Ct);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Another team's roster through this team's door is not found; another team's door and the competition's are 403.
        using var other = await joan.GetAsync(TeamRosterPath(s.Kestrels, ntindaRoster), Ct);
        await other.ShouldBeProblemAsync(HttpStatusCode.NotFound, "ROSTER_NOT_FOUND");
        using var otherDoor = await joan.GetAsync(TeamRosterPath(ntinda, ntindaRoster), Ct);
        await otherDoor.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        using var competitionDoor = await joan.PostAsJsonAsync($"{s.Path}/entries", new { personId = s.John }, Ct);
        await competitionDoor.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");

        // An unknown team in the route.
        using var unknownTeam = await s.Owner.GetAsync(TeamRosterPath(Guid.CreateVersion7(), s.Roster), Ct);
        await unknownTeam.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_TEAM_NOT_FOUND");
    }

    [Fact]
    public async Task A_competition_manager_builds_their_competition_s_rosters_and_a_registrar_only_reads()
    {
        var s = await SetUpAsync();
        var cup = await LeagueAsync(s.Owner, "Metro Under-17 Cup");
        var moses = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, s.League))).UserId, s.Tenant);
        var ruth = App.ClientFor((await CreateMemberAsync(
            App.Services, s.Tenant, "ruth.akello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, cup))).UserId, s.Tenant);
        var registrar = await MemberAsync(s.Tenant, "kmsa", IdentityRoles.Registrar);

        await AddEntryAsync(moses, s.Path, new { personId = s.John });

        using var otherCompetition = await ruth.GetAsync(s.Path, Ct);
        await otherCompetition.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        using var reads = await registrar.GetAsync(s.Path, Ct);
        reads.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var adds = await registrar.PostAsJsonAsync($"{s.Path}/entries", new { personId = s.John }, Ct);
        await adds.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        using var candidates = await registrar.GetAsync($"{s.Path}/candidates", Ct);
        await candidates.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }

    [Fact]
    public async Task A_roster_of_another_edition_or_tenant_is_not_found()
    {
        var s = await SetUpAsync();
        var other = IdOf(await CreateEditionAsync(s.Owner, s.League, Edition2027("2028")));
        var (_, elsscOwner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var elsscLeague = await LeagueAsync(elsscOwner, "Entebbe Schools League");

        using var wrongEdition = await s.Owner.GetAsync(RosterPath(s.League, other, s.Roster), Ct);
        await wrongEdition.ShouldBeProblemAsync(HttpStatusCode.NotFound, "ROSTER_NOT_FOUND");
        using var otherTenant = await elsscOwner.GetAsync(RosterPath(s.League, s.Edition, s.Roster), Ct);
        await otherTenant.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        using var otherTenantList = await elsscOwner.GetAsync(RostersPath(elsscLeague, s.Edition), Ct);
        await otherTenantList.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
    }
}
