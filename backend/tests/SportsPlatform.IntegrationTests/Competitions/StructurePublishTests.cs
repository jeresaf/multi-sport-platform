using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Publishing and reopening the structure (S09-T5b; D6, D13, D22): publish refuses a stale draw and, once done, a change
/// to the entrants leaves the structure as it is; publishing a direct-entry draft freezes its rules first; reopening takes
/// a reason; the structure's history; the refusals and who may publish.
/// </summary>
public sealed class StructurePublishTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly string[] _teams =
    [
        "Ntinda Swifts FC", "Kisaasi Kestrels FC", "Bukoto Comets FC", "Kansanga Harriers FC", "Nakawa Nomads FC",
    ];

    [Fact]
    public async Task A_change_to_the_entrants_after_a_draw_makes_publish_stale_and_after_publishing_changes_nothing()
    {
        var setup = await SetUpAsync(entrants: 4);
        var drawn = await DrawAsync(setup);
        var spare = (await TeamRequests.SaveTeamAsync(App.Services, setup.Tenant, _teams[4], Football)).Id;

        // A new entrant after the draw: publish refuses, says why, and changes nothing.
        var entered = IdOf(await EnterTeamAsync(setup.Owner, setup.League, setup.Edition, spare));
        var stale = await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { }, HttpStatusCode.Conflict, "STAGE_DRAW_STALE");
        stale.GetProperty("staleReasons").EnumerateArray().Select(r => r.GetString()).ShouldBe(["ENTRANTS_CHANGED"]);
        (await StructureAsync(setup)).GetProperty("status").GetString().ShouldBe("DRAFT");

        // A withdrawn drawn entrant is stale too; withdrawing the new one alone brings the drawn set back.
        await DecideAsync(setup.Owner, setup.League, setup.Edition, entered, "withdraw");
        await DecideAsync(setup.Owner, setup.League, setup.Edition, setup.Registrations[0], "withdraw");
        await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { }, HttpStatusCode.Conflict, "STAGE_DRAW_STALE");

        // Drawn again over the three left, it publishes.
        var redrawn = await DrawAsync(setup);
        redrawn.GetProperty("draw").GetProperty("id").GetGuid().ShouldNotBe(drawn.GetProperty("draw").GetProperty("id").GetGuid());
        var published = await PublishAsync(setup, new { drawId = redrawn.GetProperty("draw").GetProperty("id").GetGuid() });
        published.GetProperty("status").GetString().ShouldBe("PUBLISHED");
        var drawId = published.GetProperty("draw").GetProperty("id").GetGuid();

        // After publishing, a withdrawal changes nothing: same draw, same pairings, never stale; the entrant shows its status.
        var withdrawn = setup.Registrations[1];
        await DecideAsync(setup.Owner, setup.League, setup.Edition, withdrawn, "withdraw");
        var after = await StructureAsync(setup);
        after.GetProperty("status").GetString().ShouldBe("PUBLISHED");
        after.GetProperty("stale").GetBoolean().ShouldBeFalse();
        after.GetProperty("staleReasons").GetArrayLength().ShouldBe(0);
        after.GetProperty("draw").GetProperty("id").GetGuid().ShouldBe(drawId);
        after.GetProperty("stages").GetRawText().Replace("\"WITHDRAWN\"", "\"APPROVED\"", StringComparison.Ordinal)
            .ShouldBe(published.GetProperty("stages").GetRawText());
        EntrantsOf(after).Where(e => e.GetProperty("registrationId").GetGuid() == withdrawn)
            .ShouldAllBe(e => e.GetProperty("status").GetString() == "WITHDRAWN");
        (await GetAsync(setup.Owner, EditionPath(setup.League, setup.Edition))).GetProperty("structure").GetProperty("stale")
            .GetBoolean().ShouldBeFalse();

        // So is a new entrant: still published, still the same draw.
        await EnterTeamAsync(setup.Owner, setup.League, setup.Edition, spare);
        (await StructureAsync(setup)).GetProperty("draw").GetProperty("id").GetGuid().ShouldBe(drawId);
    }

    [Fact]
    public async Task Publishing_a_direct_entry_draft_freezes_its_rules_and_publishes_both_events_in_order()
    {
        var setup = await SetUpAsync(entrants: 4);
        var drawId = (await DrawAsync(setup)).GetProperty("draw").GetProperty("id").GetGuid();

        // No body at all: drawId is optional.
        using (var bodyless = await setup.Owner.PostAsync(PublishPath(setup), null, Ct))
        {
            bodyless.StatusCode.ShouldBe(HttpStatusCode.OK, await bodyless.Content.ReadAsStringAsync(Ct));
        }

        var edition = await GetAsync(setup.Owner, EditionPath(setup.League, setup.Edition));
        edition.GetProperty("status").GetString().ShouldBe("DRAFT");
        edition.GetProperty("structure").GetProperty("status").GetString().ShouldBe("PUBLISHED");
        var rules = await GetAsync(setup.Owner, EditionRulesPath(setup.League, setup.Edition));
        rules.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem().GetProperty("version").GetInt32().ShouldBe(1);

        var events = await EventsAsync(setup.Tenant);
        events.Select(m => m.EventName).ShouldBe(["EditionRulesFrozen", "StageStructurePublished"]);
        var payload = JsonSerializer.Deserialize<StageStructurePublished.V1>(events[1].Payload, MessageSerialization.Options)!;
        (payload.TenantId, payload.CompetitionId, payload.EditionId, payload.DrawId, payload.RulesVersion)
            .ShouldBe((setup.Tenant, setup.League, setup.Edition, drawId, 1));
        payload.OutputHash.ShouldBe((await StructureAsync(setup)).GetProperty("draw").GetProperty("outputHash").GetString());

        // The draft's rules are frozen now: only an amendment changes them, and publishing again is refused.
        var body = Edition2027();
        ((Dictionary<string, object?>)((Dictionary<string, object?>)body["rules"]!)["overrides"]!)["lineup.bench_max"] = 9;
        using (var update = await setup.Owner.PutAsJsonAsync(EditionPath(setup.League, setup.Edition), body, Ct))
        {
            await update.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_RULES_FROZEN");
        }

        await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { }, HttpStatusCode.Conflict, "STAGE_STRUCTURE_STATUS_INVALID");
        (await HistoryAsync(setup)).ShouldBe(
        [
            (StructureStatus.None, StructureStatus.Draft, drawId, null),
            (StructureStatus.Draft, StructureStatus.Published, drawId, null),
        ]);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "stage.publish" && e.Outcome == AuditOutcome.Success).ShouldHaveSingleItem();
        audit.EntityId.ShouldBe(setup.Edition);
    }

    [Fact]
    public async Task Publish_needs_a_draw_and_the_current_one_when_named()
    {
        var setup = await SetUpAsync(entrants: 2);
        await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { }, HttpStatusCode.Conflict, "STAGE_STRUCTURE_STATUS_INVALID");
        var first = (await DrawAsync(setup)).GetProperty("draw").GetProperty("id").GetGuid();
        await DrawAsync(setup);

        await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { drawId = first }, HttpStatusCode.Conflict, "STAGE_DRAW_NOT_CURRENT");
        await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { drawId = "x" }, HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");

        // A change to the draft's format parameters since the draw is stale too.
        var body = Edition2027();
        var format = (Dictionary<string, object?>)((Dictionary<string, object?>)body["rules"]!)["format"]!;
        ((Dictionary<string, object?>)format["parameters"]!)["cycles"] = 1;
        using (var update = await setup.Owner.PutAsJsonAsync(EditionPath(setup.League, setup.Edition), body, Ct))
        {
            update.StatusCode.ShouldBe(HttpStatusCode.OK, await update.Content.ReadAsStringAsync(Ct));
        }

        var stale = await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { }, HttpStatusCode.Conflict, "STAGE_DRAW_STALE");
        stale.GetProperty("staleReasons").EnumerateArray().Select(r => r.GetString()).ShouldBe(["RULES_CHANGED"]);

        (await StructureAsync(setup)).GetProperty("status").GetString().ShouldBe("DRAFT");
        (await EventsAsync(setup.Tenant)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Reopening_takes_a_reason_keeps_the_rules_frozen_and_lets_the_draw_run_again()
    {
        var setup = await SetUpAsync(entrants: 4);
        var drawId = (await DrawAsync(setup)).GetProperty("draw").GetProperty("id").GetGuid();
        await ShouldRefuseAsync(
            setup.Owner, ReopenPath(setup), new { reason = "Board decision" }, HttpStatusCode.Conflict, "STAGE_STRUCTURE_STATUS_INVALID");
        await PublishAsync(setup, new { });
        await ShouldRefuseAsync(setup.Owner, ReopenPath(setup), new { }, HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED");
        await ShouldRefuseAsync(setup.Owner, DrawPath(setup), new { }, HttpStatusCode.Conflict, "STAGE_STRUCTURE_STATUS_INVALID");

        var reopened = await PostOkAsync(setup.Owner, ReopenPath(setup), new { reason = "Board decision, 12 January" });

        reopened.GetProperty("status").GetString().ShouldBe("DRAFT");
        reopened.GetProperty("draw").GetProperty("id").GetGuid().ShouldBe(drawId);
        (await GetAsync(setup.Owner, EditionRulesPath(setup.League, setup.Edition))).GetProperty("versions").GetArrayLength().ShouldBe(1);
        var again = (await DrawAsync(setup)).GetProperty("draw").GetProperty("id").GetGuid();
        await PublishAsync(setup, new { drawId = again });

        (await HistoryAsync(setup)).ShouldBe(
        [
            (StructureStatus.None, StructureStatus.Draft, drawId, null),
            (StructureStatus.Draft, StructureStatus.Published, drawId, null),
            (StructureStatus.Published, StructureStatus.Draft, drawId, "Board decision, 12 January"),
            (StructureStatus.Draft, StructureStatus.Draft, again, null),
            (StructureStatus.Draft, StructureStatus.Published, again, null),
        ]);
        (await EventsAsync(setup.Tenant)).Select(m => m.EventName)
            .ShouldBe(["EditionRulesFrozen", "StageStructurePublished", "StageStructurePublished"]);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "stage.reopen" && e.Outcome == AuditOutcome.Success)
            .ShouldHaveSingleItem().Reason.ShouldBe("Board decision, 12 January");
    }

    [Fact]
    public async Task Publish_and_reopen_are_refused_for_a_cancelled_edition_an_archived_competition_and_another_competition_s_edition()
    {
        var setup = await SetUpAsync(entrants: 2);
        await DrawAsync(setup);
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        await ShouldRefuseAsync(
            setup.Owner, $"{EditionPath(other, setup.Edition)}/structure/publish", new { }, HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        await ShouldRefuseAsync(
            setup.Owner, $"{EditionPath(other, setup.Edition)}/structure/reopen", new { reason = "Board decision" }, HttpStatusCode.NotFound,
            "EDITION_NOT_FOUND");

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { }, HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await PublishAsync(setup, new { });
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await ShouldRefuseAsync(setup.Owner, ReopenPath(setup), new { reason = "Board decision" }, HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");

        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await ShouldRefuseAsync(setup.Owner, ReopenPath(setup), new { reason = "Board decision" }, HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await ShouldRefuseAsync(setup.Owner, PublishPath(setup), new { }, HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
    }

    [Fact]
    public async Task A_competition_manager_publishes_and_reopens_their_competition_alone_and_a_viewer_neither()
    {
        var setup = await SetUpAsync(entrants: 2);
        await DrawAsync(setup);
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        var own = await CreateMemberAsync(
            App.Services, setup.Tenant, "moses.okello@kmsa.example", Ct,
            (IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League));
        var elsewhere = await CreateMemberAsync(
            App.Services, setup.Tenant, "grace.atim@kmsa.example", Ct,
            (IdentityRoles.CompetitionManager, AssignmentScope.Competition, other));
        using var manager = App.ClientFor(own.UserId, setup.Tenant);
        using var stranger = App.ClientFor(elsewhere.UserId, setup.Tenant);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);

        foreach (var refused in new[] { stranger, viewer })
        {
            await ShouldRefuseAsync(refused, PublishPath(setup), new { }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await ShouldRefuseAsync(refused, ReopenPath(setup), new { reason = "Board decision" }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        (await PostOkAsync(manager, PublishPath(setup), new { })).GetProperty("status").GetString().ShouldBe("PUBLISHED");
        (await PostOkAsync(manager, ReopenPath(setup), new { reason = "Board decision" })).GetProperty("status").GetString().ShouldBe("DRAFT");
    }

    private static string StructurePath(Setup setup) => $"{EditionPath(setup.League, setup.Edition)}/structure";

    private static string DrawPath(Setup setup) => $"{StructurePath(setup)}/draw";

    private static string PublishPath(Setup setup) => $"{StructurePath(setup)}/publish";

    private static string ReopenPath(Setup setup) => $"{StructurePath(setup)}/reopen";

    private static IEnumerable<JsonElement> EntrantsOf(JsonElement structure) =>
        structure.GetProperty("stages").EnumerateArray()
            .SelectMany(s => s.GetProperty("rounds").EnumerateArray())
            .SelectMany(r => r.GetProperty("pairings").EnumerateArray())
            .SelectMany(p => new[] { p.GetProperty("home"), p.GetProperty("away") })
            .Where(side => side.GetProperty("entrant").ValueKind == JsonValueKind.Object)
            .Select(side => side.GetProperty("entrant"));

    /// <summary>A tenant with football, a league with a direct-entry 2027 edition (a double round robin) and <paramref name="entrants"/> teams entered.</summary>
    private async Task<Setup> SetUpAsync(int entrants)
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = IdOf(await CreateEditionAsync(owner, league, Edition2027()));
        var registrations = new List<Guid>();
        for (var i = 0; i < entrants; i++)
        {
            var team = (await TeamRequests.SaveTeamAsync(App.Services, tenant, _teams[i], Football)).Id;
            registrations.Add(IdOf(await EnterTeamAsync(owner, league, edition, team)));
        }

        return new(tenant, owner, league, edition, registrations);
    }

    private static Task<JsonElement> StructureAsync(Setup setup) => GetAsync(setup.Owner, StructurePath(setup));

    private static Task<JsonElement> DrawAsync(Setup setup) => PostOkAsync(setup.Owner, DrawPath(setup), new { });

    private static Task<JsonElement> PublishAsync(Setup setup, object body) => PostOkAsync(setup.Owner, PublishPath(setup), body);

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<JsonElement> ShouldRefuseAsync(HttpClient client, string path, object body, HttpStatusCode status, string code)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        var problem = JsonSerializer.Deserialize<JsonElement>(text);
        problem.GetProperty("code").GetString().ShouldBe(code);
        return problem;
    }

    /// <summary>The tenant's rules and structure events in the Competitions outbox, in order.</summary>
    private async Task<List<OutboxMessage>> EventsAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.EventName == "EditionRulesFrozen" || m.EventName == "StageStructurePublished")
            .OrderBy(m => m.Sequence)
            .ToListAsync(Ct);
    }

    /// <summary>The edition's structure history, in order: from, to, draw, reason.</summary>
    private async Task<List<(StructureStatus, StructureStatus, Guid, string?)>> HistoryAsync(Setup setup)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
        var rows = await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<StructureStatusChange>().AsNoTracking()
            .Where(c => c.EditionId == setup.Edition)
            .OrderBy(c => c.Sequence)
            .ToListAsync(Ct);
        return [.. rows.Select(c => (c.FromStatus, c.ToStatus, c.DrawId, c.Reason))];
    }

    private sealed record Setup(Guid Tenant, HttpClient Owner, Guid League, Guid Edition, List<Guid> Registrations);
}
