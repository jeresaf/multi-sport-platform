using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.StaffAssignmentRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// The add forms' person searches (S08-T4b; D15, D17): <c>GET /teams/{teamId}/player-candidates</c> and
/// <c>…/staff-candidates</c>. Two people of one name are told apart by birth year and current team; only people with the
/// profile (players) or capability (staff) for the team's variant are found. Allowed and denied for each action are in
/// <c>AuthorizationMatrixTests</c>.
/// </summary>
public sealed class TeamCandidatesTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly PersonBiodata _peterOchiengSenior = new("Peter", "Ochieng", DateOfBirth: new DateOnly(1998, 2, 14));
    private static readonly PersonBiodata _peterOchiengJunior = new("Peter", "Ochieng", DateOfBirth: new DateOnly(2010, 6, 3));

    private static string PlayerCandidatesPath(Guid teamId, string query) => $"/api/admin/v1/teams/{teamId}/player-candidates{query}";

    private static string StaffCandidatesPath(Guid teamId, string query) => $"/api/admin/v1/teams/{teamId}/staff-candidates{query}";

    [Fact]
    public async Task The_player_search_finds_both_Peter_Ochiengs_with_their_current_teams_and_only_athletes_of_the_variant()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var comets = await SaveTeamAsync(
            App.Services, kmsa.TenantId, "Bukoto Comets FC", renamedTo: ("Bukoto Lakers FC", new DateOnly(2026, 1, 1)));
        var hoopers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Hoopers", variant: Testhoop);
        var senior = await SavePlayerAsync(App.Services, kmsa.TenantId, _peterOchiengSenior, TestballFull, Testhoop);
        var junior = await SavePlayerAsync(App.Services, kmsa.TenantId, _peterOchiengJunior);
        // Not found: a testhoop player only, a person without an athlete profile, and an archived player.
        await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochola"), Testhoop);
        await SavePersonAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Okello"), Ct);
        var archived = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Obua"));
        await ChangeStatusAsync(App.Services, kmsa.TenantId, archived.Id, PersonTransition.Archive, Ct);

        var atComets = await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = senior.Id, startDate = "2025-03-01" });
        // Suspended is still a member (S08 D5): it stays in current.
        using var suspended = await kmsa.Client.PostAsJsonAsync(
            MembershipPath(comets.Id, atComets.GetProperty("id").GetGuid()) + "/suspend", new { reason = "Registration fee unpaid" }, Ct);
        suspended.StatusCode.ShouldBe(HttpStatusCode.OK, await suspended.Content.ReadAsStringAsync(Ct));
        await AddPlayerAsync(kmsa.Client, hoopers.Id, new { personId = senior.Id, startDate = "2025-03-01" });
        var past = await AddPlayerAsync(kmsa.Client, kestrels.Id, new
        {
            personId = junior.Id,
            startDate = "2024-01-01",
            endDate = "2024-12-31",
            endReason = "RELEASED",
        });

        var found = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=peter"), Ct);

        found.EnumerateObject().Select(p => p.Name).ShouldBe(["items", "hasMore"]);
        found.GetProperty("hasMore").GetBoolean().ShouldBeFalse();
        var items = found.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("person").GetProperty("id").GetGuid()).ShouldBe([senior.Id, junior.Id], ignoreOrder: true);
        var seniorRow = items.Single(i => i.GetProperty("person").GetProperty("id").GetGuid() == senior.Id);
        seniorRow.GetProperty("person").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["id", "displayName", "birthYear", "ageStatus", "status", "profileStatus", "primaryPosition"]);
        seniorRow.GetProperty("person").GetProperty("displayName").GetString().ShouldBe("Peter Ochieng");
        seniorRow.GetProperty("person").GetProperty("birthYear").GetInt32().ShouldBe(1998);
        seniorRow.GetProperty("person").GetProperty("ageStatus").GetString().ShouldBe("ADULT");
        seniorRow.GetProperty("person").GetProperty("status").GetString().ShouldBe("ACTIVE");
        seniorRow.GetProperty("person").GetProperty("profileStatus").GetString().ShouldBe("ACTIVE");
        // The athlete profile's primary position for the team's variant, so Add player starts from it (S08 D8).
        seniorRow.GetProperty("person").GetProperty("primaryPosition").GetString().ShouldBe("TB_STRIKER");
        // Only the testball membership, its team as named now.
        var current = seniorRow.GetProperty("current").EnumerateArray().ShouldHaveSingleItem();
        current.GetProperty("id").GetGuid().ShouldBe(atComets.GetProperty("id").GetGuid());
        current.GetProperty("team").GetProperty("id").GetGuid().ShouldBe(comets.Id);
        current.GetProperty("team").GetProperty("name").GetString().ShouldBe("Bukoto Lakers FC");
        current.GetProperty("startDate").GetString().ShouldBe("2025-03-01");
        current.GetProperty("isLoan").GetBoolean().ShouldBeFalse();
        current.GetProperty("role").ValueKind.ShouldBe(JsonValueKind.Null);

        var juniorRow = items.Single(i => i.GetProperty("person").GetProperty("id").GetGuid() == junior.Id);
        juniorRow.GetProperty("person").GetProperty("birthYear").GetInt32().ShouldBe(2010);
        juniorRow.GetProperty("person").GetProperty("ageStatus").GetString().ShouldBe("MINOR");
        juniorRow.GetProperty("current").GetArrayLength().ShouldBe(0, $"{past.GetProperty("id")} has ended.");

        // The testhoop team finds the testhoop players instead.
        var hoop = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(hoopers.Id, "?q=peter"), Ct);
        hoop.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("displayName").GetString())
            .ShouldBe(["Peter Ochieng", "Peter Ochola"], ignoreOrder: true);
        hoop.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("primaryPosition").GetString())
            .ShouldBe(["TH_FORWARD", "TH_FORWARD"], "Each the testhoop profile's position.");
    }

    [Fact]
    public async Task The_player_search_matches_by_similarity_sorts_by_last_then_first_name_and_returns_at_most_twenty()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        string[] firstNames =
        [
            "Aisha", "Brian", "Collins", "Daphne", "Edwin", "Faith", "Gloria", "Henry", "Irene", "Joel", "Kevin", "Lydia",
            "Moses", "Naome", "Oscar", "Patience", "Ronald", "Sarah", "Tonny", "Winnie", "Yusuf",
        ];
        foreach (var first in firstNames)
        {
            await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata(first, "Nakato"));
        }

        await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Agnes", "Akiror"));
        await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Agnes", "Nakabugo"));

        var many = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=Nakato"), Ct);
        var misspelt = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=Akirorr"), Ct);
        var agnes = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=agnes"), Ct);

        many.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("displayName").GetString())
            .ShouldBe([.. firstNames.Take(20).Select(first => $"{first} Nakato")]);
        many.GetProperty("hasMore").GetBoolean().ShouldBeTrue("Yusuf Nakato, the 21st, was left out.");
        misspelt.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("displayName").GetString())
            .ShouldBe(["Agnes Akiror"]);
        agnes.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("displayName").GetString())
            .ShouldBe(["Agnes Akiror", "Agnes Nakabugo"]);
        agnes.GetProperty("hasMore").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task The_staff_search_finds_people_with_a_capability_for_the_variant_and_role_with_their_open_assignments()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var hoopers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Hoopers", variant: Testhoop);
        var charles = await SaveStaffAsync(App.Services, kmsa.TenantId, CharlesMwesigwa, (TestballFull, "TB_COACH"));
        var physio = await SaveStaffAsync(
            App.Services, kmsa.TenantId, new PersonBiodata("Charity", "Mbabazi"), (TestballFull, "TB_PHYSIO"), (Testhoop, "TH_COACH"));
        // Not found: a testhoop coach only, and a player without a staff profile.
        await SaveStaffAsync(App.Services, kmsa.TenantId, new PersonBiodata("Charles", "Mugisha"), (Testhoop, "TH_COACH"));
        await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Charlotte", "Mutesi"));

        var coaching = await AddStaffAsync(kmsa.Client, swifts.Id, new { personId = charles.Id, role = "TB_COACH", startDate = "2026-01-01" });
        // An ended assignment is not current.
        await AddStaffAsync(kmsa.Client, kestrels.Id, new
        {
            personId = charles.Id,
            role = "TB_COACH",
            startDate = "2025-01-01",
            endDate = "2025-06-30",
            endReason = "RELEASED",
        });
        await AddStaffAsync(kmsa.Client, hoopers.Id, new { personId = physio.Id, role = "TH_COACH", startDate = "2026-02-01" });

        var all = await kmsa.Client.ReadJsonAsync(StaffCandidatesPath(kestrels.Id, "?q=char"), Ct);
        var coaches = await kmsa.Client.ReadJsonAsync(StaffCandidatesPath(kestrels.Id, "?q=char&role=TB_COACH"), Ct);

        static IEnumerable<string?> Names(JsonElement list) =>
            list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("displayName").GetString());

        Names(all).ShouldBe(["Charity Mbabazi", "Charles Mwesigwa"]);
        all.GetProperty("items")[0].GetProperty("current").GetArrayLength().ShouldBe(0, "Charity's coaching is in testhoop.");
        Names(coaches).ShouldBe(["Charles Mwesigwa"]);
        var current = coaches.GetProperty("items")[0].GetProperty("current").EnumerateArray().ShouldHaveSingleItem();
        current.GetProperty("id").GetGuid().ShouldBe(coaching.GetProperty("id").GetGuid());
        current.GetProperty("team").GetProperty("name").GetString().ShouldBe("Ntinda Swifts FC");
        current.GetProperty("role").GetString().ShouldBe("TB_COACH");
        current.GetProperty("startDate").GetString().ShouldBe("2026-01-01");
        current.GetProperty("isLoan").ValueKind.ShouldBe(JsonValueKind.Null, "Staff assignments have no loan flag.");
        coaches.GetProperty("items")[0].GetProperty("person").GetProperty("profileStatus").GetString().ShouldBe("ACTIVE");
        coaches.GetProperty("items")[0].GetProperty("person").GetProperty("primaryPosition").ValueKind
            .ShouldBe(JsonValueKind.Null, "Staff candidates have no position.");
    }

    [Fact]
    public async Task The_search_matches_an_alias_or_an_identifier_shows_an_inactive_persons_status_and_skips_an_archived_profile()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        Guid nicknamed, identified, archived;
        await using (var scope = ScopeFor(App.Services, kmsa.TenantId, out var context))
        {
            var winnie = NewPlayer(new PersonBiodata("Winnie", "Nabukenya"));
            winnie.AddAlias("Bukeee", AliasKind.Nickname);
            var moses = NewPlayer(new PersonBiodata("Moses", "Kiggundu"));
            var retired = NewPlayer(new PersonBiodata("Ronald", "Bukenya"));
            retired.ChangeAthleteProfileStatus(retired.AthleteProfiles.Single().Id, ProfileStatus.Archived, "Stopped playing", SystemActor.Instance, Now)
                .IsSuccess.ShouldBeTrue();
            context.AddRange(winnie, moses, retired);
            context.Add(ExternalIdentifier.ForPerson(moses.Id, "KMSA_LICENCE", "KMSA-2026-0417"));
            await context.SaveChangesAsync(Ct);
            (nicknamed, identified, archived) = (winnie.Id, moses.Id, retired.Id);
        }

        await ChangeStatusAsync(App.Services, kmsa.TenantId, identified, PersonTransition.Deactivate, Ct);

        var byAlias = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=bukeee"), Ct);
        var byIdentifier = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=KMSA-2026-0417"), Ct);
        var byName = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=bukenya"), Ct);

        byAlias.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("id").GetGuid()).ShouldBe([nicknamed]);
        var found = byIdentifier.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("person");
        found.GetProperty("id").GetGuid().ShouldBe(identified);
        found.GetProperty("status").GetString().ShouldBe("INACTIVE");
        // Ronald Bukenya matches by name, but his athlete profile is archived.
        byName.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("id").GetGuid())
            .ShouldNotContain(archived);

        static Person NewPlayer(PersonBiodata biodata)
        {
            var person = NewPerson(biodata);
            person.AddAthleteProfile(TestballFull, new AthleteProfileDetails("TB_STRIKER", [], null, null), SystemActor.Instance, Now)
                .IsSuccess.ShouldBeTrue();
            return person;
        }
    }

    // Review #155 R1 and Q1 (owner): a candidate shows the profile's status, a current add needs it ACTIVE; with past=true
    // (a past membership only needs the person to exist, D3) people without the profile and archived people are found too.
    [Fact]
    public async Task A_candidate_shows_the_profiles_status_and_past_finds_people_without_one_and_archived_people()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var retired = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Sarah", "Bukenya"));
        await using (var scope = ScopeFor(App.Services, kmsa.TenantId, out var context))
        {
            var person = await context.Set<Person>().Include(p => p.AthleteProfiles).SingleAsync(p => p.Id == retired.Id, Ct);
            person.ChangeAthleteProfileStatus(person.AthleteProfiles.Single().Id, ProfileStatus.Retired, "Stopped playing", SystemActor.Instance, Now)
                .IsSuccess.ShouldBeTrue();
            await context.SaveChangesAsync(Ct);
        }

        await SavePersonAsync(App.Services, kmsa.TenantId, new PersonBiodata("Sarah", "Okello"), Ct);
        var archived = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Sarah", "Obua"));
        await ChangeStatusAsync(App.Services, kmsa.TenantId, archived.Id, PersonTransition.Archive, Ct);

        static IEnumerable<(string?, string?, string?)> Rows(JsonElement list) => list.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("person"))
            .Select(p => (p.GetProperty("displayName").GetString(), p.GetProperty("status").GetString(), p.GetProperty("profileStatus").GetString()));

        var current = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=sarah"), Ct);
        var past = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=sarah&past=true"), Ct);
        var notPast = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=sarah&past=false"), Ct);
        var pastStaff = await kmsa.Client.ReadJsonAsync(StaffCandidatesPath(kestrels.Id, "?q=sarah&past=true"), Ct);

        Rows(current).ShouldBe([("Sarah Bukenya", "ACTIVE", "RETIRED")]);
        Rows(notPast).ShouldBe(Rows(current));
        Rows(past).ShouldBe(
        [
            ("Sarah Bukenya", "ACTIVE", "RETIRED"), ("Sarah Obua", "ARCHIVED", "ACTIVE"), ("Sarah Okello", "ACTIVE", null),
        ]);
        // A retired profile still names its position; without a profile there is none.
        past.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("person").GetProperty("primaryPosition").GetString())
            .ShouldBe(["TB_STRIKER", "TB_STRIKER", null]);
        Rows(pastStaff).ShouldBe(
        [
            ("Sarah Bukenya", "ACTIVE", null), ("Sarah Obua", "ARCHIVED", null), ("Sarah Okello", "ACTIVE", null),
        ]);
    }

    [Fact]
    public async Task A_role_outside_the_teams_variant_is_unknown()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");

        using var response = await kmsa.Client.GetAsync(StaffCandidatesPath(kestrels.Id, "?q=char&role=TH_COACH"), Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "STAFF_ASSIGNMENT_ROLE_UNKNOWN");
    }

    [Theory]
    [InlineData("player", "")]
    [InlineData("player", "?q=")]
    [InlineData("player", "?q=%20%20")]
    [InlineData("player", "?q=Peter%00")]
    [InlineData("staff", "")]
    [InlineData("staff", "?q=char&role=")]
    [InlineData("player", "?q=peter&past=yes")]
    [InlineData("staff", "?q=peter&past=TRUE")]
    public async Task A_missing_or_bad_query_is_invalid(string search, string query)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var path = search == "player" ? PlayerCandidatesPath(kestrels.Id, query) : StaffCandidatesPath(kestrels.Id, query);

        using var response = await kmsa.Client.GetAsync(path, Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
    }

    [Fact]
    public async Task Text_longer_than_a_hundred_characters_is_invalid()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");

        using var player = await kmsa.Client.GetAsync(PlayerCandidatesPath(kestrels.Id, "?q=" + new string('a', 101)), Ct);
        using var staff = await kmsa.Client.GetAsync(StaffCandidatesPath(kestrels.Id, "?q=" + new string('a', 101)), Ct);
        using var longest = await kmsa.Client.GetAsync(PlayerCandidatesPath(kestrels.Id, "?q=" + new string('a', 100)), Ct);

        await player.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
        await staff.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
        longest.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_unknown_or_another_tenants_team_is_not_found_and_another_tenants_people_are_not_candidates()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var elsscTeam = await SaveTeamAsync(App.Services, elssc.TenantId, "Kisaasi College FC");
        await SavePlayerAsync(App.Services, elssc.TenantId, _peterOchiengSenior);
        await SaveStaffAsync(App.Services, elssc.TenantId, _peterOchiengSenior, (TestballFull, "TB_COACH"));

        using var unknownPlayers = await kmsa.Client.GetAsync(PlayerCandidatesPath(Guid.CreateVersion7(), "?q=peter"), Ct);
        using var otherPlayers = await kmsa.Client.GetAsync(PlayerCandidatesPath(elsscTeam.Id, "?q=peter"), Ct);
        using var unknownStaff = await kmsa.Client.GetAsync(StaffCandidatesPath(Guid.CreateVersion7(), "?q=peter"), Ct);
        using var otherStaff = await kmsa.Client.GetAsync(StaffCandidatesPath(elsscTeam.Id, "?q=peter"), Ct);
        var players = await kmsa.Client.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=peter"), Ct);
        var staff = await kmsa.Client.ReadJsonAsync(StaffCandidatesPath(kestrels.Id, "?q=peter"), Ct);

        await unknownPlayers.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND");
        await otherPlayers.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND");
        await unknownStaff.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_TEAM_NOT_FOUND");
        await otherStaff.ShouldBeProblemAsync(HttpStatusCode.NotFound, "STAFF_ASSIGNMENT_TEAM_NOT_FOUND");
        players.GetProperty("items").GetArrayLength().ShouldBe(0);
        staff.GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_team_manager_searches_for_their_own_team_only()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        await SavePlayerAsync(App.Services, kmsa.TenantId, _peterOchiengSenior);
        using var joan = await kmsa.TeamManagerAsync(App.Services, "joan.nansubuga@kmsa.example", kestrels.Id);

        var own = await joan.ReadJsonAsync(PlayerCandidatesPath(kestrels.Id, "?q=peter"), Ct);
        using var ownStaff = await joan.GetAsync(StaffCandidatesPath(kestrels.Id, "?q=peter"), Ct);
        using var other = await joan.GetAsync(PlayerCandidatesPath(swifts.Id, "?q=peter"), Ct);
        using var otherStaff = await joan.GetAsync(StaffCandidatesPath(swifts.Id, "?q=peter"), Ct);

        own.GetProperty("items").GetArrayLength().ShouldBe(1);
        ownStaff.StatusCode.ShouldBe(HttpStatusCode.OK);
        await other.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await otherStaff.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }
}
