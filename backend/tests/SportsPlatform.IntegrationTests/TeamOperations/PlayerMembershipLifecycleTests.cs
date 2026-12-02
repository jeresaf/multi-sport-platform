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
/// A membership's lifecycle (S08-T1b; D5, D12, Q66, Q67): suspend and reinstate, end with its reasons and dates, the
/// version, another team's route, one person's memberships in one team never sharing a day, and a loan made permanent.
/// The test clock starts on 2026-10-17 (Kampala).
/// </summary>
public sealed class PlayerMembershipLifecycleTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task A_suspended_member_keeps_the_place_and_the_number_until_reinstated_with_both_moves_in_the_history()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var kestrels = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kisaasi Kestrels FC");
        var comets = await SaveTeamAsync(App.Services, kmsa.TenantId, "Bukoto Comets FC");
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng"));
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var membership = await AddPlayerAsync(kmsa.Client, kestrels.Id, new { personId = peter.Id, shirtNumber = "9" });
        var id = membership.GetProperty("id").GetGuid();

        var suspended = await ChangeAsync(kmsa.Client, kestrels.Id, id, "suspend", new { reason = "Registration fee unpaid" });
        using var number = await kmsa.Client.PostAsJsonAsync(MembershipsPath(kestrels.Id), new { personId = john.Id, shirtNumber = "9" }, Ct);
        using var elsewhere = await kmsa.Client.PostAsJsonAsync(MembershipsPath(comets.Id), new { personId = peter.Id }, Ct);
        using var again = await kmsa.Client.PostAsJsonAsync(MembershipPath(kestrels.Id, id) + "/suspend", new { reason = "Again" }, Ct);
        var reinstated = await ChangeAsync(kmsa.Client, kestrels.Id, id, "reinstate", new { reason = "Fee paid" });

        (suspended.GetProperty("status").GetString(), suspended.GetProperty("endDate").ValueKind).ShouldBe(("SUSPENDED", JsonValueKind.Null));
        await number.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN");
        await elsewhere.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
        reinstated.GetProperty("status").GetString().ShouldBe("ACTIVE");
        reinstated.GetProperty("statusHistory").EnumerateArray()
            .Select(c => (c.GetProperty("fromStatus").GetString(), c.GetProperty("toStatus").GetString(), c.GetProperty("reason").GetString()))
            .ShouldBe([("SUSPENDED", "ACTIVE", "Fee paid"), ("ACTIVE", "SUSPENDED", "Registration fee unpaid"), (null, "ACTIVE", null)]);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.EntityId == id && e.Outcome == AuditOutcome.Success).ToList();
        entries.Select(e => (e.ActionCode, e.Reason)).ShouldBe(
            [("player_membership.create", null), ("player_membership.suspend", "Registration fee unpaid"), ("player_membership.reinstate", "Fee paid")],
            ignoreOrder: true);
    }

    [Fact]
    public async Task A_suspension_needs_a_reason_and_a_reinstatement_reason_when_sent_is_not_blank()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        var tooLong = new string('x', 501);

        using var missing = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/suspend", new { }, Ct);
        using var blank = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/suspend", new { reason = "  " }, Ct);
        using var longSuspend = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/suspend", new { reason = tooLong }, Ct);
        await ChangeAsync(kmsa.Client, team, id, "suspend", new { reason = "Registration fee unpaid" });
        using var blankReinstate = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/reinstate", new { reason = "  " }, Ct);
        using var longReinstate = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/reinstate", new { reason = tooLong }, Ct);

        await missing.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        await blank.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        await longSuspend.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        await blankReinstate.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        await longReinstate.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
    }

    [Fact]
    public async Task Ending_defaults_to_today_frees_the_number_and_puts_the_reason_and_note_in_the_audit_entry()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var id = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2025-01-10", shirtNumber = "9" }))
            .GetProperty("id").GetGuid();

        var ended = await ChangeAsync(kmsa.Client, swifts.Id, id, "end", new { endReason = "OTHER", note = "Club withdrew the registration" });
        var heir = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id, shirtNumber = "9" });
        using var again = await kmsa.Client.PostAsJsonAsync(MembershipPath(swifts.Id, id) + "/end", new { endReason = "RELEASED" }, Ct);
        using var againLater = await kmsa.Client.PostAsJsonAsync(
            MembershipPath(swifts.Id, id) + "/end", new { endReason = "RELEASED", endDate = "2026-10-18" }, Ct);
        using var reinstate = await kmsa.Client.PostAsJsonAsync(MembershipPath(swifts.Id, id) + "/reinstate", new { }, Ct);

        (ended.GetProperty("status").GetString(), ended.GetProperty("endDate").GetString(), ended.GetProperty("endReason").GetString(),
                ended.GetProperty("endNote").GetString())
            .ShouldBe(("ENDED", "2026-10-17", "OTHER", "Club withdrew the registration"));
        var row = ended.GetProperty("statusHistory")[0];
        (row.GetProperty("fromStatus").GetString(), row.GetProperty("toStatus").GetString()).ShouldBe(("ACTIVE", "ENDED"));
        heir.GetProperty("shirtNumber").GetString().ShouldBe("9");
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
        await againLater.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
        await reinstate.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "player_membership.end" && e.Outcome == AuditOutcome.Success);
        (entry.EntityType, entry.EntityId, entry.Reason).ShouldBe(("PlayerMembership", id, "Club withdrew the registration"));
        var metadata = JsonDocument.Parse(entry.Metadata!).RootElement;
        (metadata.GetProperty("endReason").GetString(), metadata.GetProperty("endDate").GetString()).ShouldBe(("OTHER", "2026-10-17"));
    }

    [Fact]
    public async Task The_end_date_falls_between_the_start_and_today_and_OTHER_needs_a_note()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa, "2025-01-10");

        using var future = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/end", new { endReason = "RELEASED", endDate = "2026-10-18" }, Ct);
        using var early = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/end", new { endReason = "RELEASED", endDate = "2025-01-09" }, Ct);
        using var noNote = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/end", new { endReason = "OTHER" }, Ct);
        using var noReason = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/end", new { }, Ct);
        var onStart = await ChangeAsync(kmsa.Client, team, id, "end", new { endReason = "CONTRACT_EXPIRED", endDate = "2025-01-10" });

        (await future.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_DATES_INVALID"))
            .GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("endDate");
        (await early.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_DATES_INVALID"))
            .GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("endDate");
        await noNote.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        await noReason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        onStart.GetProperty("endDate").GetString().ShouldBe("2025-01-10");
    }

    [Fact]
    public async Task A_suspended_membership_ends()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        await ChangeAsync(kmsa.Client, team, id, "suspend", new { reason = "Registration fee unpaid" });

        var ended = await ChangeAsync(kmsa.Client, team, id, "end", new { endReason = "RELEASED" });

        var row = ended.GetProperty("statusHistory")[0];
        (row.GetProperty("fromStatus").GetString(), row.GetProperty("toStatus").GetString()).ShouldBe(("SUSPENDED", "ENDED"));
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_another_teams_route_finds_nothing()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        var other = await SaveTeamAsync(App.Services, kmsa.TenantId, "Nakawa Nomads FC");
        var version = (await kmsa.Client.ReadJsonAsync(MembershipPath(team, id), Ct)).GetProperty("version").GetUInt32();
        await ChangeAsync(kmsa.Client, team, id, "suspend", new { reason = "Registration fee unpaid" });

        using var header = new HttpRequestMessage(HttpMethod.Post, MembershipPath(team, id) + "/reinstate");
        header.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        using var staleHeader = await kmsa.Client.SendAsync(header, Ct);
        using var staleBody = await kmsa.Client.PostAsJsonAsync(MembershipPath(team, id) + "/end", new { endReason = "RELEASED", version }, Ct);
        using var wrongTeam = await kmsa.Client.PostAsJsonAsync(MembershipPath(other.Id, id) + "/reinstate", new { }, Ct);

        await staleHeader.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT");
        await staleBody.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT");
        await wrongTeam.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_NOT_FOUND");
        (await kmsa.Client.ReadJsonAsync(MembershipPath(team, id), Ct)).GetProperty("status").GetString().ShouldBe("SUSPENDED");
    }

    // AR-04: another tenant's membership is not found, under a team of the caller's own tenant.
    [Fact]
    public async Task Another_tenants_membership_is_not_found()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.Registrar);
        var (_, theirs) = await MemberAsync(elssc);
        var ours = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");

        foreach (var (change, body) in new (string, object)[]
                 {
                     ("suspend", new { reason = "Registration fee unpaid" }), ("reinstate", new { }), ("end", new { endReason = "RELEASED" }),
                 })
        {
            using var response = await kmsa.Client.PostAsJsonAsync($"{MembershipPath(ours.Id, theirs)}/{change}", body, Ct);
            await response.ShouldBeProblemAsync(HttpStatusCode.NotFound, "PLAYER_MEMBERSHIP_NOT_FOUND");
        }
    }

    [Fact]
    public async Task Reinstate_takes_no_body()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        await ChangeAsync(kmsa.Client, team, id, "suspend", new { reason = "Registration fee unpaid" });

        using var request = new HttpRequestMessage(HttpMethod.Post, MembershipPath(team, id) + "/reinstate");
        using var response = await kmsa.Client.SendAsync(request, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("ACTIVE");
    }

    // Q66: one person's memberships in one team never share a day, whatever the loan flag; days that don't meet are fine.
    [Fact]
    public async Task Memberships_of_one_person_in_one_team_never_share_a_day()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var open = (await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = denis.Id, startDate = "2025-01-10" }))
            .GetProperty("id").GetGuid();

        using var pastLoan = await kmsa.Client.PostAsJsonAsync(MembershipsPath(harriers.Id), new
        {
            personId = denis.Id,
            startDate = "2025-03-01",
            endDate = "2025-05-31",
            endReason = "LOAN_RETURNED",
            isLoan = true,
        }, Ct);
        using var pastTouching = await kmsa.Client.PostAsJsonAsync(MembershipsPath(harriers.Id), new
        {
            personId = denis.Id,
            startDate = "2024-07-01",
            endDate = "2025-01-10",
            endReason = "RELEASED",
        }, Ct);
        using var currentLoan = await kmsa.Client.PostAsJsonAsync(MembershipsPath(harriers.Id), new { personId = denis.Id, isLoan = true }, Ct);
        var before = await AddPlayerAsync(kmsa.Client, harriers.Id, new
        {
            personId = denis.Id,
            startDate = "2024-07-01",
            endDate = "2025-01-09",
            endReason = "RELEASED",
        });

        foreach (var refused in new[] { pastLoan, pastTouching, currentLoan })
        {
            var current = (await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_EXISTS")).GetProperty("current");
            (current.GetProperty("id").GetGuid(), current.GetProperty("team").GetProperty("id").GetGuid(), current.GetProperty("isLoan").GetBoolean())
                .ShouldBe((open, harriers.Id, false));
        }

        before.GetProperty("status").GetString().ShouldBe("ENDED");
    }

    // Review #149 Q1: a membership ended as ADDED_IN_ERROR stays in the history but counts in no rule and makes no one a
    // member, so the corrected one covers the same days, in the same team or another.
    [Fact]
    public async Task A_membership_added_in_error_is_voided_and_the_corrected_one_covers_the_same_days()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var wrongFlag = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, isLoan = true, shirtNumber = "9" }))
            .GetProperty("id").GetGuid();
        var wrongTeam = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id })).GetProperty("id").GetGuid();

        var voided = await ChangeAsync(kmsa.Client, swifts.Id, wrongFlag, "end", new { endReason = "ADDED_IN_ERROR" });
        await ChangeAsync(kmsa.Client, swifts.Id, wrongTeam, "end", new { endReason = "ADDED_IN_ERROR", note = "Signed for Kansanga Harriers" });
        var corrected = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9" });
        var denisAtHarriers = await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = denis.Id });

        (voided.GetProperty("status").GetString(), voided.GetProperty("endReason").GetString()).ShouldBe(("ENDED", "ADDED_IN_ERROR"));
        (corrected.GetProperty("startDate").GetString(), corrected.GetProperty("isLoan").GetBoolean()).ShouldBe(("2026-10-17", false));
        denisAtHarriers.GetProperty("status").GetString().ShouldBe("ACTIVE");
        var onToday = await kmsa.Client.ReadJsonAsync($"{MembershipsPath(swifts.Id)}?onDate=2026-10-17", Ct);
        onToday.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetGuid())
            .ShouldBe([corrected.GetProperty("id").GetGuid()]);
        var ended = await kmsa.Client.ReadJsonAsync($"{MembershipsPath(swifts.Id)}?status=ENDED", Ct);
        ended.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ShouldBe([wrongFlag, wrongTeam], ignoreOrder: true);
    }

    [Fact]
    public async Task ADDED_IN_ERROR_ends_a_membership_on_its_own_never_a_past_one_or_a_move()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var current = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2025-01-10" })).GetProperty("id").GetGuid();

        using var past = await kmsa.Client.PostAsJsonAsync(MembershipsPath(harriers.Id), new
        {
            personId = john.Id,
            startDate = "2024-01-10",
            endDate = "2024-06-30",
            endReason = "ADDED_IN_ERROR",
        }, Ct);
        using var move = await kmsa.Client.PostAsJsonAsync(MembershipsPath(harriers.Id), new
        {
            personId = john.Id,
            endCurrent = new { membershipId = current, endReason = "ADDED_IN_ERROR" },
        }, Ct);

        (await past.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldBe(["endReason"]);
        (await move.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldBe(["endCurrent.endReason"]);
    }

    // Review #149 R5 (owner): a past membership recorded by mistake is voided as it stands (its last day kept), and the
    // corrected one, refused while it stood (EXISTS naming the ended membership, Q69), then covers the same days.
    [Fact]
    public async Task A_past_membership_recorded_by_mistake_is_voided_and_corrected()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var ivan = await SavePlayerAsync(App.Services, kmsa.TenantId, IvanMukasa);
        var wrong = (await AddPlayerAsync(kmsa.Client, swifts.Id, new
        {
            personId = ivan.Id,
            startDate = "2024-01-01",
            endDate = "2024-06-30",
            endReason = "RELEASED",
        })).GetProperty("id").GetGuid();
        var corrected = new { personId = ivan.Id, startDate = "2024-01-15", endDate = "2024-07-31", endReason = "RELEASED" };

        using var whileItStands = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), corrected, Ct);
        using var released = await kmsa.Client.PostAsJsonAsync(MembershipPath(swifts.Id, wrong) + "/end", new { endReason = "RELEASED" }, Ct);
        using var otherDay = await kmsa.Client.PostAsJsonAsync(
            MembershipPath(swifts.Id, wrong) + "/end", new { endReason = "ADDED_IN_ERROR", endDate = "2024-07-31" }, Ct);
        var voided = await ChangeAsync(kmsa.Client, swifts.Id, wrong, "end", new { endReason = "ADDED_IN_ERROR", note = "Dates entered wrongly" });
        using var again = await kmsa.Client.PostAsJsonAsync(MembershipPath(swifts.Id, wrong) + "/end", new { endReason = "ADDED_IN_ERROR" }, Ct);
        var added = await AddPlayerAsync(kmsa.Client, swifts.Id, corrected);

        var current = (await whileItStands.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_EXISTS")).GetProperty("current");
        (current.GetProperty("id").GetGuid(), current.GetProperty("endDate").GetString()).ShouldBe((wrong, "2024-06-30"));
        await released.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
        (await otherDay.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_DATES_INVALID"))
            .GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("endDate");
        (voided.GetProperty("endReason").GetString(), voided.GetProperty("endDate").GetString(), voided.GetProperty("endNote").GetString())
            .ShouldBe(("ADDED_IN_ERROR", "2024-06-30", "Dates entered wrongly"));
        var row = voided.GetProperty("statusHistory")[0];
        (row.GetProperty("fromStatus").GetString(), row.GetProperty("toStatus").GetString(), row.GetProperty("reason").GetString())
            .ShouldBe(("ENDED", "ENDED", "Dates entered wrongly"));
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_STATUS_INVALID");
        (added.GetProperty("startDate").GetString(), added.GetProperty("endDate").GetString()).ShouldBe(("2024-01-15", "2024-07-31"));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Single(e => e.ActionCode == "player_membership.end" && e.Outcome == AuditOutcome.Success);
        (entry.EntityId, entry.Reason).ShouldBe((wrong, "Dates entered wrongly"));
        var metadata = JsonDocument.Parse(entry.Metadata!).RootElement;
        (metadata.GetProperty("endReason").GetString(), metadata.GetProperty("endDate").GetString()).ShouldBe(("ADDED_IN_ERROR", "2024-06-30"));
    }

    // Q67: a loan becomes permanent by ending it (LOAN_RETURNED) and adding a membership from the next day, here with the
    // parent membership ended in the same step (a move).
    [Fact]
    public async Task A_loan_is_made_permanent_by_ending_it_and_adding_a_membership_from_the_next_day()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var parent = (await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2024-07-01" })).GetProperty("id").GetGuid();
        var loan = (await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = john.Id, startDate = "2026-08-01", isLoan = true }))
            .GetProperty("id").GetGuid();

        using var whileOnLoan = await kmsa.Client.PostAsJsonAsync(MembershipsPath(harriers.Id), new
        {
            personId = john.Id,
            endCurrent = new { membershipId = parent, endReason = "TRANSFERRED_OUT" },
        }, Ct);
        await ChangeAsync(kmsa.Client, harriers.Id, loan, "end", new { endReason = "LOAN_RETURNED", endDate = "2026-10-16" });
        var permanent = await AddPlayerAsync(kmsa.Client, harriers.Id, new
        {
            personId = john.Id,
            endCurrent = new { membershipId = parent, endReason = "TRANSFERRED_OUT" },
        });

        await whileOnLoan.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_EXISTS");
        (permanent.GetProperty("startDate").GetString(), permanent.GetProperty("isLoan").GetBoolean()).ShouldBe(("2026-10-17", false));
        var stored = await StoredMembershipsAsync(App.Services, kmsa.TenantId);
        stored.Where(m => m.TeamId == harriers.Id).Select(m => (m.IsLoan, m.StartDate, m.EndDate))
            .ShouldBe([(true, new DateOnly(2026, 8, 1), new DateOnly(2026, 10, 16)), (false, new DateOnly(2026, 10, 17), null)], ignoreOrder: true);
        stored.Single(m => m.Id == parent).EndDate.ShouldBe(new DateOnly(2026, 10, 16));
    }

    // D13: those who change teams suspend, reinstate and end memberships; the other roles don't.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, true)]
    [InlineData(IdentityRoles.CompetitionManager, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Those_who_change_teams_suspend_reinstate_and_end_memberships(string role, bool allowed)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var (team, id) = await MemberAsync(kmsa);
        using var client = await kmsa.MemberAsync(App.Services, role, "other");

        using var suspend = await client.PostAsJsonAsync(MembershipPath(team, id) + "/suspend", new { reason = "Registration fee unpaid" }, Ct);
        using var reinstate = await client.PostAsJsonAsync(MembershipPath(team, id) + "/reinstate", new { }, Ct);
        using var end = await client.PostAsJsonAsync(MembershipPath(team, id) + "/end", new { endReason = "RELEASED" }, Ct);

        foreach (var response in new[] { suspend, reinstate, end })
        {
            if (allowed)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            }
            else
            {
                await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            }
        }
    }

    private static async Task<JsonElement> ChangeAsync(HttpClient client, Guid teamId, Guid membershipId, string change, object? body)
    {
        using var response = await client.PostAsJsonAsync($"{MembershipPath(teamId, membershipId)}/{change}", body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Headers.ETag.ShouldNotBeNull();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<(Guid TeamId, Guid MembershipId)> MemberAsync(MembershipTenant tenant, string startDate = "2026-10-17")
    {
        var swifts = await SaveTeamAsync(App.Services, tenant.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, tenant.TenantId, JohnSsekandi);
        var membership = await AddPlayerAsync(tenant.Client, swifts.Id, new { personId = john.Id, startDate });
        return (swifts.Id, membership.GetProperty("id").GetGuid());
    }
}
