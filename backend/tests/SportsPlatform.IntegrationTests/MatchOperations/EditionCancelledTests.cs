using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Competitions;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// The consumer <c>operations.edition_cancelled</c> (S10 D16, Q89): a cancelled edition's published fixtures are cancelled as
/// the system and its drafts deleted, once, also when a publish runs at the same time and for editions cancelled before it.
/// </summary>
public sealed class EditionCancelledTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private const string _consumer = "operations.edition_cancelled";
    private const string _fixedReason = "The edition was cancelled.";

    private static readonly string[] _played = ["DELAYED", "LIVE", "INTERRUPTED", "SUSPENDED", "ENDED", "CLOSED", "ABANDONED"];

    private static readonly DateTimeOffset _longAgo = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Its_published_fixtures_are_cancelled_with_their_record_and_its_drafts_deleted_once()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        var (postponed, cancelled) = (contests[1].Id, contests[2].Id);
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{postponed}/postpone", new { reason = "Flooded" });
        await PostOkAsync(setup.Owner, $"{FixturesPath(setup)}/{cancelled}/cancel", new { reason = "Both clubs agreed" });
        await CreateAsync(setup, contests[0].RoundId, 0, 1);
        var other = await SecondEditionAsync(setup);
        var others = (await ContestsAsync(setup.Tenant)).Count(c => c.EditionId == other.Edition);

        // The consumer clears them in an archived competition too.
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);

        var after = await ContestsAsync(setup.Tenant);
        after.Count(c => c.EditionId == other.Edition && c.Publication == FixturePublication.Draft).ShouldBe(others);
        var mine = after.Where(c => c.EditionId == setup.Edition).ToList();
        mine.Select(c => c.Id).ShouldBe(contests.Select(c => c.Id), ignoreOrder: true);
        mine.ShouldAllBe(c => c.Status == ContestStatus.Cancelled);

        var changes = await StatusChangesAsync(setup.Tenant);
        changes.Count.ShouldBe(contests.Count + 1);
        changes.Single(c => c.ContestId == cancelled).Reason.ShouldBe("Both clubs agreed");
        var bySystem = changes.Where(c => c.ActorKind == ActorKind.System).ToList();
        bySystem.Select(c => c.ContestId).ShouldBe(contests.Select(c => c.Id).Where(id => id != cancelled), ignoreOrder: true);
        bySystem.ShouldAllBe(c => c.Reason == _fixedReason && c.PublicNote == null && c.ToStatus == ContestStatus.Cancelled);
        bySystem.Where(c => c.FromStatus == ContestStatus.Postponed).ShouldHaveSingleItem().ContestId.ShouldBe(postponed);

        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "contest.cancel" && e.ActorKind == ActorKind.System).ToList();
        entries.Select(e => e.EntityId).ShouldBe(bySystem.Select(c => (Guid?)c.ContestId), ignoreOrder: true);
        entries.ShouldAllBe(e =>
            e.TenantId == setup.Tenant && e.EntityType == "Contest" && e.Outcome == AuditOutcome.Success
            && e.Source == AuditSource.System && e.Reason == _fixedReason && e.CorrelationId != null);
        entries.ShouldAllBe(e => e.Metadata!.Contains(setup.Edition.ToString()));

        // An event for each: the postpone, the manager's cancel and the system's.
        (await StatusEventsAsync(setup.Tenant)).ShouldBe(changes.Count);

        // Delivered again, even without the inbox to stop it, it finds nothing to do.
        await ExecuteAsync(setup.Tenant, async context =>
            (await context.Set<InboxMessage>().Where(m => m.Consumer == _consumer).ExecuteDeleteAsync(Ct)).ShouldBe(1));
        await ResendAsync();
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        await ExecuteAsync(setup.Tenant, async context =>
            (await context.Set<InboxMessage>().CountAsync(m => m.Consumer == _consumer, Ct)).ShouldBe(1));
        (await StatusChangesAsync(setup.Tenant)).Count.ShouldBe(changes.Count);
        (await StatusEventsAsync(setup.Tenant)).ShouldBe(changes.Count);
    }

    // S11 D15: what is being played is abandoned; what is over, or was abandoned before, stays.
    [Fact]
    public async Task Its_fixtures_being_played_are_abandoned_and_those_over_stay()
    {
        var setup = await PublishedAsync(entrants: 4);
        var contests = await ContestsAsync(setup.Tenant);
        foreach (var (index, status) in _played.Index())
        {
            await PublishContestAsync(setup, contests[index].Id, status);
        }

        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);

        (await ContestsAsync(setup.Tenant)).Select(c => c.Status).ShouldBe(
        [
            ContestStatus.Cancelled, ContestStatus.Abandoned, ContestStatus.Abandoned, ContestStatus.Abandoned,
            ContestStatus.Ended, ContestStatus.Closed, ContestStatus.Abandoned, .. Enumerable.Repeat(ContestStatus.Cancelled, contests.Count - 7),
        ]);
        var changes = (await StatusChangesAsync(setup.Tenant)).Where(c => c.ToStatus == ContestStatus.Abandoned).ToList();
        changes.Select(c => (c.ContestId, c.FromStatus)).ShouldBe(
            [(contests[1].Id, ContestStatus.Live), (contests[2].Id, ContestStatus.Interrupted), (contests[3].Id, ContestStatus.Suspended)], ignoreOrder: true);
        changes.ShouldAllBe(c => c.ActorKind == ActorKind.System && c.Reason == _fixedReason && c.PublicNote == null);
        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "contest.abandon").ToList();
        entries.Select(e => e.EntityId).ShouldBe(changes.Select(c => (Guid?)c.ContestId), ignoreOrder: true);
        entries.ShouldAllBe(e => e.Source == AuditSource.System && e.Reason == _fixedReason && e.Outcome == AuditOutcome.Success);

        await ExecuteAsync(setup.Tenant, context => context.Set<InboxMessage>().Where(m => m.Consumer == _consumer).ExecuteDeleteAsync(Ct));
        await ResendAsync();
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await StatusChangesAsync(setup.Tenant)).Count(c => c.ToStatus == ContestStatus.Abandoned).ShouldBe(3);
    }

    // A publish that read the edition before it was cancelled holds the lock: the consumer waits, then sees what it published.
    [Fact]
    public async Task The_consumer_waits_for_a_publish_in_progress_and_cancels_what_it_published()
    {
        var setup = await GeneratedAsync(entrants: 2);
        await StartAsync(setup);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));

        await ExecuteAsync(setup.Tenant, async publishing =>
        {
            await using var transaction = await publishing.Database.BeginTransactionAsync(Ct);
            var key = $"operations.fixtures:{setup.Tenant}";
            await publishing.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", Ct);

            await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
            var delivery = AccountTestData.DeliverOutboxAsync(App.Services, Ct);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (await WaitingOnAdvisoryLocksAsync(publishing) == 0)
            {
                delivery.IsCompleted.ShouldBeFalse("The consumer finished without waiting for the lock.");
                DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The consumer never waited for the lock.");
                await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
            }

            foreach (var contest in await publishing.Set<Contest>().ToListAsync(Ct))
            {
                contest.Publish(SystemActor.Instance, _longAgo);
            }

            await publishing.SaveChangesAsync(Ct);
            await transaction.CommitAsync(Ct);
            await delivery;
        });

        var left = await ContestsAsync(setup.Tenant);
        left.Count.ShouldBe(2);
        left.ShouldAllBe(c => c.Status == ContestStatus.Cancelled);
    }

    // S11 D14: a start that read the edition before it was cancelled holds the contest's row: the consumer waits, then abandons it.
    [Fact]
    public async Task The_consumer_waits_for_a_start_in_progress_and_abandons_the_contest()
    {
        var setup = await PublishedAsync(entrants: 2);
        var id = (await ContestsAsync(setup.Tenant))[0].Id;

        await ExecuteAsync(setup.Tenant, async starting =>
        {
            await using var transaction = await starting.Database.BeginTransactionAsync(Ct);
            await starting.Database.ExecuteSqlAsync($"SELECT 1 FROM operations.contests WHERE id = {id} FOR UPDATE", Ct);
            var contest = await starting.Set<Contest>().SingleAsync(c => c.Id == id, Ct);

            await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
            var delivery = AccountTestData.DeliverOutboxAsync(App.Services, Ct);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (await WaitingOnRowsAsync(starting) == 0)
            {
                delivery.IsCompleted.ShouldBeFalse("The consumer finished without waiting for the contest's row.");
                DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The consumer never waited for the contest's row.");
                await starting.Database.ExecuteSqlAsync($"SELECT pg_stat_clear_snapshot()", Ct);
                await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
            }

            contest.Start(1, CoverageLevel.Basic, SystemActor.Instance, _longAgo);
            await starting.SaveChangesAsync(Ct);
            await transaction.CommitAsync(Ct);
            await delivery;
        });

        (await ContestsAsync(setup.Tenant)).Select(c => (c.Status, c.StartedAt)).ShouldBe([(ContestStatus.Abandoned, _longAgo), (ContestStatus.Cancelled, null)]);
        (await StatusChangesAsync(setup.Tenant)).Where(c => c.ContestId == id).Select(c => (c.FromStatus, c.ToStatus))
            .ShouldBe([(ContestStatus.NotStarted, ContestStatus.Live), (ContestStatus.Live, ContestStatus.Abandoned)], ignoreOrder: true);
    }

    // Through the API, whichever comes first: a publish after the cancellation is refused.
    [Fact]
    public async Task A_publish_at_the_same_time_leaves_no_fixture_standing()
    {
        var setup = await GeneratedAsync(entrants: 4);
        await StartAsync(setup);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));

        var publish = setup.Owner.PostAsJsonAsync(PublishPath(setup), new { }, Ct);
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);

        using var answer = await publish;
        answer.StatusCode.ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);
        var left = await ContestsAsync(setup.Tenant);
        left.ShouldAllBe(c => c.Status == ContestStatus.Cancelled);
        left.Count.ShouldBe(answer.StatusCode == HttpStatusCode.OK ? 12 : 0);
    }

    // The migration ResendEditionCancelled: such an event was processed while nothing consumed it.
    [Fact]
    public async Task An_edition_cancelled_before_the_consumer_existed_is_cleared_after_the_migration()
    {
        var setup = await PublishedAsync(entrants: 2);
        await CreateAsync(setup, (await ContestsAsync(setup.Tenant))[0].RoundId, 0, 1);
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await SetEventAsync("PROCESSED", _longAgo);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await ContestsAsync(setup.Tenant)).Count(c => c.Status == ContestStatus.NotStarted).ShouldBe(3);

        try
        {
            await MigrateAsync("20261222115618_AddStructureHistory");
        }
        finally
        {
            await MigrateAsync(target: null);
        }

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var left = await ContestsAsync(setup.Tenant);
        left.Count.ShouldBe(2);
        left.ShouldAllBe(c => c.Status == ContestStatus.Cancelled);
    }

    private static Task<int> WaitingOnAdvisoryLocksAsync(DbContext context) =>
        context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())")
            .SingleAsync(Ct);

    private Task ResendAsync() => SetEventAsync("PENDING", processedAt: null);

    private async Task SetEventAsync(string status, DateTimeOffset? processedAt)
    {
        await using var context = Competitions();
        (await context.Database.ExecuteSqlAsync(
            $"UPDATE competition.outbox_messages SET status = {status}, processed_at = {processedAt} WHERE event_name = 'EditionCancelled'",
            Ct)).ShouldBe(1);
    }

    private async Task MigrateAsync(string? target)
    {
        await using var context = Competitions();
        await context.GetService<IMigrator>().MigrateAsync(target, cancellationToken: Ct);
    }

    private ModuleDbContext Competitions() =>
        App.Services.GetServices<ModuleDatabase>().Single(d => d.Schema == CompetitionsModule.SchemaName)
            .CreateContext(Fixture.ConnectionString(DatabaseRoles.Migrator));

    private async Task<List<ContestStatusChange>> StatusChangesAsync(Guid tenantId)
    {
        List<ContestStatusChange> changes = [];
        await ExecuteAsync(tenantId, async context => changes = await context.Set<ContestStatusChange>().AsNoTracking().ToListAsync(Ct));
        return changes;
    }

    private async Task<int> StatusEventsAsync(Guid tenantId)
    {
        var count = 0;
        await ExecuteAsync(tenantId, async context =>
            count = await context.Set<OutboxMessage>().CountAsync(m => m.EventName == "ContestStatusChanged", Ct));
        return count;
    }
}
