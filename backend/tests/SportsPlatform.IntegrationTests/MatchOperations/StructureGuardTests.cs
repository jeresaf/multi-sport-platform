using System.Net;
using System.Net.Http.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.TeamOperations;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary><c>stage.reopen</c> against the edition's fixtures (S10 D15): refused while a published one stands, and its races.</summary>
public sealed class StructureGuardTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private static readonly object _reopen = new { reason = "Board decision" };

    [Fact]
    public async Task The_structure_reopens_only_once_every_published_fixture_is_cancelled()
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        var other = await SecondEditionAsync(setup);
        await MoveAsync(setup, contests[0].Id, "cancel");

        // One not yet played, then a postponed one, still stands.
        await RefusedAsync(setup);
        await MoveAsync(setup, contests[1].Id, "postpone");
        await RefusedAsync(setup);

        // Another edition's drafts, or this one's published fixtures, don't stop it.
        await PostOkAsync(other.Owner, ReopenPath(other), _reopen);

        await MoveAsync(setup, contests[1].Id, "cancel");
        await PostOkAsync(setup.Owner, ReopenPath(setup), _reopen);
        await PublishAsync(setup);
        (await GenerateAsync(setup)).GetProperty("created").GetInt32().ShouldBe(2);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "stage.reopen" && e.EntityId == setup.Edition)
            .Select(e => (e.Outcome, e.ErrorCode, e.Reason))
            .ShouldBe(
            [
                (AuditOutcome.Failure, "STAGE_STRUCTURE_IN_USE", "Board decision"),
                (AuditOutcome.Failure, "STAGE_STRUCTURE_IN_USE", "Board decision"),
                (AuditOutcome.Success, null, "Board decision"),
            ],
            ignoreOrder: true);
    }

    // S11 D15: a contest that has started is never cancelled, so whatever becomes of it, the structure stays.
    [Theory]
    [InlineData("LIVE")]
    [InlineData("ENDED")]
    [InlineData("ABANDONED")]
    public async Task The_structure_never_reopens_once_a_fixture_has_started(string status)
    {
        var setup = await PublishedAsync(entrants: 2);
        var contests = await ContestsAsync(setup.Tenant);
        await MoveAsync(setup, contests[0].Id, "cancel");
        await PublishContestAsync(setup, contests[1].Id, status);

        using var cancel = await setup.Owner.PostAsJsonAsync($"{FixturesPath(setup)}/{contests[1].Id}/cancel", _reopen, Ct);
        await cancel.ShouldBeProblemAsync(HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        await RefusedAsync(setup);
    }

    // Both wait on the same lock, so whichever runs second sees what the first committed.
    [Fact]
    public async Task A_publish_and_a_reopen_at_once_never_both_succeed()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));

        var answers = await MembershipRequests.AllUnderLockAsync(
            App.Services, setup.Tenant, $"operations.fixtures:{setup.Tenant}",
            () => setup.Owner.PostAsJsonAsync(PublishPath(setup), new { }, Ct),
            () => setup.Owner.PostAsJsonAsync(ReopenPath(setup), _reopen, Ct));

        var published = (await ContestsAsync(setup.Tenant)).Count(c => c.Publication == FixturePublication.Published);
        var status = (await setup.Owner.ReadJsonAsync(StructurePath(setup), Ct)).GetProperty("status").GetString();
        if (answers[0].StatusCode == HttpStatusCode.OK)
        {
            await answers[1].ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAGE_STRUCTURE_IN_USE");
            (published, status).ShouldBe((2, "PUBLISHED"));
        }
        else
        {
            await answers[0].ShouldBeProblemAsync(HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_CHANGED");
            answers[1].StatusCode.ShouldBe(HttpStatusCode.OK);
            (published, status).ShouldBe((0, "DRAFT"));
        }

        Array.ForEach(answers, a => a.Dispose());
    }

    // They hold different locks, and meet on the edition's row.
    [Fact]
    public async Task A_reopen_and_a_draw_at_once_run_one_after_the_other()
    {
        var setup = await GeneratedAsync(entrants: 4);
        var before = (await StructureAsync(setup)).DrawId;

        var answers = await Task.WhenAll(
            setup.Owner.PostAsJsonAsync(ReopenPath(setup), _reopen, Ct),
            setup.Owner.PostAsJsonAsync($"{StructurePath(setup)}/draw", new { }, Ct));

        answers[0].StatusCode.ShouldBe(HttpStatusCode.OK);
        var structure = await setup.Owner.ReadJsonAsync(StructurePath(setup), Ct);
        Text(structure, "status").ShouldBe("DRAFT");
        var drawn = Id(structure.GetProperty("draw")) != before;
        if (drawn)
        {
            answers[1].StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await answers[1].ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAGE_STRUCTURE_STATUS_INVALID");
        }

        Array.ForEach(answers, a => a.Dispose());
    }

    private static string ReopenPath(Setup setup) => $"{StructurePath(setup)}/reopen";

    private static async Task RefusedAsync(Setup setup)
    {
        using var response = await setup.Owner.PostAsJsonAsync(ReopenPath(setup), _reopen, Ct);
        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "STAGE_STRUCTURE_IN_USE");
        Text(await setup.Owner.ReadJsonAsync(StructurePath(setup), Ct), "status").ShouldBe("PUBLISHED");
    }

    private static async Task MoveAsync(Setup setup, Guid contestId, string move) =>
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{contestId}/{move}", new { reason = "The ground is flooded" });
}
