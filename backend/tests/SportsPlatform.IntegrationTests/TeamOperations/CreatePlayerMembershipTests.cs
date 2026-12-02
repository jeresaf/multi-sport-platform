using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// Adding a player to a team (S08-T1a; D2–D8, D12, D22): the membership and its history, who and which team can join,
/// the dates, positions, the concurrency rule with loans and past memberships, the move with <c>endCurrent</c> and its
/// audit entry, shirt numbers under <c>REFUSE</c>, and two creates at once. The test clock starts on 2026-10-17 (Kampala).
/// </summary>
public sealed class CreatePlayerMembershipTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly DateOnly _today = MembershipTenant.Today;

    [Fact]
    public async Task A_membership_is_created_from_today_and_read_back_with_its_history()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        using var response = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(swifts.Id), new { personId = john.Id, position = "TB_STRIKER", shirtNumber = "9" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var membership = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = membership.GetProperty("id").GetGuid();
        response.Headers.Location!.ToString().ShouldBe(MembershipPath(swifts.Id, id));
        response.Headers.ETag!.Tag.ShouldBe($"\"{membership.GetProperty("version").GetUInt32()}\"");
        membership.EnumerateObject().Select(property => property.Name).ShouldBe(
        [
            "id", "teamId", "person", "variant", "startDate", "endDate", "status", "endReason", "endNote", "position", "shirtNumber",
            "isLoan", "source", "statusHistory", "version",
        ]);
        membership.GetProperty("teamId").GetGuid().ShouldBe(swifts.Id);
        var person = membership.GetProperty("person");
        (person.GetProperty("id").GetGuid(), person.GetProperty("displayName").GetString(), person.GetProperty("status").GetString(),
                person.GetProperty("ageStatus").GetString())
            .ShouldBe((john.Id, "John Ssekandi", "ACTIVE", "ADULT"));
        (membership.GetProperty("variant").GetString(), membership.GetProperty("startDate").GetString(),
                membership.GetProperty("status").GetString(), membership.GetProperty("source").GetString())
            .ShouldBe((TestballFull, "2026-10-17", "ACTIVE", "MANUAL"));
        (membership.GetProperty("position").GetString(), membership.GetProperty("shirtNumber").GetString(),
                membership.GetProperty("isLoan").GetBoolean())
            .ShouldBe(("TB_STRIKER", "9", false));
        membership.GetProperty("endDate").ValueKind.ShouldBe(JsonValueKind.Null);
        var history = membership.GetProperty("statusHistory").EnumerateArray().ShouldHaveSingleItem();
        (history.GetProperty("fromStatus").ValueKind, history.GetProperty("toStatus").GetString()).ShouldBe((JsonValueKind.Null, "ACTIVE"));

        var read = await kmsa.Client.ReadJsonAsync(MembershipPath(swifts.Id, id), Ct);
        read.GetProperty("version").GetUInt32().ShouldBe(membership.GetProperty("version").GetUInt32());

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).ShouldHaveSingleItem();
        (entry.ActionCode, entry.EntityType, entry.EntityId, entry.Outcome)
            .ShouldBe(("player_membership.create", "PlayerMembership", id, AuditOutcome.Success));
    }

    [Fact]
    public async Task A_membership_may_start_in_the_past_but_not_after_today()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        using var future = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(swifts.Id), new { personId = john.Id, startDate = _today.AddDays(1) }, Ct);
        var late = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = new DateOnly(2026, 2, 1) });

        Fields(await future.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_START_IN_FUTURE"))
            .ShouldBe([("startDate", "PLAYER_MEMBERSHIP_START_IN_FUTURE")]);
        late.GetProperty("startDate").GetString().ShouldBe("2026-02-01");
    }

    [Fact]
    public async Task Who_and_which_team_can_join_is_checked()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var disbanded = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bunga Breakers FC", status: TeamStatus.Disbanded);
        var hoopers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC", variant: Testhoop);
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        await ChangeStatusAsync(App.Services, kmsa.TenantId, denis.Id, PersonTransition.Deactivate, Ct);
        var ivan = await SavePersonAsync(App.Services, kmsa.TenantId, IvanMukasa, Ct);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Registrar);
        var otherTenantsTeam = await SaveTeamAsync(App.Services, elssc.TenantId, "Kisaasi College FC");

        async Task<JsonElement> RefusedAsync(Guid teamId, Guid personId, HttpStatusCode status, string code)
        {
            using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(teamId), new { personId }, Ct);
            return await response.ShouldBeProblemAsync(status, code);
        }

        await RefusedAsync(Guid.CreateVersion7(), john.Id, HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND");
        await RefusedAsync(otherTenantsTeam.Id, john.Id, HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND");
        await RefusedAsync(disbanded.Id, john.Id, HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_TEAM_UNAVAILABLE");
        Fields(await RefusedAsync(swifts.Id, denis.Id, HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_PERSON_UNAVAILABLE"))
            .ShouldBe([("personId", "PLAYER_MEMBERSHIP_PERSON_UNAVAILABLE")]);
        await RefusedAsync(swifts.Id, Guid.CreateVersion7(), HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_PERSON_UNAVAILABLE");
        Fields(await RefusedAsync(swifts.Id, ivan.Id, HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED"))
            .ShouldBe([("personId", "PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED")]);

        // A profile in another variant isn't one for this team's.
        await RefusedAsync(hoopers.Id, john.Id, HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED");
        (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).ShouldBeEmpty();
    }

    // Review #148 R2: only an ACTIVE athlete profile for the team's variant makes a player.
    [Theory]
    [InlineData(ProfileStatus.Inactive)]
    [InlineData(ProfileStatus.Retired)]
    public async Task An_athlete_profile_that_isnt_active_is_refused(ProfileStatus status)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = NewPerson(JohnSsekandi);
        john.AddAthleteProfile(TestballFull, new AthleteProfileDetails("TB_STRIKER", [], null, null), SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        john.ChangeAthleteProfileStatus(john.AthleteProfiles.Single().Id, status, "Injured for the season", SystemActor.Instance, Now)
            .IsSuccess.ShouldBeTrue();
        await using (var scope = ScopeFor(App.Services, kmsa.TenantId, out var context))
        {
            context.Add(john);
            await context.SaveChangesAsync(Ct);
        }

        using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = john.Id }, Ct);

        Fields(await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED"))
            .ShouldBe([("personId", "PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED")]);
    }

    // Review #148 R1: whether a membership is past follows from endDate; the body can't say it.
    [Fact]
    public async Task A_member_the_body_doesnt_define_is_refused()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = john.Id, isPast = true }, Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");
        (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_position_must_be_one_of_the_teams_variant()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        using var response = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(swifts.Id), new { personId = john.Id, position = "TH_GUARD" }, Ct);

        Fields(await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_POSITION_UNKNOWN"))
            .ShouldBe([("position", "PLAYER_MEMBERSHIP_POSITION_UNKNOWN")]);
    }

    [Fact]
    public async Task A_second_open_membership_in_one_team_is_refused()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id });

        using var again = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = john.Id, isLoan = true }, Ct);

        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_EXISTS");
    }

    [Fact]
    public async Task A_second_open_membership_in_the_variant_is_a_conflict_naming_the_current_one()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var hoopers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC", variant: Testhoop);
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"), TestballFull, Testhoop);
        var current = await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2025-01-10" });

        using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(kestrels.Id), new { personId = peter.Id }, Ct);
        var otherSport = await AddPlayerAsync(kmsa.Client, hoopers.Id, new { personId = peter.Id });

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        var named = problem.GetProperty("current");
        named.GetProperty("id").GetGuid().ShouldBe(current.GetProperty("id").GetGuid());
        var team = named.GetProperty("team");
        (team.GetProperty("id").GetGuid(), team.GetProperty("name").GetString(), team.GetProperty("slug").GetString(),
                team.GetProperty("genderCategory").GetString(), team.GetProperty("ageGroup").GetString(), team.GetProperty("level").GetString())
            .ShouldBe((comets.Id, "Bukoto Comets FC", comets.Slug, "MEN", "SENIOR", "FIRST"));
        (named.GetProperty("startDate").GetString(), named.GetProperty("endDate").ValueKind, named.GetProperty("isLoan").GetBoolean())
            .ShouldBe(("2025-01-10", JsonValueKind.Null, false));
        otherSport.GetProperty("variant").GetString().ShouldBe(Testhoop);
    }

    [Fact]
    public async Task A_move_ends_the_current_membership_the_day_before_and_keeps_both_histories()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"));
        var currentId = (await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2025-01-10" }))
            .GetProperty("id").GetGuid();
        App.Clock.Advance(TimeSpan.FromMinutes(5));

        var moved = await AddPlayerAsync(kmsa.Client, kestrels.Id, new
        {
            personId = peter.Id,
            shirtNumber = "15",
            endCurrent = new { membershipId = currentId, endReason = "TRANSFERRED_OUT" },
        });

        var ended = await kmsa.Client.ReadJsonAsync(MembershipPath(comets.Id, currentId), Ct);
        (ended.GetProperty("status").GetString(), ended.GetProperty("endDate").GetString(), ended.GetProperty("endReason").GetString())
            .ShouldBe(("ENDED", "2026-10-16", "TRANSFERRED_OUT"));
        ended.GetProperty("statusHistory").EnumerateArray().Select(c => c.GetProperty("toStatus").GetString()).ShouldBe(["ENDED", "ACTIVE"]);
        (moved.GetProperty("status").GetString(), moved.GetProperty("startDate").GetString()).ShouldBe(("ACTIVE", "2026-10-17"));
        moved.GetProperty("statusHistory").GetArrayLength().ShouldBe(1);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = await AuditTestData.EntriesAsync(App.Services, Ct);
        var move = entries.Single(entry => entry.EntityId == moved.GetProperty("id").GetGuid());
        var metadata = JsonDocument.Parse(move.Metadata!).RootElement;
        (metadata.GetProperty("endedMembershipId").GetGuid(), metadata.GetProperty("endReason").GetString())
            .ShouldBe((currentId, "TRANSFERRED_OUT"));
        entries.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_move_needs_a_start_after_the_current_ones_and_endCurrent_must_name_the_membership_in_the_way()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"));
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var currentId = (await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2025-01-10" }))
            .GetProperty("id").GetGuid();

        async Task<JsonElement> RefusedAsync(object body, HttpStatusCode status, string code)
        {
            using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(kestrels.Id), body, Ct);
            return await response.ShouldBeProblemAsync(status, code);
        }

        var sameDay = await RefusedAsync(
            new { personId = peter.Id, startDate = "2025-01-10", endCurrent = new { membershipId = currentId, endReason = "RELEASED" } },
            HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_DATES_INVALID");
        var wrongId = await RefusedAsync(
            new { personId = peter.Id, endCurrent = new { membershipId = Guid.CreateVersion7(), endReason = "RELEASED" } },
            HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        var nothingInTheWay = await RefusedAsync(
            new { personId = john.Id, endCurrent = new { membershipId = currentId, endReason = "RELEASED" } },
            HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_END_CURRENT_INVALID");

        Fields(sameDay).ShouldBe([("startDate", "PLAYER_MEMBERSHIP_DATES_INVALID")]);
        wrongId.GetProperty("current").GetProperty("id").GetGuid().ShouldBe(currentId);
        Fields(nothingInTheWay).ShouldBe([("endCurrent.membershipId", "PLAYER_MEMBERSHIP_END_CURRENT_INVALID")]);
        (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).ShouldHaveSingleItem().IsOpen.ShouldBeTrue();
    }

    // Pre-review #1: with a past membership also in the way, a start before the named one's is a date error, not the
    // same conflict again; a start after both moves. (Naming another open clash needs ANY's data: T1b.)
    [Fact]
    public async Task A_move_with_two_memberships_in_the_way_answers_the_dates_not_the_same_conflict()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var breakers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bunga Breakers FC");
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"));
        var pastId = (await AddPlayerAsync(kmsa.Client, breakers.Id, new
        {
            personId = peter.Id,
            startDate = "2025-01-01",
            endDate = "2026-10-01",
            endReason = "RELEASED",
        })).GetProperty("id").GetGuid();
        var openId = (await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2026-10-05" }))
            .GetProperty("id").GetGuid();

        async Task<JsonElement> RefusedAsync(string startDate, HttpStatusCode status, string code)
        {
            using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(kestrels.Id), new
            {
                personId = peter.Id,
                startDate,
                endCurrent = new { membershipId = openId, endReason = "TRANSFERRED_OUT" },
            }, Ct);
            return await response.ShouldBeProblemAsync(status, code);
        }

        Fields(await RefusedAsync("2026-09-01", HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_DATES_INVALID"))
            .ShouldBe([("startDate", "PLAYER_MEMBERSHIP_DATES_INVALID")]);
        using var overlapsOnlyTheOpenOne = await kmsa.Client.PostAsJsonAsync(MembershipsPath(kestrels.Id), new
        {
            personId = peter.Id,
            startDate = "2026-10-10",
            endCurrent = new { membershipId = openId, endReason = "TRANSFERRED_OUT" },
        }, Ct);
        overlapsOnlyTheOpenOne.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_loan_beside_the_parent_membership_is_accepted_and_a_second_loan_is_a_conflict()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var nomads = await SaveTeamAsync(App.Services, kmsa.TenantId, "Nakawa Nomads FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2024-07-01" });

        var loan = await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = john.Id, isLoan = true });
        using var secondLoan = await kmsa.Client.PostAsJsonAsync(MembershipsPath(nomads.Id), new { personId = john.Id, isLoan = true }, Ct);

        loan.GetProperty("isLoan").GetBoolean().ShouldBeTrue();
        var problem = await secondLoan.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        problem.GetProperty("current").GetProperty("id").GetGuid().ShouldBe(loan.GetProperty("id").GetGuid());
        problem.GetProperty("current").GetProperty("isLoan").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_past_membership_is_stored_ended_and_counts_in_the_concurrency_rule()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var nomads = await SaveTeamAsync(App.Services, kmsa.TenantId, "Nakawa Nomads FC");
        var breakers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bunga Breakers FC");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var ivan = await SavePlayerAsync(App.Services, kmsa.TenantId, IvanMukasa);

        var past = await AddPlayerAsync(kmsa.Client, nomads.Id, new
        {
            personId = ivan.Id,
            startDate = "2024-01-15",
            endDate = "2025-06-30",
            endReason = "RELEASED",
            position = "TB_BACK",
        });
        using var overlapping = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(breakers.Id), new { personId = ivan.Id, startDate = "2025-03-01", endDate = "2025-12-31", endReason = "RELEASED" }, Ct);
        using var current = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(swifts.Id), new { personId = ivan.Id, startDate = "2025-06-30" }, Ct);
        var after = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = ivan.Id, startDate = "2025-07-01" });

        (past.GetProperty("status").GetString(), past.GetProperty("startDate").GetString(), past.GetProperty("endDate").GetString(),
                past.GetProperty("endReason").GetString(), past.GetProperty("position").GetString())
            .ShouldBe(("ENDED", "2024-01-15", "2025-06-30", "RELEASED", "TB_BACK"));
        var history = past.GetProperty("statusHistory").EnumerateArray().ShouldHaveSingleItem();
        (history.GetProperty("fromStatus").ValueKind, history.GetProperty("toStatus").GetString()).ShouldBe((JsonValueKind.Null, "ENDED"));
        var named = (await overlapping.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT")).GetProperty("current");
        (named.GetProperty("id").GetGuid(), named.GetProperty("endDate").GetString()).ShouldBe((past.GetProperty("id").GetGuid(), "2025-06-30"));
        await current.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        after.GetProperty("status").GetString().ShouldBe("ACTIVE");
    }

    [Fact]
    public async Task A_past_membership_needs_only_that_the_person_exists_and_its_dates_in_order()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var nomads = await SaveTeamAsync(App.Services, kmsa.TenantId, "Nakawa Nomads FC");
        var ivan = await SavePersonAsync(App.Services, kmsa.TenantId, IvanMukasa, Ct);
        await ChangeStatusAsync(App.Services, kmsa.TenantId, ivan.Id, PersonTransition.Archive, Ct);

        async Task<JsonElement> RefusedAsync(object body, string code)
        {
            using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(nomads.Id), body, Ct);
            return await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, code);
        }

        Fields(await RefusedAsync(
                new { personId = ivan.Id, startDate = "2025-01-01", endDate = "2024-12-31", endReason = "RELEASED" },
                "PLAYER_MEMBERSHIP_DATES_INVALID"))
            .ShouldBe([("endDate", "PLAYER_MEMBERSHIP_DATES_INVALID")]);
        await RefusedAsync(new { personId = ivan.Id, startDate = "2025-01-01", endDate = _today.AddDays(1), endReason = "RELEASED" },
            "PLAYER_MEMBERSHIP_DATES_INVALID");
        foreach (var shape in new object[]
        {
            new { personId = ivan.Id, endDate = "2025-12-31" },
            new { personId = ivan.Id, startDate = "2025-01-01", endDate = "2025-12-31", endReason = "OTHER" },
        })
        {
            using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(nomads.Id), shape, Ct);
            await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        }

        var past = await AddPlayerAsync(kmsa.Client, nomads.Id, new
        {
            personId = ivan.Id,
            startDate = "2025-01-01",
            endDate = _today,
            endReason = "OTHER",
            endNote = "Left for studies abroad",
        });
        (past.GetProperty("endReason").GetString(), past.GetProperty("endNote").GetString()).ShouldBe(("OTHER", "Left for studies abroad"));
    }

    // Owner (pre-review #2): history may name a team that has since disbanded or been archived; a current membership may not.
    [Fact]
    public async Task A_past_membership_may_name_a_disbanded_team()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var disbanded = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bunga Breakers FC", status: TeamStatus.Disbanded);
        var archived = await SaveTeamAsync(App.Services, kmsa.TenantId, "Seeta Sparrows FC", status: TeamStatus.Archived);
        var ivan = await SavePlayerAsync(App.Services, kmsa.TenantId, IvanMukasa);

        var past = await AddPlayerAsync(kmsa.Client, disbanded.Id, new
        {
            personId = ivan.Id,
            startDate = "2024-01-01",
            endDate = "2024-12-31",
            endReason = "RELEASED",
        });
        await AddPlayerAsync(kmsa.Client, archived.Id, new
        {
            personId = ivan.Id,
            startDate = "2023-01-01",
            endDate = "2023-12-31",
            endReason = "RELEASED",
        });
        using var current = await kmsa.Client.PostAsJsonAsync(MembershipsPath(disbanded.Id), new { personId = ivan.Id }, Ct);

        past.GetProperty("status").GetString().ShouldBe("ENDED");
        await current.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_TEAM_UNAVAILABLE");
    }

    [Fact]
    public async Task A_shirt_number_another_open_member_wears_is_refused_naming_them()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"));
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var ivan = await SavePlayerAsync(App.Services, kmsa.TenantId, IvanMukasa);
        var nine = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9" });
        await AddPlayerAsync(kmsa.Client, swifts.Id, new
        {
            personId = ivan.Id,
            startDate = "2024-01-01",
            endDate = "2024-12-31",
            endReason = "RELEASED",
            shirtNumber = "7",
        });

        using var taken = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = peter.Id, shirtNumber = "9" }, Ct);
        var zeroNine = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = peter.Id, shirtNumber = "09" });
        var otherTeam = await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = denis.Id, shirtNumber = "9" });
        using var pastsNumber = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(swifts.Id), new { personId = ivan.Id, shirtNumber = "7" }, Ct);

        var problem = await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN");
        Fields(problem).ShouldBe([("shirtNumber", "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN")]);
        (problem.GetProperty("heldBy").GetProperty("membershipId").GetGuid(), problem.GetProperty("heldBy").GetProperty("displayName").GetString())
            .ShouldBe((nine.GetProperty("id").GetGuid(), "John Ssekandi"));
        zeroNine.GetProperty("shirtNumber").GetString().ShouldBe("09");
        otherTeam.GetProperty("shirtNumber").GetString().ShouldBe("9");
        pastsNumber.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("1a")]
    [InlineData("1000")]
    [InlineData("")]
    [InlineData(" 9")]
    public async Task A_shirt_number_is_one_to_three_digits(string number)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = john.Id, shirtNumber = number }, Ct);

        Fields(await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("shirtNumber", "VALIDATION_INVALID_REQUEST")]);
    }

    // D22: both check after the lock, so the second sees the first's membership.
    [Fact]
    public async Task Two_creates_for_one_person_at_once_queue_on_the_lock_and_only_one_passes()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        await BothUnderTheLockAsync(
            kmsa,
            (MembershipsPath(swifts.Id), new { personId = john.Id }),
            (MembershipsPath(harriers.Id), new { personId = john.Id }),
            "PLAYER_MEMBERSHIP_CONFLICT");
    }

    // D7: shirt numbers are checked under the same lock.
    [Fact]
    public async Task Two_creates_for_one_number_at_once_queue_on_the_lock_and_only_one_passes()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);

        await BothUnderTheLockAsync(
            kmsa,
            (MembershipsPath(swifts.Id), new { personId = john.Id, shirtNumber = "9" }),
            (MembershipsPath(swifts.Id), new { personId = denis.Id, shirtNumber = "9" }),
            "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN");
    }

    // Holds teamops.memberships:<tenant> until both requests wait on it, then lets them run: one 201, one 409 with refusedCode.
    private async Task BothUnderTheLockAsync(
        MembershipTenant tenant, (string Path, object Body) first, (string Path, object Body) second, string refusedCode)
    {
        HttpResponseMessage[] responses;
        await using (var scope = App.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId);
            var holding = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
            await using var held = await holding.Database.BeginTransactionAsync(Ct);
            var key = $"teamops.memberships:{tenant.TenantId}";
            await holding.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", Ct);

            var creates = new[]
            {
                tenant.Client.PostAsJsonAsync(first.Path, first.Body, Ct),
                tenant.Client.PostAsJsonAsync(second.Path, second.Body, Ct),
            };

            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (await WaitingOnAdvisoryLocksAsync(holding) < 2)
            {
                creates.ShouldAllBe(create => !create.IsCompleted, "A create finished without waiting for the memberships' lock.");
                DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The two creates never both waited on the memberships' lock.");
                await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
            }

            await held.CommitAsync(Ct);
            responses = await Task.WhenAll(creates);
        }

        try
        {
            responses.Select(r => r.StatusCode).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], ignoreOrder: true);
            await responses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, refusedCode);
            (await StoredMembershipsAsync(App.Services, tenant.TenantId)).ShouldHaveSingleItem();
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    private static Task<int> WaitingOnAdvisoryLocksAsync(TeamOperationsDbContext context) =>
        context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())")
            .SingleAsync(TestContext.Current.CancellationToken);

    // D13: the registry's changers add players; the other roles don't.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, true)]
    [InlineData(IdentityRoles.CompetitionManager, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Those_who_change_teams_add_players(string role, bool allowed)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", role);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);

        using var response = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = john.Id }, Ct);

        if (allowed)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        else
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }
}
