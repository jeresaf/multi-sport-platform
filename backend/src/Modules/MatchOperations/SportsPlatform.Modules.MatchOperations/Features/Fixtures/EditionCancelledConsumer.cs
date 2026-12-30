using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Editions;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>
/// Clears a cancelled edition's fixtures (S10 D16, Q89), also in an archived competition: the published ones that
/// haven't started become <c>CANCELLED</c> and those being played <c>ABANDONED</c> (S11 D15), as the system, each with its history row, event and audit entry, and the drafts are
/// deleted; what has ended or was abandoned stays. Under the event's tenant and <c>operations.fixtures:&lt;tenantId&gt;</c>: a publish that read the edition before it was
/// cancelled finishes first, and a later one is refused. The state is read here, so a second delivery finds nothing to do.
/// The outbox processor saves.
/// </summary>
internal sealed class EditionCancelledConsumer(
    MatchOperationsDbContext context,
    ICurrentActor actor,
    ITenantContext tenantContext,
    CorrelationContext correlation,
    TimeProvider timeProvider) : IIntegrationEventConsumer<EditionCancelled.V1>
{
    /// <summary>Stored in the inbox: never rename it.</summary>
    public const string Name = "operations.edition_cancelled";

    /// <summary>Why each contest was cancelled or abandoned. The edition's own reason stays in Competitions (the event doesn't carry it).</summary>
    public const string Reason = "The edition was cancelled.";

    private static readonly ContestStatus[] _over =
        [ContestStatus.Cancelled, ContestStatus.Abandoned, ContestStatus.Ended, ContestStatus.Closed];

    public async Task HandleAsync(EditionCancelled.V1 integrationEvent, IntegrationEventEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        await FixtureChanges.LockAsync(context, integrationEvent.TenantId, cancellationToken);
        await FixtureChanges.LockContestsOfAsync(context, integrationEvent.EditionId, cancellationToken);
        var contests = await context.Set<Contest>().Include(c => c.Participants)
            .Where(c => c.EditionId == integrationEvent.EditionId && !_over.Contains(c.Status))
            .OrderBy(c => c.StagePosition).ThenBy(c => c.RoundNumber).ThenBy(c => c.Sequence).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var contest in contests.Where(c => c.Publication == FixturePublication.Published))
        {
            var from = contest.Status;
            var action = contest.HasStarted ? MatchOperationsActions.ContestAbandon : MatchOperationsActions.ContestCancel;
            if (contest.HasStarted)
            {
                contest.Abandon(Reason, publicNote: null, actor, now);
            }
            else
            {
                contest.Cancel(Reason, publicNote: null, actor, now);
            }

            // One scope holds one action's audit, so each contest has its own.
            var audit = new AuditScope(actor, tenantContext, correlation, timeProvider);
            audit.Begin(action, AuditSource.System);
            audit.Describe(
                FixturesEndpoints.ContestEntityType, contest.Id, Reason, new { editionId = contest.EditionId, from, to = contest.Status });
            context.RecordAudit(audit.CreateRecord(AuditOutcome.Success));
        }

        context.RemoveRange(contests.Where(c => c.Publication == FixturePublication.Draft));
    }
}
