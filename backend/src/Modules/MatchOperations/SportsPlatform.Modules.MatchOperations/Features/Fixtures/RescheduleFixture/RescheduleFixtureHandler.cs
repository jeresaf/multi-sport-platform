using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.RescheduleFixture;

/// <summary>
/// <c>fixture.reschedule</c> (S10 D13), under <c>operations.fixtures:&lt;tenantId&gt;</c>: a published fixture that hasn't
/// started, or is postponed, gets its next schedule version, once its conflicts there allow it. The planned end follows the edition's
/// current rules. The structure isn't looked at: it can't be reopened under a fixture that stands (D15).
/// </summary>
public sealed class RescheduleFixtureHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    FixtureSchedules schedules,
    FixtureConflictFinder finder,
    FixtureReader reader,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>Null when saved and committed; otherwise the refusal.</summary>
    public async Task<ProblemHttpResult?> HandleAsync(
        Guid competitionId, Guid editionId, Guid contestId, RescheduleFixtureRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A fixture is rescheduled under the request's tenant.");
        var reason = request.Reason ?? throw new InvalidOperationException("Validate the request first.");

        // Described before anything can refuse, so a refusal is audited.
        Describe();

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        await FixtureChanges.LockContestAsync(context, contestId, cancellationToken);
        var edition = await editions.FindForChangeAsync(competitionId, editionId, cancellationToken);
        if (edition.IsFailure)
        {
            return Refuse(edition.Error);
        }

        var contest = await context.Set<Contest>().Include(c => c.Participants).Include(c => c.ScheduleVersions).AsSplitQuery()
            .SingleOrDefaultAsync(c => c.Id == contestId && c.EditionId == editionId, cancellationToken);
        if (contest is null)
        {
            return Refuse(MatchOperationsErrors.ContestNotFound);
        }

        if (!RowVersion.IsSatisfied(context.Entry(contest).Property<uint>(AuditColumns.Version).CurrentValue, bodyVersion: null, ifMatch))
        {
            return Refuse(MatchOperationsErrors.ContestConcurrencyConflict);
        }

        if (contest.Publication != FixturePublication.Published)
        {
            return Refuse(MatchOperationsErrors.FixturePublicationInvalid);
        }

        if (!contest.CanReschedule)
        {
            return Refuse(MatchOperationsErrors.ContestStatusInvalid);
        }

        var (schedule, refusal) = await schedules.ResolveAsync(
            edition.Value, request.Date, request.Time, request.VenueId, contest.VenueId, cancellationToken);
        if (refusal is not null)
        {
            return refusal.ToProblem();
        }

        if (schedule is null)
        {
            throw new InvalidOperationException("Validate the request first.");
        }

        if (contest.IsAt(schedule, request.VenueId))
        {
            return Refuse(MatchOperationsErrors.FixtureScheduleUnchanged);
        }

        var conflicts = await finder.FindToRescheduleAsync(edition.Value, contest, schedule, request.VenueId, cancellationToken);
        if (await reader.RefusalOfAsync(conflicts, [contestId], request.ConflictsReviewed, cancellationToken) is { } conflicted)
        {
            return conflicted;
        }

        Describe(conflicts.Values.Sum(c => c.Count));
        contest.Reschedule(schedule, request.VenueId, reason, request.PublicNote, actor, timeProvider.GetUtcNow());
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Refuse(saved.Error);
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;

        // What was asked for, then how many conflicts were accepted.
        void Describe(int? conflicts = null) => audit.Describe(
            FixturesEndpoints.ContestEntityType,
            contestId,
            reason,
            new { editionId, request.Date, request.Time, request.VenueId, request.ConflictsReviewed, Conflicts = conflicts });
    }

    private static ProblemHttpResult Refuse(Error error) => new FieldRefusal(error).ToProblem();
}
