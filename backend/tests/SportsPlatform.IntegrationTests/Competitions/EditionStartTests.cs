using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// <c>edition.start</c> (S09-T5b; D4): it needs two approved entrants and the published structure, starts a direct-entry
/// edition from <c>DRAFT</c> and one teams register for once registration is closed, and who may start.
/// </summary>
public sealed class EditionStartTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly string[] _teams = ["Ntinda Swifts FC", "Kisaasi Kestrels FC", "Bukoto Comets FC"];

    [Fact]
    public async Task Start_needs_the_published_structure_and_two_entrants()
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = IdOf(await CreateEditionAsync(owner, league, Edition2027()));
        await EnterTeamAsync(owner, league, edition, await TeamAsync(tenant, 0));

        var missing = await ShouldRefuseAsync(owner, StartPath(league, edition), new { }, HttpStatusCode.UnprocessableEntity, "EDITION_NOT_READY");
        missing.GetProperty("missing").EnumerateArray().Select(m => m.GetString()).ShouldBe(["ENTRANTS", "STRUCTURE"]);

        var second = IdOf(await EnterTeamAsync(owner, league, edition, await TeamAsync(tenant, 1)));
        await PostOkAsync(owner, $"{StructurePath(league, edition)}/draw", new { });
        missing = await ShouldRefuseAsync(owner, StartPath(league, edition), new { }, HttpStatusCode.UnprocessableEntity, "EDITION_NOT_READY");
        missing.GetProperty("missing").EnumerateArray().Select(m => m.GetString()).ShouldBe(["STRUCTURE"]);

        // Published, then an entrant withdrawn: the structure stays, but one entrant is too few.
        await PostOkAsync(owner, $"{StructurePath(league, edition)}/publish", new { });
        await DecideAsync(owner, league, edition, second, "withdraw");
        missing = await ShouldRefuseAsync(owner, StartPath(league, edition), new { }, HttpStatusCode.UnprocessableEntity, "EDITION_NOT_READY");
        missing.GetProperty("missing").EnumerateArray().Select(m => m.GetString()).ShouldBe(["ENTRANTS"]);
        (await GetAsync(owner, EditionPath(league, edition))).GetProperty("status").GetString().ShouldBe("DRAFT");

        await EnterTeamAsync(owner, league, edition, await TeamAsync(tenant, 2));
        using var bodyless = await owner.PostAsync(StartPath(league, edition), null, Ct);
        bodyless.StatusCode.ShouldBe(HttpStatusCode.OK, await bodyless.Content.ReadAsStringAsync(Ct));
        var started = await bodyless.Content.ReadFromJsonAsync<JsonElement>(Ct);

        started.GetProperty("status").GetString().ShouldBe("IN_PROGRESS");
        (await GetAsync(owner, EditionRulesPath(league, edition))).GetProperty("versions").GetArrayLength()
            .ShouldBe(1, "publishing froze the rules; starting adds no version");
        await ShouldRefuseAsync(owner, StartPath(league, edition), new { }, HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "edition.start").ToList();
        audit.Count(e => e.Outcome == AuditOutcome.Success).ShouldBe(1);
        audit.ShouldAllBe(e => e.EntityId == edition);
    }

    [Fact]
    public async Task An_edition_teams_register_for_starts_once_registration_is_closed_and_checks_its_version()
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = IdOf(await CreateEditionAsync(owner, league, RegistrationEdition()));
        await ShouldRefuseAsync(owner, StartPath(league, edition), new { }, HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await OpenRegistrationAsync(owner, league, edition);
        await AmendRulesAsync(owner, league, edition, benchMax: 9, "Board decision, 12 January");
        foreach (var i in new[] { 0, 1 })
        {
            await EnterTeamAsync(owner, league, edition, await TeamAsync(tenant, i));
        }

        await PostOkAsync(owner, $"{StructurePath(league, edition)}/draw", new { });
        await PostOkAsync(owner, $"{StructurePath(league, edition)}/publish", new { });

        // The rules froze when registration opened: publishing adds no version and names the current one, the amendment's.
        (await GetAsync(owner, EditionRulesPath(league, edition))).GetProperty("versions").GetArrayLength().ShouldBe(2);
        (await RulesEventsAsync(tenant)).Count.ShouldBe(2);
        var published = (await StructureEventsAsync(tenant)).ShouldHaveSingleItem();
        JsonSerializer.Deserialize<StageStructurePublished.V1>(published.Payload, MessageSerialization.Options)!.RulesVersion.ShouldBe(2);
        await ShouldRefuseAsync(owner, StartPath(league, edition), new { }, HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        var closed = await PostOkAsync(owner, CloseRegistrationPath(league, edition), new { });
        var version = closed.GetProperty("version").GetUInt32();

        await ShouldRefuseAsync(owner, StartPath(league, edition), new { version = version + 1 }, HttpStatusCode.Conflict, "EDITION_CONCURRENCY_CONFLICT");
        var started = await PostOkAsync(owner, StartPath(league, edition), new { version });

        started.GetProperty("status").GetString().ShouldBe("IN_PROGRESS");
    }

    [Fact]
    public async Task A_competition_manager_starts_their_competition_s_edition_alone_and_a_viewer_can_t()
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var other = await LeagueAsync(owner, "Metro Women's League");
        var edition = IdOf(await CreateEditionAsync(owner, league, Edition2027()));
        foreach (var i in new[] { 0, 1 })
        {
            await EnterTeamAsync(owner, league, edition, await TeamAsync(tenant, i));
        }

        await PostOkAsync(owner, $"{StructurePath(league, edition)}/draw", new { });
        await PostOkAsync(owner, $"{StructurePath(league, edition)}/publish", new { });
        var own = await CreateMemberAsync(
            App.Services, tenant, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, league));
        var elsewhere = await CreateMemberAsync(
            App.Services, tenant, "grace.atim@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, other));
        using var manager = App.ClientFor(own.UserId, tenant);
        using var stranger = App.ClientFor(elsewhere.UserId, tenant);
        var viewer = await MemberAsync(tenant, "kmsa", IdentityRoles.Viewer);

        await ShouldRefuseAsync(stranger, StartPath(league, edition), new { }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await ShouldRefuseAsync(viewer, StartPath(league, edition), new { }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await ShouldRefuseAsync(owner, StartPath(other, edition), new { }, HttpStatusCode.NotFound, "EDITION_NOT_FOUND");

        (await PostOkAsync(manager, StartPath(league, edition), new { })).GetProperty("status").GetString().ShouldBe("IN_PROGRESS");
    }

    private async Task<List<OutboxMessage>> StructureEventsAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.EventName == "StageStructurePublished")
            .ToListAsync(Ct);
    }

    private static string StartPath(Guid league, Guid edition) => $"{EditionPath(league, edition)}/start";

    private static string StructurePath(Guid league, Guid edition) => $"{EditionPath(league, edition)}/structure";

    private async Task<Guid> TeamAsync(Guid tenant, int index) =>
        (await TeamRequests.SaveTeamAsync(App.Services, tenant, _teams[index], Football)).Id;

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
}
