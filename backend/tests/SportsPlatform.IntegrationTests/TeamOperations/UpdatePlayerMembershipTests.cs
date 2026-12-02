using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// Correcting a membership (S08-T1b-2; D9, D12, D22): the fields replaced whole, the start checked against today and the
/// rules, a changed position and number checked, what didn't change left alone, the version, an ended membership, the
/// roles and the lock. The test clock starts on 2026-10-17 (Kampala).
/// </summary>
public sealed class UpdatePlayerMembershipTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private static readonly string[] _previousValues = ["previousStartDate", "previousPosition", "previousShirtNumber"];

    [Fact]
    public async Task An_update_replaces_the_start_the_position_and_the_number_and_records_the_changed_fields()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var added = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2026-02-01", position = "TB_STRIKER", shirtNumber = "9" });
        var id = added.GetProperty("id").GetGuid();

        var corrected = await UpdatePlayerAsync(kmsa.Client, swifts.Id, id, new { startDate = "2026-01-15", position = "TB_WING", shirtNumber = "11" });
        var cleared = await UpdatePlayerAsync(kmsa.Client, swifts.Id, id, new { startDate = "2026-01-15" });

        (corrected.GetProperty("startDate").GetString(), corrected.GetProperty("position").GetString(), corrected.GetProperty("shirtNumber").GetString())
            .ShouldBe(("2026-01-15", "TB_WING", "11"));
        corrected.GetProperty("version").GetUInt32().ShouldNotBe(added.GetProperty("version").GetUInt32());
        corrected.GetProperty("statusHistory").GetArrayLength().ShouldBe(1);
        (cleared.GetProperty("position").ValueKind, cleared.GetProperty("shirtNumber").ValueKind, cleared.GetProperty("isLoan").GetBoolean())
            .ShouldBe((JsonValueKind.Null, JsonValueKind.Null, false));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "player_membership.update" && e.Outcome == AuditOutcome.Success)
            .ToList();
        entries.Select(e => (e.EntityType, e.EntityId)).ShouldBe([("PlayerMembership", id), ("PlayerMembership", id)]);

        // Both entries carry the test clock's time: compared without their order. The values before each correction are
        // kept (review #150 Q1).
        entries.Select(e => Described(JsonDocument.Parse(e.Metadata!).RootElement)).ShouldBe(
            ["startDate,position,shirtNumber | 2026-02-01 TB_STRIKER 9", "position,shirtNumber | 2026-01-15 TB_WING 11"],
            ignoreOrder: true);

        static string Described(JsonElement metadata) =>
            string.Join(",", metadata.GetProperty("fields").EnumerateArray().Select(f => f.GetString())) + " | " +
            string.Join(" ", _previousValues
                .Select(name => metadata.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : "-"));
    }

    [Fact]
    public async Task A_suspended_membership_is_corrected_and_an_ended_one_isnt()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var suspended = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id })).GetProperty("id").GetGuid();
        using (var suspend = await kmsa.Client.PostAsJsonAsync(MembershipPath(swifts.Id, suspended) + "/suspend", new { reason = "Registration fee unpaid" }, Ct))
        {
            suspend.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var past = (await AddPlayerAsync(kmsa.Client, swifts.Id, new
        {
            personId = denis.Id,
            startDate = "2024-01-01",
            endDate = "2025-01-31",
            endReason = "RELEASED",
        })).GetProperty("id").GetGuid();

        var corrected = await UpdatePlayerAsync(kmsa.Client, swifts.Id, suspended, new { startDate = "2026-10-01", shirtNumber = "4" });
        using var ended = await kmsa.Client.PutAsJsonAsync(MembershipPath(swifts.Id, past), new { startDate = "2024-02-01" }, Ct);
        using var endedInFuture = await kmsa.Client.PutAsJsonAsync(MembershipPath(swifts.Id, past), new { startDate = "2026-10-18" }, Ct);

        (corrected.GetProperty("status").GetString(), corrected.GetProperty("shirtNumber").GetString()).ShouldBe(("SUSPENDED", "4"));
        await ended.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
        await endedInFuture.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
    }

    [Fact]
    public async Task The_start_is_required_from_1900_and_not_after_today_and_the_body_takes_no_loan_flag()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);

        using var missing = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, id), new { position = "TB_WING" }, Ct);
        using var ancient = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, id), new { startDate = "1899-12-31" }, Ct);
        using var future = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, id), new { startDate = "2026-10-18" }, Ct);
        using var loan = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, id), new { startDate = "2026-10-17", isLoan = true }, Ct);
        using var badNumber = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, id), new { startDate = "2026-10-17", shirtNumber = "1000" }, Ct);
        using var reviewedAlone = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, id), new { startDate = "2026-10-17", shirtNumberReviewed = true }, Ct);

        Fields(await missing.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("startDate", "VALIDATION_INVALID_REQUEST")]);
        await ancient.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        Fields(await future.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_START_IN_FUTURE"))
            .ShouldBe([("startDate", "PLAYER_MEMBERSHIP_START_IN_FUTURE")]);
        await loan.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");
        Fields(await badNumber.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("shirtNumber", "VALIDATION_INVALID_REQUEST")]);
        await reviewedAlone.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
    }

    // Q66, D6: an earlier start may not overlap the person's other memberships; the membership itself doesn't count.
    [Fact]
    public async Task An_earlier_start_is_checked_against_the_persons_other_memberships()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"));
        await AddPlayerAsync(kmsa.Client, swifts.Id, new
        {
            personId = peter.Id,
            startDate = "2024-01-01",
            endDate = "2024-12-31",
            endReason = "CONTRACT_EXPIRED",
        });
        var atComets = await AddPlayerAsync(kmsa.Client, comets.Id, new { personId = peter.Id, startDate = "2025-03-01" });
        var moved = await AddPlayerAsync(kmsa.Client, swifts.Id, new
        {
            personId = peter.Id,
            startDate = "2026-10-01",
            endCurrent = new { membershipId = atComets.GetProperty("id").GetGuid(), endReason = "TRANSFERRED_OUT" },
        });
        var id = moved.GetProperty("id").GetGuid();

        using var overComets = await kmsa.Client.PutAsJsonAsync(MembershipPath(swifts.Id, id), new { startDate = "2026-09-30" }, Ct);
        using var overSwifts = await kmsa.Client.PutAsJsonAsync(MembershipPath(swifts.Id, id), new { startDate = "2024-12-31" }, Ct);
        var later = await UpdatePlayerAsync(kmsa.Client, swifts.Id, id, new { startDate = "2026-10-05" });

        var conflict = await overComets.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        (conflict.GetProperty("current").GetProperty("id").GetGuid(), conflict.GetProperty("current").GetProperty("endDate").GetString())
            .ShouldBe((atComets.GetProperty("id").GetGuid(), "2026-09-30"));
        var exists = await overSwifts.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_EXISTS");
        Fields(exists).ShouldBe([("startDate", "PLAYER_MEMBERSHIP_EXISTS")]);
        exists.GetProperty("current").GetProperty("endDate").GetString().ShouldBe("2024-12-31");
        later.GetProperty("startDate").GetString().ShouldBe("2026-10-05");
    }

    // D6 under ANY: only the same-team rule applies to a correction.
    [Fact]
    public async Task Under_ANY_an_earlier_start_may_overlap_another_teams_membership()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await kmsa.UsePolicyAsync(App.Services, "ANY", "REFUSE");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2025-01-01" });
        var id = (await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = john.Id })).GetProperty("id").GetGuid();

        var corrected = await UpdatePlayerAsync(kmsa.Client, harriers.Id, id, new { startDate = "2024-06-01" });

        corrected.GetProperty("startDate").GetString().ShouldBe("2024-06-01");
    }

    // D8, D7: a changed position and number are checked; unchanged ones aren't, so a number shared under WARN stays.
    [Fact]
    public async Task A_changed_position_or_number_is_checked_and_an_unchanged_one_is_kept()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await kmsa.UsePolicyAsync(App.Services, "ONE_PER_VARIANT", "WARN");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var holder = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9" });
        var sharing = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id, shirtNumber = "9", shirtNumberReviewed = true });
        var id = sharing.GetProperty("id").GetGuid();
        var johnsId = holder.GetProperty("id").GetGuid();
        await UpdatePlayerAsync(kmsa.Client, swifts.Id, johnsId, new { startDate = "2026-10-17", shirtNumber = "10" });

        var kept = await UpdatePlayerAsync(kmsa.Client, swifts.Id, id, new { startDate = "2026-10-17", shirtNumber = "9", position = "TB_BACK" });
        using var unknown = await kmsa.Client.PutAsJsonAsync(MembershipPath(swifts.Id, id), new { startDate = "2026-10-17", position = "TH_GUARD" }, Ct);
        using var taken = await kmsa.Client.PutAsJsonAsync(MembershipPath(swifts.Id, id), new { startDate = "2026-10-17", shirtNumber = "10" }, Ct);
        var reviewed = await UpdatePlayerAsync(kmsa.Client, swifts.Id, id, new { startDate = "2026-10-17", shirtNumber = "10", shirtNumberReviewed = true });

        (kept.GetProperty("shirtNumber").GetString(), kept.GetProperty("position").GetString()).ShouldBe(("9", "TB_BACK"));
        Fields(await unknown.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_POSITION_UNKNOWN"))
            .ShouldBe([("position", "PLAYER_MEMBERSHIP_POSITION_UNKNOWN")]);
        var problem = await taken.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED");
        problem.GetProperty("heldBy").GetProperty("membershipId").GetGuid().ShouldBe(johnsId);
        reviewed.GetProperty("shirtNumber").GetString().ShouldBe("10");
    }

    // Owner (plan): only what changed is checked again (review #150 R1). A number shared under WARN and a start allowed under
    // ANY stay through a correction of something else after the rules turn stricter.
    [Fact]
    public async Task Under_stricter_rules_an_unchanged_shared_number_and_an_unchanged_start_are_not_checked_again()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await kmsa.UsePolicyAsync(App.Services, "ANY", "WARN");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9", startDate = "2026-01-10" });
        var sharing = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id, shirtNumber = "9", shirtNumberReviewed = true }))
            .GetProperty("id").GetGuid();
        var second = (await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = john.Id, startDate = "2026-03-01" })).GetProperty("id").GetGuid();
        await kmsa.UsePolicyAsync(App.Services, "ONE_PER_VARIANT", "REFUSE");

        var position = await UpdatePlayerAsync(kmsa.Client, swifts.Id, sharing, new { startDate = "2026-10-17", shirtNumber = "9", position = "TB_BACK" });
        var number = await UpdatePlayerAsync(kmsa.Client, harriers.Id, second, new { startDate = "2026-03-01", shirtNumber = "14" });
        using var earlier = await kmsa.Client.PutAsJsonAsync(MembershipPath(harriers.Id, second), new { startDate = "2026-02-01", shirtNumber = "14" }, Ct);

        (position.GetProperty("shirtNumber").GetString(), position.GetProperty("position").GetString()).ShouldBe(("9", "TB_BACK"));
        (number.GetProperty("startDate").GetString(), number.GetProperty("shirtNumber").GetString()).ShouldBe(("2026-03-01", "14"));
        await earlier.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
    }

    [Fact]
    public async Task Under_REFUSE_a_taken_number_is_refused_with_its_holder()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9" });
        var id = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id, shirtNumber = "4" })).GetProperty("id").GetGuid();

        using var taken = await kmsa.Client.PutAsJsonAsync(
            MembershipPath(swifts.Id, id), new { startDate = "2026-10-17", shirtNumber = "9", shirtNumberReviewed = true }, Ct);

        var problem = await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN");
        Fields(problem).ShouldBe([("shirtNumber", "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN")]);
        problem.GetProperty("heldBy").GetProperty("displayName").GetString().ShouldBe("John Ssekandi");
    }

    // D5: a team's status never changes its memberships, so a disbanded team's member is still corrected.
    [Fact]
    public async Task A_disbanded_teams_member_is_still_corrected()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        await MoveTeamAsync(kmsa.Client, team, "DISBANDED", "The club withdrew from the league");

        var corrected = await UpdatePlayerAsync(kmsa.Client, team, id, new { startDate = "2026-10-10", shirtNumber = "7" });

        corrected.GetProperty("shirtNumber").GetString().ShouldBe("7");
    }

    [Fact]
    public async Task The_version_guards_the_change_and_another_teams_route_finds_nothing()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var version = (await kmsa.Client.GetFromJsonAsync<JsonElement>(MembershipPath(team, id), Ct)).GetProperty("version").GetUInt32();
        await UpdatePlayerAsync(kmsa.Client, team, id, new { startDate = "2026-10-17", shirtNumber = "5", version });

        using var stale = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, id), new { startDate = "2026-10-17", version }, Ct);
        using var request = new HttpRequestMessage(HttpMethod.Put, MembershipPath(team, id))
        {
            Content = JsonContent.Create(new { startDate = "2026-10-17" }),
        };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        using var staleIfMatch = await kmsa.Client.SendAsync(request, Ct);
        using var elsewhere = await kmsa.Client.PutAsJsonAsync(MembershipPath(harriers.Id, id), new { startDate = "2026-10-17" }, Ct);
        using var unknown = await kmsa.Client.PutAsJsonAsync(MembershipPath(team, Guid.CreateVersion7()), new { startDate = "2026-10-17" }, Ct);
        using var elsewhereInFuture = await kmsa.Client.PutAsJsonAsync(MembershipPath(harriers.Id, id), new { startDate = "2026-10-18" }, Ct);

        await stale.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT");
        await staleIfMatch.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT");
        await elsewhere.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_NOT_FOUND");
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_NOT_FOUND");
        await elsewhereInFuture.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_NOT_FOUND");
        (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).Single().ShirtNumber.ShouldBe("5");
    }

    // D22: an update checks the numbers under the create's lock, so two requests for one number queue.
    [Fact]
    public async Task An_update_and_a_create_for_one_number_at_once_queue_on_the_lock_and_only_one_passes()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var id = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "4" })).GetProperty("id").GetGuid();

        var responses = await AllUnderTheLockAsync(
            App.Services,
            kmsa.TenantId,
            () => kmsa.Client.PutAsJsonAsync(MembershipPath(swifts.Id, id), new { startDate = "2026-10-17", shirtNumber = "9" }, Ct),
            () => kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = denis.Id, shirtNumber = "9" }, Ct));
        try
        {
            responses.Count(r => r.IsSuccessStatusCode).ShouldBe(1);
            await responses.Single(r => !r.IsSuccessStatusCode).ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN");
            (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).Count(m => m.ShirtNumber == "9").ShouldBe(1);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    // D13: the registry's changers correct memberships; the other roles don't.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, true)]
    [InlineData(IdentityRoles.CompetitionManager, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Those_who_change_teams_correct_memberships(string role, bool allowed)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        using var client = await kmsa.MemberAsync(App.Services, role, "other");

        using var response = await client.PutAsJsonAsync(MembershipPath(team, id), new { startDate = "2026-10-17", shirtNumber = "3" }, Ct);

        if (allowed)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    private async Task<(Guid TeamId, Guid MembershipId)> MemberAsync(MembershipTenant tenant)
    {
        var swifts = await SaveTeamAsync(App.Services, tenant.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, tenant.TenantId, JohnSsekandi);
        var membership = await AddPlayerAsync(tenant.Client, swifts.Id, new { personId = john.Id });
        return (swifts.Id, membership.GetProperty("id").GetGuid());
    }
}
