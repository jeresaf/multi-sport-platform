using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ChangeContestStatus;

/// <summary>
/// <c>contest.postpone</c> and <c>contest.cancel</c> (S10 D14), under <c>operations.fixtures:&lt;tenantId&gt;</c>. The
/// structure isn't looked at: it can't be reopened under a fixture that stands (D15).
/// </summary>
public sealed class ChangeContestStatusHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>To <c>POSTPONED</c> or <c>CANCELLED</c>.</summary>
    public async Task<Result> HandleAsync(
        Guid competitionId,
        Guid editionId,
        Guid contestId,
        ContestStatus status,
        ChangeContestStatusRequest request,
        IfMatch ifMatch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A fixture changes under the request's tenant.");
        var reason = request.Reason ?? throw new InvalidOperationException("Validate the request first.");

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(FixturesEndpoints.ContestEntityType, contestId, reason, new { editionId });

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        await FixtureChanges.LockContestAsync(context, contestId, cancellationToken);
        var edition = await editions.FindForChangeAsync(competitionId, editionId, cancellationToken);
        if (edition.IsFailure)
        {
            return Result.Failure(edition.Error);
        }

        var contest = await context.Set<Contest>().SingleOrDefaultAsync(c => c.Id == contestId && c.EditionId == editionId, cancellationToken);
        if (contest is null)
        {
            return Result.Failure(MatchOperationsErrors.ContestNotFound);
        }

        if (!RowVersion.IsSatisfied(context.Entry(contest).Property<uint>(AuditColumns.Version).CurrentValue, bodyVersion: null, ifMatch))
        {
            return Result.Failure(MatchOperationsErrors.ContestConcurrencyConflict);
        }

        if (contest.Publication != FixturePublication.Published)
        {
            return Result.Failure(MatchOperationsErrors.FixturePublicationInvalid);
        }

        if (!contest.CanChangeTo(status))
        {
            return Result.Failure(MatchOperationsErrors.ContestStatusInvalid);
        }

        audit.Describe(FixturesEndpoints.ContestEntityType, contestId, reason, new { editionId, from = contest.Status, to = status });
        var now = timeProvider.GetUtcNow();
        if (status == ContestStatus.Postponed)
        {
            contest.Postpone(reason, request.PublicNote, actor, now);
        }
        else
        {
            contest.Cancel(reason, request.PublicNote, actor, now);
        }

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return Result.Success();
    }
}
