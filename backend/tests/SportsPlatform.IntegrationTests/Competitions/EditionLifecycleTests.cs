using System.Net;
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
using SportsPlatform.Modules.Competitions.Contracts.Editions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The edition's lifecycle (S09-T2c; D4, D6): opening and closing registration, cancelling with a reason, the moves the
/// lifecycle refuses, the first move out of DRAFT freezing the rules once with <c>EditionRulesFrozen.V1</c>, the version,
/// an archived competition, and the roles.
/// </summary>
public sealed class EditionLifecycleTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    [Fact]
    public async Task Registration_opens_and_closes_and_the_rules_freeze_once_as_version_1()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        var editionId = IdOf(edition);

        var opened = await OpenRegistrationAsync(owner, league, editionId);
        using var closing = await owner.PostAsJsonAsync(CloseRegistrationPath(league, editionId), new { }, Ct);

        opened.GetProperty("status").GetString().ShouldBe("REGISTRATION_OPEN");
        opened.GetProperty("rules").GetProperty("currentVersion").GetInt32().ShouldBe(1);
        opened.GetProperty("rules").GetProperty("hash").GetString().ShouldBe(edition.GetProperty("rules").GetProperty("hash").GetString());
        closing.StatusCode.ShouldBe(HttpStatusCode.OK, await closing.Content.ReadAsStringAsync(Ct));
        var closed = await closing.Content.ReadFromJsonAsync<JsonElement>(Ct);
        closed.GetProperty("status").GetString().ShouldBe("REGISTRATION_CLOSED");
        closed.GetProperty("rules").GetProperty("currentVersion").GetInt32().ShouldBe(1);
        closing.Headers.ETag!.Tag.ShouldBe($"\"{closed.GetProperty("version").GetUInt32()}\"");

        await using (var scope = ScopeFor(App.Services, kmsa, out var context))
        {
            (await context.Set<EditionStatusChange>().Where(c => c.EditionId == editionId).OrderBy(c => c.OccurredAt).ThenBy(c => c.Id)
                    .Select(c => c.ToStatus).ToListAsync(Ct))
                .ShouldBe([EditionStatus.Draft, EditionStatus.RegistrationOpen, EditionStatus.RegistrationClosed]);
            (await context.Set<EditionRulesVersion>().CountAsync(v => v.EditionId == editionId, Ct)).ShouldBe(1);
        }

        var frozen = (await RulesEventsAsync(kmsa)).ShouldHaveSingleItem();
        frozen.EventName.ShouldBe("EditionRulesFrozen");
        JsonSerializer.Deserialize<EditionRulesFrozen.V1>(frozen.Payload, MessageSerialization.Options)
            .ShouldBe(new EditionRulesFrozen.V1(
                kmsa, league, editionId, 1, edition.GetProperty("rules").GetProperty("hash").GetString()!, App.Clock.GetUtcNow()));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = await AuditTestData.EntriesAsync(App.Services, Ct);
        entries.Single(e => e.ActionCode == "edition.registration.open").EntityId.ShouldBe(editionId);
        entries.Single(e => e.ActionCode == "edition.registration.close").Outcome.ShouldBe(AuditOutcome.Success);
    }

    [Fact]
    public async Task The_lifecycle_refuses_moves_it_does_not_have()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var direct = await CreateEditionAsync(owner, league, Edition2027());
        var registration = await CreateEditionAsync(owner, league, RegistrationEdition("2028"));

        using var openDirect = await owner.PostAsync(OpenRegistrationPath(league, IdOf(direct)), null, Ct);
        using var closeDraft = await owner.PostAsync(CloseRegistrationPath(league, IdOf(registration)), null, Ct);
        await OpenRegistrationAsync(owner, league, IdOf(registration));
        using var openAgain = await owner.PostAsync(OpenRegistrationPath(league, IdOf(registration)), null, Ct);

        await openDirect.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await closeDraft.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await openAgain.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        (await owner.ReadJsonAsync(EditionPath(league, IdOf(direct)), Ct)).GetProperty("rules").GetProperty("currentVersion")
            .ValueKind.ShouldBe(JsonValueKind.Null);
    }

    // Owner, S09-T2c plan (B): cancelling a draft freezes its rules too; the reason is kept and audited.
    [Fact]
    public async Task Cancelling_needs_a_reason_keeps_it_freezes_a_draft_s_rules_and_happens_once()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, Edition2027());
        var editionId = IdOf(edition);

        using var noReason = await owner.PostAsJsonAsync(CancelPath(league, editionId), new { reason = "  " }, Ct);
        await noReason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");

        var cancelled = await CancelEditionAsync(owner, league, editionId, " Season moved to 2028 ");
        using var again = await owner.PostAsJsonAsync(CancelPath(league, editionId), new { reason = "Again" }, Ct);

        cancelled.GetProperty("status").GetString().ShouldBe("CANCELLED");
        cancelled.GetProperty("rules").GetProperty("currentVersion").GetInt32().ShouldBe(1);
        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await using (var scope = ScopeFor(App.Services, kmsa, out var context))
        {
            (await context.Set<EditionStatusChange>().Where(c => c.EditionId == editionId && c.ToStatus == EditionStatus.Cancelled)
                    .Select(c => c.Reason).SingleAsync(Ct))
                .ShouldBe("Season moved to 2028");
        }

        // S10 D3: published once, after the freeze and for the same aggregate, so it is delivered after it; the refused
        // cancels (no reason, already cancelled) published nothing.
        var events = await EditionEventsAsync(kmsa);
        events.Select(e => e.EventName).ShouldBe(["EditionRulesFrozen", "EditionCancelled"]);
        events.ShouldAllBe(e => e.AggregateId == editionId);
        JsonSerializer.Deserialize<EditionCancelled.V1>(events[1].Payload, MessageSerialization.Options)
            .ShouldBe(new EditionCancelled.V1(kmsa, league, editionId, TestClock.Start));
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "edition.cancel" && e.Outcome == AuditOutcome.Success);
        (entry.EntityId, entry.Reason).ShouldBe((editionId, "Season moved to 2028"));
    }

    // S10 D3: from a status whose rules are frozen already, only the cancelling is published.
    [Fact]
    public async Task Cancelling_an_open_edition_publishes_it_without_a_second_freeze()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var editionId = IdOf(await CreateEditionAsync(owner, league, RegistrationEdition()));
        using var opened = await owner.PostAsync(OpenRegistrationPath(league, editionId), null, Ct);
        opened.StatusCode.ShouldBe(HttpStatusCode.OK);

        await CancelEditionAsync(owner, league, editionId, "Season moved to 2028");

        (await EditionEventsAsync(kmsa)).Select(e => e.EventName).ShouldBe(["EditionRulesFrozen", "EditionCancelled"]);
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_an_archived_competition_s_edition_does_not_move()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        using var request = new HttpRequestMessage(HttpMethod.Post, OpenRegistrationPath(league, IdOf(edition)));
        request.Headers.IfMatch.Add(new($"\"{edition.GetProperty("version").GetUInt32() + 1}\""));

        using var stale = await owner.SendAsync(request, Ct);
        using var staleBody = await owner.PostAsJsonAsync(
            CancelPath(league, IdOf(edition)), new { reason = "Not held", version = edition.GetProperty("version").GetUInt32() + 1 }, Ct);
        await stale.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_CONCURRENCY_CONFLICT");
        await staleBody.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_CONCURRENCY_CONFLICT");

        await MoveCompetitionAsync(owner, league, "ARCHIVED", "No season this year");
        using var archived = await owner.PostAsync(OpenRegistrationPath(league, IdOf(edition)), null, Ct);
        await archived.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
        (await owner.ReadJsonAsync(EditionPath(league, IdOf(edition)), Ct)).GetProperty("status").GetString().ShouldBe("DRAFT");
        (await EditionEventsAsync(kmsa)).ShouldBeEmpty();
    }

    // D15: another competition's edition is not found on every move.
    [Fact]
    public async Task Another_competition_s_edition_is_not_found()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Under-17 Cup");
        var cupEdition = await CreateEditionAsync(owner, cup, RegistrationEdition());

        using var open = await owner.PostAsync(OpenRegistrationPath(league, IdOf(cupEdition)), null, Ct);
        using var cancel = await owner.PostAsJsonAsync(CancelPath(league, IdOf(cupEdition)), new { reason = "Not held" }, Ct);

        await open.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        await cancel.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
    }

    // D14: the tenant's administrators and the competition manager move editions; readers don't.
    [Theory]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.CompetitionManager, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Roles_move_editions_as_granted(string role, bool allowed)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var registration = await CreateEditionAsync(owner, league, RegistrationEdition());
        var other = await CreateEditionAsync(owner, league, Edition2027("2028"));
        var client = await MemberAsync(kmsa, "kmsa", role);

        using var open = await client.PostAsync(OpenRegistrationPath(league, IdOf(registration)), null, Ct);
        using var close = await client.PostAsync(CloseRegistrationPath(league, IdOf(registration)), null, Ct);
        using var cancel = await client.PostAsJsonAsync(CancelPath(league, IdOf(other)), new { reason = "Not held" }, Ct);

        foreach (var response in new[] { open, close, cancel })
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

    // D14, D17: a competition manager at one competition moves its editions only.
    [Fact]
    public async Task A_competition_manager_moves_only_their_own_competition_s_editions()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Under-17 Cup");
        var own = await CreateEditionAsync(owner, league, RegistrationEdition());
        var other = await CreateEditionAsync(owner, cup, RegistrationEdition());
        var manager = await CreateMemberAsync(
            App.Services, kmsa, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, league));
        var client = App.ClientFor(manager.UserId, kmsa);

        using var openOwn = await client.PostAsync(OpenRegistrationPath(league, IdOf(own)), null, Ct);
        using var openOther = await client.PostAsync(OpenRegistrationPath(cup, IdOf(other)), null, Ct);
        using var cancelOther = await client.PostAsJsonAsync(CancelPath(cup, IdOf(other)), new { reason = "Not held" }, Ct);

        openOwn.StatusCode.ShouldBe(HttpStatusCode.OK, await openOwn.Content.ReadAsStringAsync(Ct));
        await openOther.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await cancelOther.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }
}
