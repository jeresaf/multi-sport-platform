using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;

/// <summary>
/// <c>fixture.schedule</c> for one draft (S10 D8, D9): replaces its date, time and venue in place, under
/// <c>operations.fixtures:&lt;tenantId&gt;</c>. The time is local to the venue's zone, or the tenant's without a venue. A
/// draft of an earlier draw can still be scheduled; the next generate deletes it.
/// </summary>
public sealed class ScheduleFixtureHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    IVenueDirectory venues,
    ITenantAccess tenantAccess,
    ITenantContext tenantContext,
    AuditScope audit)
{
    /// <summary>Null when saved and committed; otherwise the refusal.</summary>
    public async Task<FieldRefusal?> HandleAsync(
        Guid competitionId, Guid editionId, Guid contestId, ScheduleFixtureRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A fixture is scheduled under the request's tenant.");

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(
            FixturesEndpoints.ContestEntityType,
            contestId,
            metadata: new { editionId, date = request.Date, time = request.Time, venueId = request.VenueId });

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        var edition = await editions.FindForChangeAsync(competitionId, editionId, cancellationToken);
        if (edition.IsFailure)
        {
            return new(edition.Error);
        }

        var contest = await context.Set<Contest>().SingleOrDefaultAsync(c => c.Id == contestId && c.EditionId == editionId, cancellationToken);
        if (contest is null)
        {
            return new(MatchOperationsErrors.ContestNotFound);
        }

        if (!RowVersion.IsSatisfied(context.Entry(contest).Property<uint>(AuditColumns.Version).CurrentValue, bodyVersion: null, ifMatch))
        {
            return new(MatchOperationsErrors.ContestConcurrencyConflict);
        }

        if (contest.Publication != FixturePublication.Draft)
        {
            return new(MatchOperationsErrors.FixturePublicationInvalid);
        }

        VenueSummary? venue = null;
        if (request.VenueId is { } venueId)
        {
            venue = (await venues.GetSummariesAsync([venueId], cancellationToken)).SingleOrDefault();
            if (venue is null)
            {
                return new(MatchOperationsErrors.FixtureVenueNotFound, "venueId");
            }

            if (venue.Status is VenueStatus.Closed or VenueStatus.Archived)
            {
                return new(MatchOperationsErrors.FixtureVenueUnavailable, "venueId");
            }
        }

        ContestSchedule? schedule = null;
        if (request.Date is { } date)
        {
            if (!ScheduleFixtureRequest.TryParseTime(request.Time ?? string.Empty, out var time))
            {
                throw new InvalidOperationException("Validate the request first.");
            }

            var timeZone = venue?.TimeZone ?? (await tenantAccess.GetAccessAsync(tenantId, cancellationToken))?.TimeZone
                ?? throw new InvalidOperationException($"Tenant {tenantId} is unknown.");
            schedule = ContestSchedule.At(date, time, timeZone, FixtureEditions.DurationOf(edition.Value));
            if (schedule is null)
            {
                return new(MatchOperationsErrors.FixtureTimeInvalid, "time");
            }
        }

        contest.ScheduleDraft(schedule, venue?.Id);
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return new(saved.Error);
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }
}
