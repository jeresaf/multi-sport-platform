using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;
using RegistryTeamStatus = SportsPlatform.Modules.Registry.Domain.Teams.TeamStatus;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The team's door (S09-T3b; D8, D15, Q77): a team manager applies, submits and withdraws through
/// <c>/teams/{teamId}/…</c>, reads the editions open to the team and its entries; the refusals and the roles.
/// </summary>
public sealed class TeamDoorRegistrationTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    /// <summary>
    /// KMSA with an owner, the league and its 2027 edition in <paramref name="status"/>, Kisaasi Kestrels FC and Joan
    /// Nansubuga, its team manager.
    /// </summary>
    private async Task<(Guid Tenant, HttpClient Owner, Guid League, Guid Edition, Guid Kestrels, HttpClient Joan)> SetUpAsync(
        EditionStatus status = EditionStatus.RegistrationOpen)
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var edition = await SaveEditionAsync(App.Services, kmsa, league.Id, "2027", status);
        var kestrels = await TeamAsync(kmsa, "Kisaasi Kestrels FC");
        return (kmsa, owner, league.Id, edition.Id, kestrels, await TeamManagerAsync(kmsa, kestrels, "joan.nansubuga@kmsa.example"));
    }

    private async Task<HttpClient> TeamManagerAsync(Guid tenant, Guid teamId, string mailbox) =>
        App.ClientFor((await CreateMemberAsync(
            App.Services, tenant, mailbox, Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, teamId))).UserId, tenant);

    private async Task<Guid> TeamAsync(
        Guid tenant, string name, string variant = TestballFull, RegistryTeamStatus status = RegistryTeamStatus.Active) =>
        (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, variant, status: status)).Id;

    private static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();

    private static string? StatusOf(JsonElement element) => element.GetProperty("status").GetString();

    [Fact]
    public async Task A_team_manager_applies_and_submits_and_the_competition_approves()
    {
        var (kmsa, _, league, edition, kestrels, joan) = await SetUpAsync();
        var cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");
        var moses = App.ClientFor((await CreateMemberAsync(
            App.Services, kmsa, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, league))).UserId, kmsa);
        var cupManager = App.ClientFor((await CreateMemberAsync(
            App.Services, kmsa, "ruth.akello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, cup.Id))).UserId, kmsa);

        using var applied = await joan.PostAsJsonAsync(
            TeamRegistrationsPath(kestrels), new { editionId = edition, note = " Kit colours: green and white " }, Ct);

        applied.StatusCode.ShouldBe(HttpStatusCode.Created, await applied.Content.ReadAsStringAsync(Ct));
        var draft = await applied.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = IdOf(draft);
        applied.Headers.Location!.ToString().ShouldBe(RegistrationPath(league, edition, id));
        applied.Headers.ETag!.Tag.ShouldBe($"\"{draft.GetProperty("version").GetUInt32()}\"");
        (StatusOf(draft), draft.GetProperty("source").GetString(), draft.GetProperty("note").GetString())
            .ShouldBe(("DRAFT", "APPLIED", "Kit colours: green and white"));
        draft.GetProperty("submittedAt").ValueKind.ShouldBe(JsonValueKind.Null);

        App.Clock.Advance(TimeSpan.FromMinutes(5));
        var submitted = await ChangeAsTeamAsync(joan, kestrels, id, "submit");
        StatusOf(submitted).ShouldBe("SUBMITTED");
        submitted.GetProperty("submittedAt").GetDateTimeOffset().ShouldBe(App.Clock.GetUtcNow());

        using var joanApproves = await joan.PostAsJsonAsync(DecisionPath(league, edition, id, "approve"), new { }, Ct);
        await joanApproves.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        using var cupManagerApproves = await cupManager.PostAsJsonAsync(DecisionPath(league, edition, id, "approve"), new { }, Ct);
        await cupManagerApproves.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        StatusOf(await DecideAsync(moses, league, edition, id, "approve")).ShouldBe("APPROVED");
        submitted.GetProperty("history").EnumerateArray().Select(c => c.GetProperty("toStatus").GetString())
            .ShouldBe(["DRAFT", "SUBMITTED"]);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = await AuditTestData.EntriesAsync(App.Services, Ct);
        entries.Single(e => e.ActionCode == "registration.create").EntityId.ShouldBe(id);
        entries.Single(e => e.ActionCode == "registration.submit").Outcome.ShouldBe(AuditOutcome.Success);
    }

    [Fact]
    public async Task A_team_manager_gets_403_on_another_team_s_door_and_on_the_competition_s_routes()
    {
        var (kmsa, _, league, edition, kestrels, joan) = await SetUpAsync();
        var swifts = await TeamAsync(kmsa, "Ntinda Swifts FC");
        var swiftsManager = await TeamManagerAsync(kmsa, swifts, "daniel.ssemakula@kmsa.example");
        var theirs = IdOf(await ApplyAsync(swiftsManager, swifts, edition));

        using var applies = await joan.PostAsJsonAsync(TeamRegistrationsPath(swifts), new { editionId = edition }, Ct);
        using var submits = await joan.PostAsJsonAsync(TeamRegistrationPath(swifts, theirs, "submit"), new { }, Ct);
        using var withdraws = await joan.PostAsJsonAsync(TeamRegistrationPath(swifts, theirs, "withdraw"), new { }, Ct);
        using var readsEntries = await joan.GetAsync(CompetitionEntriesPath(swifts), Ct);
        using var readsOpen = await joan.GetAsync(OpenEditionsPath(swifts), Ct);
        using var readsCompetitionSide = await joan.GetAsync(RegistrationsPath(league, edition), Ct);
        using var enters = await joan.PostAsJsonAsync(RegistrationsPath(league, edition), new { teamId = kestrels }, Ct);

        foreach (var refused in new[] { applies, submits, withdraws, readsEntries, readsOpen, readsCompetitionSide, enters })
        {
            await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        // Through their own door, another team's registration is not found (D15).
        using var throughOwnDoor = await joan.PostAsJsonAsync(TeamRegistrationPath(kestrels, theirs, "submit"), new { }, Ct);
        await throughOwnDoor.ShouldBeProblemAsync(HttpStatusCode.NotFound, "REGISTRATION_NOT_FOUND");
    }

    [Fact]
    public async Task Applying_while_registration_is_closed_a_team_of_another_sport_a_disbanded_team_and_a_second_application_are_refused()
    {
        var (kmsa, owner, league, open, kestrels, joan) = await SetUpAsync();
        var draft = await SaveEditionAsync(App.Services, kmsa, league, "2028");
        var closed = await SaveEditionAsync(App.Services, kmsa, league, "2026", EditionStatus.RegistrationClosed);
        var otherSport = await TeamAsync(kmsa, "Bukoto Comets", TestballShort);
        var disbanded = await TeamAsync(kmsa, "Nakawa Nomads FC", status: RegistryTeamStatus.Disbanded);

        async Task<JsonElement> RefusedAsync(Guid teamId, Guid editionId, HttpStatusCode status, string code)
        {
            using var response = await owner.PostAsJsonAsync(TeamRegistrationsPath(teamId), new { editionId }, Ct);
            return await response.ShouldBeProblemAsync(status, code);
        }

        await RefusedAsync(kestrels, draft.Id, HttpStatusCode.Conflict, "EDITION_REGISTRATION_CLOSED");
        await RefusedAsync(kestrels, closed.Id, HttpStatusCode.Conflict, "EDITION_REGISTRATION_CLOSED");
        await RefusedAsync(otherSport, open, HttpStatusCode.UnprocessableEntity, "REGISTRATION_TEAM_VARIANT_MISMATCH");
        await RefusedAsync(disbanded, open, HttpStatusCode.Conflict, "REGISTRATION_TEAM_UNAVAILABLE");
        await RefusedAsync(kestrels, Guid.CreateVersion7(), HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        await RefusedAsync(Guid.CreateVersion7(), open, HttpStatusCode.NotFound, "COMPETITION_TEAM_NOT_FOUND");

        // Another tenant's team and edition are not found: the team's door sees only its own tenant.
        var (elssc, _) = await TenantAsync("elssc", IdentityRoles.TenantOwner);
        var lakeshore = await TeamAsync(elssc, "Lakeshore High School FC");
        var schoolsLeague = await SaveCompetitionAsync(App.Services, elssc, "Entebbe Schools League");
        var schoolsEdition = await SaveEditionAsync(App.Services, elssc, schoolsLeague.Id, "2027", EditionStatus.RegistrationOpen);
        await RefusedAsync(lakeshore, open, HttpStatusCode.NotFound, "COMPETITION_TEAM_NOT_FOUND");
        await RefusedAsync(kestrels, schoolsEdition.Id, HttpStatusCode.NotFound, "EDITION_NOT_FOUND");

        var first = await ApplyAsync(joan, kestrels, open);
        var again = await RefusedAsync(kestrels, open, HttpStatusCode.Conflict, "REGISTRATION_EXISTS");
        (again.GetProperty("current").GetProperty("id").GetGuid(), again.GetProperty("current").GetProperty("status").GetString())
            .ShouldBe((IdOf(first), "DRAFT"));

        using var noEdition = await joan.PostAsJsonAsync(TeamRegistrationsPath(kestrels), new { note = "No edition" }, Ct);
        await noEdition.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");

        // An archived competition's open edition takes no application.
        var archived = await SaveCompetitionAsync(App.Services, kmsa, "Metro Veterans League", status: CompetitionStatus.Archived);
        var archivedEdition = await SaveEditionAsync(App.Services, kmsa, archived.Id, "2027", EditionStatus.RegistrationOpen);
        await RefusedAsync(kestrels, archivedEdition.Id, HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
    }

    [Fact]
    public async Task A_draft_not_submitted_before_registration_closes_stays_a_draft_and_a_suspended_team_can_t_submit()
    {
        var (kmsa, owner, league, edition, kestrels, joan) = await SetUpAsync();
        var swifts = await TeamAsync(kmsa, "Ntinda Swifts FC");
        var late = IdOf(await ApplyAsync(joan, kestrels, edition));
        var suspendedDraft = IdOf(await ApplyAsync(owner, swifts, edition));
        var ravens = await TeamAsync(kmsa, "Kyebando Ravens FC");
        var submittedInTime = IdOf(await ApplyAsync(owner, ravens, edition));
        await ChangeAsTeamAsync(owner, ravens, submittedInTime, "submit");
        await TeamRequests.MoveTeamAsync(owner, swifts, "SUSPENDED", "Unpaid league fees");

        using var suspended = await owner.PostAsJsonAsync(TeamRegistrationPath(swifts, suspendedDraft, "submit"), new { }, Ct);
        await suspended.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_TEAM_UNAVAILABLE");

        using var close = await owner.PostAsJsonAsync(CloseRegistrationPath(league, edition), new { }, Ct);
        close.StatusCode.ShouldBe(HttpStatusCode.OK, await close.Content.ReadAsStringAsync(Ct));
        using var tooLate = await joan.PostAsJsonAsync(TeamRegistrationPath(kestrels, late, "submit"), new { }, Ct);
        await tooLate.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_REGISTRATION_CLOSED");

        // A registration that isn't a draft is refused for its own status, whatever the edition's.
        using var again = await owner.PostAsJsonAsync(TeamRegistrationPath(ravens, submittedInTime, "submit"), new { }, Ct);
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_STATUS_INVALID");

        var entry = (await joan.ReadJsonAsync(CompetitionEntriesPath(kestrels), Ct)).GetProperty("items").EnumerateArray().Single();
        StatusOf(entry).ShouldBe("DRAFT");
        StatusOf((await owner.ReadJsonAsync(RegistrationPath(league, edition, suspendedDraft), Ct))).ShouldBe("DRAFT");
    }

    [Fact]
    public async Task A_team_withdraws_through_its_door_with_if_match_and_may_apply_again()
    {
        var (_, _, _, edition, kestrels, joan) = await SetUpAsync();
        var draft = await ApplyAsync(joan, kestrels, edition);
        var id = IdOf(draft);
        var submitted = await ChangeAsTeamAsync(joan, kestrels, id, "submit");

        using var stale = new HttpRequestMessage(HttpMethod.Post, TeamRegistrationPath(kestrels, id, "withdraw"))
        {
            Content = JsonContent.Create(new { }),
        };
        stale.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.GetProperty("version").GetUInt32()}\""));
        using var staleResponse = await joan.SendAsync(stale, Ct);
        await staleResponse.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_CONCURRENCY_CONFLICT");

        using var current = new HttpRequestMessage(HttpMethod.Post, TeamRegistrationPath(kestrels, id, "withdraw"))
        {
            Content = JsonContent.Create(new { }),
        };
        current.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{submitted.GetProperty("version").GetUInt32()}\""));
        using var withdrawn = await joan.SendAsync(current, Ct);
        withdrawn.StatusCode.ShouldBe(HttpStatusCode.OK, await withdrawn.Content.ReadAsStringAsync(Ct));
        StatusOf(await withdrawn.Content.ReadFromJsonAsync<JsonElement>(Ct)).ShouldBe("WITHDRAWN");

        using var twice = await joan.PostAsJsonAsync(TeamRegistrationPath(kestrels, id, "withdraw"), new { }, Ct);
        await twice.ShouldBeProblemAsync(HttpStatusCode.Conflict, "REGISTRATION_STATUS_INVALID");
        StatusOf(await ApplyAsync(joan, kestrels, edition)).ShouldBe("DRAFT");

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "registration.withdraw" && e.Outcome == AuditOutcome.Success)
            .ShouldHaveSingleItem().EntityId.ShouldBe(id);
    }

    [Fact]
    public async Task Open_editions_lists_the_open_editions_of_the_team_s_sport_with_the_team_s_place()
    {
        var (kmsa, _, league, open, kestrels, joan) = await SetUpAsync();
        await SaveEditionAsync(App.Services, kmsa, league, "2028");
        await SaveEditionAsync(App.Services, kmsa, league, "2026", EditionStatus.RegistrationClosed);
        var cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");
        var cupEdition = await SaveEditionAsync(App.Services, kmsa, cup.Id, "2027", EditionStatus.RegistrationOpen);
        var shortGame = await SaveCompetitionAsync(App.Services, kmsa, "Metro Sevens", TestballShort);
        await SaveEditionAsync(App.Services, kmsa, shortGame.Id, "2027", EditionStatus.RegistrationOpen);
        var archived = await SaveCompetitionAsync(App.Services, kmsa, "Metro Veterans League", status: CompetitionStatus.Archived);
        await SaveEditionAsync(App.Services, kmsa, archived.Id, "2027", EditionStatus.RegistrationOpen);
        var draft = IdOf(await ApplyAsync(joan, kestrels, open));

        var items = (await joan.ReadJsonAsync(OpenEditionsPath(kestrels), Ct)).GetProperty("items").EnumerateArray().ToList();

        items.Select(i => i.GetProperty("edition").GetProperty("id").GetGuid()).ShouldBe([open, cupEdition.Id]);
        var leagueItem = items[0];
        leagueItem.GetProperty("edition").GetProperty("competition").GetProperty("name").GetString().ShouldBe("Metro Football League");
        (leagueItem.GetProperty("edition").GetProperty("label").GetString(), StatusOf(leagueItem.GetProperty("edition")))
            .ShouldBe(("2027", "REGISTRATION_OPEN"));
        (IdOf(leagueItem.GetProperty("registration")), StatusOf(leagueItem.GetProperty("registration"))).ShouldBe((draft, "DRAFT"));
        items[1].GetProperty("registration").ValueKind.ShouldBe(JsonValueKind.Null);

        using var unknown = await (await MemberAsync(kmsa, "kmsa", IdentityRoles.TenantAdmin)).GetAsync(OpenEditionsPath(Guid.CreateVersion7()), Ct);
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_TEAM_NOT_FOUND");
    }

    [Fact]
    public async Task Competition_entries_lists_only_the_team_s_registrations_newest_first_with_their_editions()
    {
        var (kmsa, owner, league, edition, kestrels, joan) = await SetUpAsync();
        var swifts = await TeamAsync(kmsa, "Ntinda Swifts FC");
        var previous = await SaveEditionAsync(App.Services, kmsa, league, "2026", EditionStatus.RegistrationClosed);
        var old = await SaveApplicationAsync(App.Services, kmsa, previous.Id, kestrels);
        await DecideAsync(owner, league, previous.Id, old.Id, "reject", "Fees not paid");
        await ApplyAsync(owner, swifts, edition);
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        var current = IdOf(await ApplyAsync(joan, kestrels, edition));

        var items = (await joan.ReadJsonAsync(CompetitionEntriesPath(kestrels), Ct)).GetProperty("items").EnumerateArray().ToList();

        items.Select(IdOf).ShouldBe([current, old.Id]);
        (StatusOf(items[0]), items[0].GetProperty("edition").GetProperty("label").GetString()).ShouldBe(("DRAFT", "2027"));
        (StatusOf(items[1]), items[1].GetProperty("decisionReason").GetString()).ShouldBe(("REJECTED", "Fees not paid"));
        items[1].GetProperty("edition").GetProperty("competition").GetProperty("id").GetGuid().ShouldBe(league);
        items[0].GetProperty("version").GetUInt32().ShouldBeGreaterThan(0u);
    }

    [Fact]
    public async Task A_registrar_reads_the_team_s_entries_and_doesn_t_apply()
    {
        var (kmsa, _, _, edition, kestrels, _) = await SetUpAsync();
        var registrar = await MemberAsync(kmsa, "kmsa", IdentityRoles.Registrar);

        using var reads = await registrar.GetAsync(CompetitionEntriesPath(kestrels), Ct);
        using var applies = await registrar.PostAsJsonAsync(TeamRegistrationsPath(kestrels), new { editionId = edition }, Ct);

        reads.StatusCode.ShouldBe(HttpStatusCode.OK);
        await applies.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }

    // Owner (plan 2026-12-19): a tenant-wide competition manager may apply for any team.
    [Fact]
    public async Task A_tenant_wide_competition_manager_applies_for_a_team()
    {
        var (kmsa, _, _, edition, kestrels, _) = await SetUpAsync();
        var manager = await MemberAsync(kmsa, "kmsa", IdentityRoles.CompetitionManager);

        var applied = await ApplyAsync(manager, kestrels, edition);

        (StatusOf(applied), applied.GetProperty("source").GetString()).ShouldBe(("DRAFT", "APPLIED"));
        StatusOf(await ChangeAsTeamAsync(manager, kestrels, IdOf(applied), "submit")).ShouldBe("SUBMITTED");
    }
}
