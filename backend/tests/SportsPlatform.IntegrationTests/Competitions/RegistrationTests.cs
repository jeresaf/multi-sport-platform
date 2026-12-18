using System.Net;
using System.Net.Http.Headers;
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
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;
using RegistryTeamStatus = SportsPlatform.Modules.Registry.Domain.Teams.TeamStatus;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Registrations on the competition's side (S09-T3a; D8, D15, D18, D22): direct entry and its refusals, the decisions,
/// the entrant limit, the events, the races, the reads and the roles. The team's side comes with S09-T3b; its
/// applications are saved directly here.
/// </summary>
public sealed class RegistrationTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    /// <summary>KMSA with a member holding <paramref name="role"/>, the league, its 2027 edition in <paramref name="status"/>.</summary>
    private async Task<(Guid Tenant, HttpClient Client, Guid League, Guid Edition)> LeagueAsync(
        string role = IdentityRoles.CompetitionManager, EditionStatus status = EditionStatus.RegistrationOpen, string formatCode = "ROUND_ROBIN")
    {
        var (kmsa, client) = await TenantAsync("kmsa", role);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var edition = await SaveEditionAsync(App.Services, kmsa, league.Id, "2027", status, formatCode);
        return (kmsa, client, league.Id, edition.Id);
    }

    private async Task<Guid> TeamAsync(
        Guid tenant, string name, string variant = TestballFull, RegistryTeamStatus status = RegistryTeamStatus.Active) =>
        (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, variant, status: status)).Id;

    private async Task<List<OutboxMessage>> RegistrationEventsAsync(Guid tenantId)
    {
        await using var scope = ScopeFor(App.Services, tenantId, out var context);
        return await context.Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.EventName == "RegistrationApproved" || m.EventName == "EntrantRemoved")
            .OrderBy(m => m.Sequence)
            .ToListAsync(Ct);
    }

    private static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();

    [Fact]
    public async Task A_direct_entry_is_an_approved_entrant_counted_by_the_edition_and_published()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync(status: EditionStatus.Draft);
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");

        using var response = await manager.PostAsJsonAsync(
            RegistrationsPath(league, edition), new { teamId = kestrels, note = " Agreed at the January meeting " }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var entered = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = IdOf(entered);
        response.Headers.Location!.ToString().ShouldBe(RegistrationPath(league, edition, id));
        response.Headers.ETag!.Tag.ShouldBe($"\"{entered.GetProperty("version").GetUInt32()}\"");
        (entered.GetProperty("status").GetString(), entered.GetProperty("source").GetString(), entered.GetProperty("note").GetString())
            .ShouldBe(("APPROVED", "DIRECT", "Agreed at the January meeting"));
        entered.GetProperty("team").GetProperty("name").GetString().ShouldBe("Kisaasi Kestrels FC");
        entered.GetProperty("history").EnumerateArray().Select(c => c.GetProperty("toStatus").GetString()).ShouldBe(["APPROVED"]);

        var counts = (await manager.ReadJsonAsync(EditionPath(league, edition), Ct)).GetProperty("registrations");
        (counts.GetProperty("approved").GetInt32(), counts.GetProperty("submitted").GetInt32()).ShouldBe((1, 0));

        var approved = (await RegistrationEventsAsync(kmsa)).ShouldHaveSingleItem();
        JsonSerializer.Deserialize<RegistrationApproved.V1>(approved.Payload, MessageSerialization.Options)
            .ShouldBe(new RegistrationApproved.V1(kmsa, league, edition, id, kestrels, App.Clock.GetUtcNow()));
        (approved.AggregateType, approved.AggregateId).ShouldBe(("Registration", id));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "registration.enter");
        (entry.EntityId, entry.Outcome).ShouldBe((id, AuditOutcome.Success));
    }

    [Fact]
    public async Task A_team_of_another_sport_a_disbanded_or_unknown_team_and_a_second_registration_are_refused()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync();
        var otherSport = await TeamAsync(kmsa, "Bukoto Comets", TestballShort);
        var disbanded = await TeamAsync(kmsa, "Nakawa Nomads FC", status: RegistryTeamStatus.Disbanded);
        var inactive = await TeamAsync(kmsa, "Kyebando Ravens FC", status: RegistryTeamStatus.Inactive);
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var (elssc, _) = await TenantAsync("elssc", IdentityRoles.TenantOwner);
        var anotherTenants = await TeamAsync(elssc, "Ntinda Swifts FC");
        var first = await EnterTeamAsync(manager, league, edition, kestrels);

        async Task<JsonElement> RefusedAsync(Guid teamId, HttpStatusCode status, string code)
        {
            using var response = await manager.PostAsJsonAsync(RegistrationsPath(league, edition), new { teamId }, Ct);
            return await response.ShouldBeProblemAsync(status, code);
        }

        FieldsOf(await RefusedAsync(otherSport, HttpStatusCode.UnprocessableEntity, "REGISTRATION_TEAM_VARIANT_MISMATCH")).ShouldBe(["teamId"]);
        FieldsOf(await RefusedAsync(disbanded, HttpStatusCode.Conflict, "REGISTRATION_TEAM_UNAVAILABLE")).ShouldBe(["teamId"]);
        FieldsOf(await RefusedAsync(anotherTenants, HttpStatusCode.UnprocessableEntity, "REGISTRATION_TEAM_NOT_FOUND")).ShouldBe(["teamId"]);
        FieldsOf(await RefusedAsync(Guid.CreateVersion7(), HttpStatusCode.UnprocessableEntity, "REGISTRATION_TEAM_NOT_FOUND")).ShouldBe(["teamId"]);
        var again = await RefusedAsync(kestrels, HttpStatusCode.Conflict, "REGISTRATION_EXISTS");
        again.GetProperty("current").GetProperty("id").GetGuid().ShouldBe(IdOf(first));
        again.GetProperty("current").GetProperty("status").GetString().ShouldBe("APPROVED");
        (await EnterTeamAsync(manager, league, edition, inactive)).GetProperty("status").GetString().ShouldBe("APPROVED");

        using var noTeam = await manager.PostAsJsonAsync(RegistrationsPath(league, edition), new { note = "No team" }, Ct);
        await noTeam.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
    }

    [Fact]
    public async Task A_withdrawn_or_rejected_team_may_register_again_and_a_disqualified_one_may_not()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync();
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var swifts = await TeamAsync(kmsa, "Ntinda Swifts FC");
        var comets = await TeamAsync(kmsa, "Bukoto Comets FC");
        await DecideAsync(manager, league, edition, IdOf(await EnterTeamAsync(manager, league, edition, kestrels)), "withdraw");
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, swifts);
        await DecideAsync(manager, league, edition, application.Id, "reject", "Fees not paid");
        await DecideAsync(manager, league, edition, IdOf(await EnterTeamAsync(manager, league, edition, comets)), "disqualify", "Fielded an ineligible player");

        (await EnterTeamAsync(manager, league, edition, kestrels)).GetProperty("status").GetString().ShouldBe("APPROVED");
        (await EnterTeamAsync(manager, league, edition, swifts)).GetProperty("status").GetString().ShouldBe("APPROVED");
        using var disqualified = await manager.PostAsJsonAsync(RegistrationsPath(league, edition), new { teamId = comets }, Ct);
        (await disqualified.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_EXISTS"))
            .GetProperty("current").GetProperty("status").GetString().ShouldBe("DISQUALIFIED");
    }

    [Fact]
    public async Task An_application_is_approved_waitlisted_rejected_and_each_decision_is_kept_in_its_history()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync(status: EditionStatus.RegistrationClosed);
        var kestrels = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Kisaasi Kestrels FC"));
        var swifts = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Ntinda Swifts FC"));
        var comets = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Bukoto Comets FC"));

        var approved = await DecideAsync(manager, league, edition, kestrels.Id, "approve");
        await DecideAsync(manager, league, edition, swifts.Id, "waitlist");
        var counts = (await manager.ReadJsonAsync(EditionPath(league, edition), Ct)).GetProperty("registrations");
        (counts.GetProperty("approved").GetInt32(), counts.GetProperty("submitted").GetInt32(), counts.GetProperty("waitlisted").GetInt32())
            .ShouldBe((1, 1, 1));
        var waitlistedThenApproved = await DecideAsync(manager, league, edition, swifts.Id, "approve");
        using var noReason = await manager.PostAsJsonAsync(DecisionPath(league, edition, comets.Id, "reject"), new { reason = " " }, Ct);
        await noReason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        var rejected = await DecideAsync(manager, league, edition, comets.Id, "reject", " Fees not paid ");

        (approved.GetProperty("status").GetString(), approved.GetProperty("decidedAt").GetDateTimeOffset())
            .ShouldBe(("APPROVED", App.Clock.GetUtcNow()));
        waitlistedThenApproved.GetProperty("history").EnumerateArray().Select(c => c.GetProperty("toStatus").GetString())
            .ShouldBe(["DRAFT", "SUBMITTED", "WAITLISTED", "APPROVED"]);
        (rejected.GetProperty("status").GetString(), rejected.GetProperty("decisionReason").GetString())
            .ShouldBe(("REJECTED", "Fees not paid"));
        rejected.GetProperty("history").EnumerateArray().Last().GetProperty("reason").GetString().ShouldBe("Fees not paid");
        (await RegistrationEventsAsync(kmsa)).Select(m => (m.EventName, m.AggregateId))
            .ShouldBe([("RegistrationApproved", kestrels.Id), ("RegistrationApproved", swifts.Id)]);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = await AuditTestData.EntriesAsync(App.Services, Ct);
        var rejection = entries.Single(e => e.ActionCode == "registration.reject" && e.Outcome == AuditOutcome.Success);
        (rejection.EntityId, rejection.Reason).ShouldBe((comets.Id, "Fees not paid"));
    }

    [Fact]
    public async Task Withdrawing_or_disqualifying_an_entrant_publishes_its_removal_and_withdrawing_an_application_does_not()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync();
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var swifts = await TeamAsync(kmsa, "Ntinda Swifts FC");
        var entrant = IdOf(await EnterTeamAsync(manager, league, edition, kestrels));
        var other = IdOf(await EnterTeamAsync(manager, league, edition, swifts));
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Bukoto Comets FC"));

        await DecideAsync(manager, league, edition, entrant, "withdraw");
        var disqualified = await DecideAsync(manager, league, edition, other, "disqualify", "Fielded an ineligible player");
        await DecideAsync(manager, league, edition, application.Id, "withdraw");

        disqualified.GetProperty("decisionReason").GetString().ShouldBe("Fielded an ineligible player");
        var removals = (await RegistrationEventsAsync(kmsa)).Where(m => m.EventName == "EntrantRemoved").ToList();
        removals.Select(m => JsonSerializer.Deserialize<EntrantRemoved.V1>(m.Payload, MessageSerialization.Options)).ShouldBe(
        [
            new EntrantRemoved.V1(kmsa, league, edition, entrant, kestrels, EntrantRemoval.Withdrawn, App.Clock.GetUtcNow()),
            new EntrantRemoved.V1(kmsa, league, edition, other, swifts, EntrantRemoval.Disqualified, App.Clock.GetUtcNow()),
        ]);
        removals[1].Payload.ShouldContain("\"removal\": \"DISQUALIFIED\"");
        removals[1].Payload.ShouldNotContain("ineligible");
    }

    [Fact]
    public async Task Approving_beyond_the_format_s_participants_is_entrants_full_and_a_withdrawal_frees_a_place()
    {
        // SINGLE_CONTEST takes two participants.
        var (kmsa, manager, league, edition) = await LeagueAsync(formatCode: "SINGLE_CONTEST");
        var kestrels = IdOf(await EnterTeamAsync(manager, league, edition, await TeamAsync(kmsa, "Kisaasi Kestrels FC")));
        await EnterTeamAsync(manager, league, edition, await TeamAsync(kmsa, "Ntinda Swifts FC"));
        var comets = await TeamAsync(kmsa, "Bukoto Comets FC");
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Kansanga Harriers FC"));

        using var third = await manager.PostAsJsonAsync(RegistrationsPath(league, edition), new { teamId = comets }, Ct);
        using var approving = await manager.PostAsJsonAsync(DecisionPath(league, edition, application.Id, "approve"), new { }, Ct);
        await third.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_ENTRANTS_FULL");
        await approving.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_ENTRANTS_FULL");
        (await manager.ReadJsonAsync(RegistrationPath(league, edition, application.Id), Ct)).GetProperty("status").GetString()
            .ShouldBe("SUBMITTED");

        await DecideAsync(manager, league, edition, kestrels, "withdraw");
        (await DecideAsync(manager, league, edition, application.Id, "approve")).GetProperty("status").GetString().ShouldBe("APPROVED");
    }

    [Fact]
    public async Task Two_entries_of_one_team_at_once_give_one_entrant()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync();
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            manager.PostAsJsonAsync(RegistrationsPath(league, edition), new { teamId = kestrels }, Ct)));

        try
        {
            responses.Select(r => r.StatusCode).Order().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict]);
            await responses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_EXISTS");
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        (await context.Set<Registration>().CountAsync(r => r.EditionId == edition, Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task An_entry_and_an_approval_at_once_for_the_last_place_give_one_entrant()
    {
        // SINGLE_CONTEST takes two participants; one is in.
        var (kmsa, manager, league, edition) = await LeagueAsync(formatCode: "SINGLE_CONTEST");
        await EnterTeamAsync(manager, league, edition, await TeamAsync(kmsa, "Kisaasi Kestrels FC"));
        var swifts = await TeamAsync(kmsa, "Ntinda Swifts FC");
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Bukoto Comets FC"));

        var responses = await Task.WhenAll(
            manager.PostAsJsonAsync(RegistrationsPath(league, edition), new { teamId = swifts }, Ct),
            manager.PostAsJsonAsync(DecisionPath(league, edition, application.Id, "approve"), new { }, Ct));

        try
        {
            responses.Count(r => r.IsSuccessStatusCode).ShouldBe(1);
            await responses.Single(r => !r.IsSuccessStatusCode).ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_ENTRANTS_FULL");
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        (await context.Set<Registration>().CountAsync(r => r.EditionId == edition && r.Status == RegistrationStatus.Approved, Ct))
            .ShouldBe(2);
    }

    [Fact]
    public async Task The_edition_s_status_and_the_registration_s_status_decide_what_is_allowed()
    {
        var (kmsa, manager, league, draft) = await LeagueAsync(status: EditionStatus.Draft);
        var cancelled = (await SaveEditionAsync(App.Services, kmsa, league, "2026", EditionStatus.Cancelled)).Id;
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var inDraft = await SaveApplicationAsync(App.Services, kmsa, draft, kestrels);
        var open = (await SaveEditionAsync(App.Services, kmsa, league, "2028", EditionStatus.RegistrationOpen)).Id;
        var entrant = IdOf(await EnterTeamAsync(manager, league, open, await TeamAsync(kmsa, "Ntinda Swifts FC")));

        using var approveInDraft = await manager.PostAsJsonAsync(DecisionPath(league, draft, inDraft.Id, "approve"), new { }, Ct);
        using var enterCancelled = await manager.PostAsJsonAsync(RegistrationsPath(league, cancelled), new { teamId = kestrels }, Ct);
        using var approveEntrant = await manager.PostAsJsonAsync(DecisionPath(league, open, entrant, "approve"), new { }, Ct);
        using var disqualifyApplication = await manager.PostAsJsonAsync(
            DecisionPath(league, draft, inDraft.Id, "disqualify"), new { reason = "Fielded an ineligible player" }, Ct);

        await approveInDraft.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await enterCancelled.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await approveEntrant.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_STATUS_INVALID");
        await disqualifyApplication.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_STATUS_INVALID");

        // Withdrawing works in a draft edition (any status but CANCELLED).
        (await DecideAsync(manager, league, draft, inDraft.Id, "withdraw")).GetProperty("status").GetString().ShouldBe("WITHDRAWN");
    }

    [Fact]
    public async Task An_archived_competition_another_competition_s_edition_and_a_stale_version_are_refused()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync(IdentityRoles.TenantOwner);
        var cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, kestrels);
        var read = await manager.ReadJsonAsync(RegistrationPath(league, edition, application.Id), Ct);
        await DecideAsync(manager, league, edition, application.Id, "waitlist");

        using var stale = new HttpRequestMessage(HttpMethod.Post, DecisionPath(league, edition, application.Id, "approve"))
        {
            Content = JsonContent.Create(new { }),
        };
        stale.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{read.GetProperty("version").GetUInt32()}\""));
        using var staleResponse = await manager.SendAsync(stale, Ct);
        using var otherCompetition = await manager.PostAsJsonAsync(RegistrationsPath(cup.Id, edition), new { teamId = kestrels }, Ct);
        using var otherEdition = await manager.GetAsync(
            RegistrationPath(league, (await SaveEditionAsync(App.Services, kmsa, league, "2028")).Id, application.Id), Ct);
        await MoveCompetitionAsync(manager, league, "ARCHIVED", "Merged into the Metro Super League");
        using var archived = await manager.PostAsJsonAsync(DecisionPath(league, edition, application.Id, "approve"), new { }, Ct);

        await staleResponse.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_CONCURRENCY_CONFLICT");
        await otherCompetition.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        await otherEdition.ShouldBeProblemAsync(HttpStatusCode.NotFound, "REGISTRATION_NOT_FOUND");
        await archived.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
    }

    [Fact]
    public async Task Approving_a_team_suspended_since_it_applied_is_refused_after_the_edition_s_status()
    {
        var (kmsa, manager, league, edition) = await LeagueAsync();
        var draft = (await SaveEditionAsync(App.Services, kmsa, league, "2028")).Id;
        var suspended = await TeamAsync(kmsa, "Kisaasi Kestrels FC", status: RegistryTeamStatus.Suspended);
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, suspended);
        var inDraft = await SaveApplicationAsync(App.Services, kmsa, draft, suspended);

        using var response = await manager.PostAsJsonAsync(DecisionPath(league, edition, application.Id, "approve"), new { }, Ct);
        using var draftResponse = await manager.PostAsJsonAsync(DecisionPath(league, draft, inDraft.Id, "approve"), new { }, Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_TEAM_UNAVAILABLE");
        await draftResponse.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
    }

    [Fact]
    public async Task The_list_filters_by_status_and_names_each_team_as_it_was_on_the_edition_s_start()
    {
        var (kmsa, manager, league, _) = await LeagueAsync();
        var edition = (await SaveEditionAsync(
            App.Services, kmsa, league, "2026", EditionStatus.RegistrationOpen, startDate: new DateOnly(2026, 2, 7))).Id;

        // Renamed on 1 November 2026, after the edition's start (7 February 2026): the edition shows the name it had then.
        var renamed = (await TeamRequests.SaveTeamAsync(
            App.Services, kmsa, "Kisaasi Kestrels FC", renamedTo: ("Kisaasi Kestrels United FC", new DateOnly(2026, 11, 1)))).Id;
        await EnterTeamAsync(manager, league, edition, renamed);
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Ntinda Swifts FC"));

        var all = (await manager.ReadJsonAsync(RegistrationsPath(league, edition), Ct)).GetProperty("items");
        var entrants = (await manager.ReadJsonAsync($"{RegistrationsPath(league, edition)}?status=APPROVED", Ct)).GetProperty("items");
        using var badStatus = await manager.GetAsync($"{RegistrationsPath(league, edition)}?status=approved", Ct);

        all.EnumerateArray().Select(r => r.GetProperty("team").GetProperty("name").GetString())
            .ShouldBe(["Kisaasi Kestrels FC", "Ntinda Swifts FC"]);
        all.EnumerateArray().ShouldAllBe(r => r.GetProperty("history").GetArrayLength() == 0);
        entrants.EnumerateArray().Select(r => r.GetProperty("team").GetProperty("id").GetGuid()).ShouldBe([renamed]);
        await badStatus.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_QUERY");
        (await manager.ReadJsonAsync(RegistrationPath(league, edition, application.Id), Ct)).GetProperty("history").GetArrayLength()
            .ShouldBe(2);
    }

    [Fact]
    public async Task A_competition_manager_decides_for_their_competition_only_and_a_registrar_reads()
    {
        var (kmsa, owner, league, edition) = await LeagueAsync(IdentityRoles.TenantOwner);
        var cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");
        var theirs = App.ClientFor((await CreateMemberAsync(
            App.Services, kmsa, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, league))).UserId, kmsa);
        var cupManager = App.ClientFor((await CreateMemberAsync(
            App.Services, kmsa, "ruth.akello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, cup.Id))).UserId, kmsa);
        var registrar = await MemberAsync(kmsa, "kmsa", IdentityRoles.Registrar);
        var application = await SaveApplicationAsync(App.Services, kmsa, edition, await TeamAsync(kmsa, "Kisaasi Kestrels FC"));
        var swifts = await TeamAsync(kmsa, "Ntinda Swifts FC");

        using var cupManagerApproves = await cupManager.PostAsJsonAsync(DecisionPath(league, edition, application.Id, "approve"), new { }, Ct);
        using var cupManagerReads = await cupManager.GetAsync(RegistrationsPath(league, edition), Ct);
        using var registrarEnters = await registrar.PostAsJsonAsync(RegistrationsPath(league, edition), new { teamId = swifts }, Ct);
        using var registrarReads = await registrar.GetAsync(RegistrationsPath(league, edition), Ct);

        await cupManagerApproves.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await cupManagerReads.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await registrarEnters.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        registrarReads.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DecideAsync(theirs, league, edition, application.Id, "approve")).GetProperty("status").GetString().ShouldBe("APPROVED");
        (await EnterTeamAsync(theirs, league, edition, swifts)).GetProperty("status").GetString().ShouldBe("APPROVED");
        (await owner.ReadJsonAsync(RegistrationsPath(league, edition), Ct)).GetProperty("items").GetArrayLength().ShouldBe(2);
    }
}
