using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Competitions;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>fixture.generate</c> (S10 D4–D6, D17): the drafts a published structure gives, its stored run, running it again, a
/// replaced draw, the refusals, two at once and who may run it.
/// </summary>
public sealed class GenerateFixturesTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly string[] _teams =
    [
        "Ntinda Swifts FC", "Kisaasi Kestrels FC", "Bukoto Comets FC", "Kansanga Harriers FC", "Nakawa Nomads FC",
        "Kireka Kingfishers FC",
    ];

    [Fact]
    public async Task Six_entrants_in_a_double_round_robin_give_30_drafts_in_ten_rounds_once()
    {
        var setup = await SetUpAsync(entrants: 6);
        await PublishAsync(setup);
        var structure = await StructureAsync(setup);

        var answer = await GenerateAsync(setup);

        ShouldAnswer(answer, structure.DrawId, created: 30, removedGenerated: 0, removedManual: 0);
        var contests = await ContestsAsync(setup.Tenant);
        contests.Count.ShouldBe(30);
        contests.GroupBy(c => c.RoundNumber).Select(g => (g.Key, Count: g.Count())).OrderBy(g => g.Key)
            .ShouldBe(Enumerable.Range(1, 10).Select(round => (round, 3)));
        contests.ShouldAllBe(c => c.CompetitionId == setup.League && c.EditionId == setup.Edition && c.Variant == Football
            && c.DrawId == structure.DrawId && c.Source == ContestSource.Generated && c.StagePosition == 1
            && c.Publication == FixturePublication.Draft && c.Status == ContestStatus.NotStarted && c.StartsAt == null && c.VenueId == null);

        // Each contest is its pairing's: the same place, codes and sides.
        var pairings = structure.Stages[0].Rounds
            .SelectMany(round => round.Pairings.Select((pairing, index) => (Round: round, Pairing: pairing, Sequence: index + 1)))
            .ToDictionary(p => p.Pairing.PairingId);
        foreach (var contest in contests)
        {
            var (round, pairing, sequence) = pairings[contest.PairingId!.Value];
            (contest.RoundId, contest.RoundCode, contest.PairingCode, contest.Sequence).ShouldBe((round.RoundId, round.Code, pairing.Code, sequence));
            SideOf(contest, ContestSide.Home).ShouldBe((ParticipantKind.Entrant, pairing.Home.RegistrationId, pairing.Home.TeamId, null));
            SideOf(contest, ContestSide.Away).ShouldBe((ParticipantKind.Entrant, pairing.Away.RegistrationId, pairing.Away.TeamId, null));
        }

        // The run's hash is what mapping the structure again gives (D5).
        var run = (await RunsAsync(setup.Tenant)).ShouldHaveSingleItem();
        (run.EditionId, run.DrawId, run.DrawOutputHash, run.RulesVersion, run.ContestsCreated, run.DraftsRemoved)
            .ShouldBe((setup.Edition, structure.DrawId, structure.OutputHash, 1, 30, 0));
        run.OutputHash.ShouldBe(FixturePlan.Of(await StructureAsync(setup)).OutputHash);

        // Again: nothing to create, no second run.
        ShouldAnswer(await GenerateAsync(setup), structure.DrawId, created: 0, removedGenerated: 0, removedManual: 0);
        (await ContestsAsync(setup.Tenant)).Select(c => c.Id).ShouldBe(contests.Select(c => c.Id));
        (await RunsAsync(setup.Tenant)).Count.ShouldBe(1);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "fixture.generate" && e.Outcome == AuditOutcome.Success).ToList();
        audit.Count.ShouldBe(2);
        audit.ShouldAllBe(e => e.EntityId == setup.Edition);
    }

    [Fact]
    public async Task A_five_entrant_knockout_gives_a_contest_per_pairing_that_isn_t_a_bye_with_slots_for_unknown_winners()
    {
        var setup = await SetUpAsync(entrants: 5, knockout: true);
        var r = setup.Registrations;
        await PublishAsync(setup, new { order = new Guid?[] { r[0], null, r[1], null, r[2], null, r[3], r[4] } });

        ShouldAnswer(await GenerateAsync(setup), (await StructureAsync(setup)).DrawId, created: 4, removedGenerated: 0, removedManual: 0);

        var contests = await ContestsAsync(setup.Tenant);
        contests.Select(c => c.PairingCode).ShouldBe(["QUARTER_FINALS_4", "SEMI_FINALS_1", "SEMI_FINALS_2", "FINAL_1"]);
        SideOf(contests[0], ContestSide.Home).ShouldBe((ParticipantKind.Entrant, r[3], setup.Teams[3], null));
        SideOf(contests[1], ContestSide.Away).ShouldBe((ParticipantKind.Entrant, r[1], setup.Teams[1], null));
        SideOf(contests[2], ContestSide.Away).ShouldBe((ParticipantKind.WinnerOf, null, null, "QUARTER_FINALS_4"));
        SideOf(contests[3], ContestSide.Home).ShouldBe((ParticipantKind.WinnerOf, null, null, "SEMI_FINALS_1"));
    }

    [Fact]
    public async Task After_a_reopen_and_a_new_draw_generating_replaces_the_drafts()
    {
        var setup = await SetUpAsync(entrants: 4);
        await PublishAsync(setup);
        await GenerateAsync(setup);
        var first = await ContestsAsync(setup.Tenant);

        // One draft added by hand (D7 comes with T2b), counted apart when it goes.
        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"UPDATE operations.contests SET source = 'MANUAL' WHERE id = {first[0].Id}", Ct));
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        await RefusedAsync(setup, HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_NOT_PUBLISHED");
        (await ContestsAsync(setup.Tenant)).Count.ShouldBe(12);

        await PublishAsync(setup);
        var structure = await StructureAsync(setup);
        ShouldAnswer(await GenerateAsync(setup), structure.DrawId, created: 12, removedGenerated: 11, removedManual: 1);

        var second = await ContestsAsync(setup.Tenant);
        second.Count.ShouldBe(12);
        second.ShouldAllBe(c => c.DrawId == structure.DrawId && c.Participants.Count == 2);
        second.Select(c => c.Id).Intersect(first.Select(c => c.Id)).ShouldBeEmpty();
        (await RunsAsync(setup.Tenant)).Select(run => (run.ContestsCreated, run.DraftsRemoved)).ShouldBe([(12, 0), (12, 12)]);
    }

    // D4: an entrant removed after publication still has its contests (D16 decides them).
    [Fact]
    public async Task A_removed_entrant_s_pairings_still_get_their_contests()
    {
        var setup = await SetUpAsync(entrants: 4);
        await PublishAsync(setup);
        await DecideAsync(setup.Owner, setup.League, setup.Edition, setup.Registrations[0], "disqualify", "Fielded an unregistered player");

        ShouldAnswer(await GenerateAsync(setup), (await StructureAsync(setup)).DrawId, created: 12, removedGenerated: 0, removedManual: 0);

        var sides = (await ContestsAsync(setup.Tenant)).SelectMany(c => c.Participants).ToList();
        sides.Count(p => p.RegistrationId == setup.Registrations[0] && p.TeamId == setup.Teams[0]).ShouldBe(6);
    }

    // D4: whatever the contest's status, its pairing isn't generated again; a missing one is.
    [Fact]
    public async Task A_cancelled_contest_isn_t_made_again_and_published_contests_of_an_earlier_draw_stay()
    {
        var setup = await SetUpAsync(entrants: 4);
        await PublishAsync(setup);
        await GenerateAsync(setup);
        var contests = await ContestsAsync(setup.Tenant);
        await ExecuteAsync(setup.Tenant, async context =>
        {
            // Published and cancelled as T3 will do it.
            await context.Database.ExecuteSqlAsync(
                $"""
                 UPDATE operations.contests SET publication = 'PUBLISHED', status = 'CANCELLED', published_at = now(), starts_at = now(),
                   planned_end_at = now(), time_zone = 'Africa/Kampala', local_date = '2027-02-06', schedule_version = 1
                 WHERE id = {contests[0].Id}
                 """,
                Ct);
            await context.Set<Contest>().Where(c => c.Id == contests[1].Id).ExecuteDeleteAsync(Ct);
        });

        ShouldAnswer(await GenerateAsync(setup), contests[0].DrawId, created: 1, removedGenerated: 0, removedManual: 0);
        (await ContestsAsync(setup.Tenant)).Select(c => c.PairingId).ShouldBe(contests.Select(c => c.PairingId), ignoreOrder: true);

        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        await PublishAsync(setup);
        ShouldAnswer(await GenerateAsync(setup), (await StructureAsync(setup)).DrawId, created: 12, removedGenerated: 11, removedManual: 0);
        (await ContestsAsync(setup.Tenant)).ShouldContain(c => c.Id == contests[0].Id);
    }

    [Fact]
    public async Task Generating_is_refused_without_a_published_structure_for_a_cancelled_edition_and_an_archived_competition()
    {
        var setup = await SetUpAsync(entrants: 2);
        await RefusedAsync(setup, HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_NOT_PUBLISHED");
        await PublishAsync(setup);

        // The route's IDs must belong together, and to the tenant.
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        await RefusedAsync(setup with { League = other }, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        await RefusedAsync(setup with { Edition = Guid.CreateVersion7() }, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await RefusedAsync(setup with { Owner = stranger }, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(setup, HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await RefusedAsync(setup, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");

        (await ContestsAsync(setup.Tenant)).ShouldBeEmpty();
        (await RunsAsync(setup.Tenant)).ShouldBeEmpty();
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Count(e => e.ActionCode == "fixture.generate" && e.Outcome != AuditOutcome.Success && e.EntityId == setup.Edition)
            .ShouldBe(5, "every refusal but the unknown edition's");
    }

    // D17: the second waits for the first, then finds nothing left to create.
    [Fact]
    public async Task Two_generates_at_once_create_each_contest_once()
    {
        var setup = await SetUpAsync(entrants: 4);
        await PublishAsync(setup);

        var answers = await Task.WhenAll(GenerateAsync(setup), GenerateAsync(setup));

        answers.Select(a => a.GetProperty("created").GetInt32()).Order().ShouldBe([0, 12]);
        (await ContestsAsync(setup.Tenant)).Count.ShouldBe(12);
        (await RunsAsync(setup.Tenant)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_competition_manager_generates_their_competition_s_fixtures_alone_and_a_viewer_none()
    {
        var setup = await SetUpAsync(entrants: 2);
        await PublishAsync(setup);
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

        await RefusedAsync(setup with { Owner = stranger }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(setup with { Owner = viewer }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        (await GenerateAsync(setup with { Owner = manager })).GetProperty("created").GetInt32().ShouldBe(2);
    }

    private static string StructurePath(Setup setup) => $"{EditionPath(setup.League, setup.Edition)}/structure";

    private static string GeneratePath(Setup setup) => $"{EditionPath(setup.League, setup.Edition)}/fixtures/generate";

    private static Task<JsonElement> GenerateAsync(Setup setup) => PostOkAsync(setup.Owner, GeneratePath(setup), null);

    private static async Task RefusedAsync(Setup setup, HttpStatusCode status, string code)
    {
        using var response = await setup.Owner.PostAsync(GeneratePath(setup), null, Ct);
        await response.ShouldBeProblemAsync(status, code);
    }

    private static void ShouldAnswer(JsonElement answer, Guid drawId, int created, int removedGenerated, int removedManual) =>
        (answer.GetProperty("drawId").GetGuid(), answer.GetProperty("created").GetInt32(),
                answer.GetProperty("removedGenerated").GetInt32(), answer.GetProperty("removedManual").GetInt32())
            .ShouldBe((drawId, created, removedGenerated, removedManual));

    private static (ParticipantKind Kind, Guid? Registration, Guid? Team, string? Pairing) SideOf(Contest contest, ContestSide side)
    {
        var participant = contest.Participants.Single(p => p.Side == side);
        return (participant.Kind, participant.RegistrationId, participant.TeamId, participant.SourcePairingCode);
    }

    /// <summary>Draws and publishes the edition's structure.</summary>
    private static async Task PublishAsync(Setup setup, object? draw = null)
    {
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/draw", draw ?? new { });
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/publish", new { });
    }

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object? body)
    {
        using var response = body is null ? await client.PostAsync(path, null, Ct) : await client.PostAsJsonAsync(path, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>
    /// A tenant with football, a league with a direct-entry 2027 edition (a double round robin, or a knockout drawn by hand)
    /// and <paramref name="entrants"/> teams entered.
    /// </summary>
    private async Task<Setup> SetUpAsync(int entrants, bool knockout = false)
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        if (knockout)
        {
            var rules = (Dictionary<string, object?>)body["rules"]!;
            rules["template"] = new Dictionary<string, object?> { ["code"] = "FOOTBALL_CUP" };
            rules["format"] = new Dictionary<string, object?>
            {
                ["code"] = "KNOCKOUT",
                ["parameters"] = new Dictionary<string, object?> { ["seeding"] = "MANUAL" },
            };
            rules["overrides"] = new Dictionary<string, object?>();
        }

        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        var (teams, registrations) = (new List<Guid>(), new List<Guid>());
        foreach (var name in _teams.Take(entrants))
        {
            teams.Add((await TeamRequests.SaveTeamAsync(App.Services, tenant, name, Football)).Id);
            registrations.Add(IdOf(await EnterTeamAsync(owner, league, edition, teams[^1])));
        }

        return new(tenant, owner, league, edition, teams, registrations);
    }

    private async Task<PublishedStructureView> StructureAsync(Setup setup)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
        var edition = await scope.ServiceProvider.GetRequiredService<ICompetitionStructure>().GetAsync(setup.Edition, Ct);
        return edition.ShouldNotBeNull().Structure.ShouldNotBeNull();
    }

    private async Task ExecuteAsync(Guid tenantId, Func<MatchOperationsDbContext, Task> change)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        await change(scope.ServiceProvider.GetRequiredService<MatchOperationsDbContext>());
    }

    private async Task<List<Contest>> ContestsAsync(Guid tenantId)
    {
        List<Contest> contests = [];
        await ExecuteAsync(tenantId, async context => contests = await context.Set<Contest>().AsNoTracking()
            .Include(c => c.Participants)
            .OrderBy(c => c.StagePosition).ThenBy(c => c.RoundNumber).ThenBy(c => c.Sequence)
            .ToListAsync(Ct));
        return contests;
    }

    private async Task<List<FixtureGenerationRun>> RunsAsync(Guid tenantId)
    {
        List<FixtureGenerationRun> runs = [];
        await ExecuteAsync(tenantId, async context => runs = await context.Set<FixtureGenerationRun>().AsNoTracking()
            .OrderBy(run => run.Id)
            .ToListAsync(Ct));
        return runs;
    }

    private sealed record Setup(Guid Tenant, HttpClient Owner, Guid League, Guid Edition, List<Guid> Teams, List<Guid> Registrations);
}
