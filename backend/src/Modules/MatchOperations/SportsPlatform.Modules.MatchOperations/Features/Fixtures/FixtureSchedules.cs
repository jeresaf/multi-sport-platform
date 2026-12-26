using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>
/// The schedule a request asks for (S10 D8, D9), for a draft and for a reschedule: its venue can take a fixture, and its
/// time is local to the venue's zone, or the tenant's without a venue. A published fixture keeps the venue it has, even
/// closed or archived since: that is a conflict to review (D10).
/// </summary>
public sealed class FixtureSchedules(IVenueDirectory venues, ITenantAccess tenantAccess, ITenantContext tenantContext)
{
    /// <summary>The schedule, null without a date, or why it is refused. The request was validated: a date has a time.</summary>
    public async Task<(ContestSchedule? Schedule, FieldRefusal? Refusal)> ResolveAsync(
        EditionStructureView edition, DateOnly? date, string? time, Guid? venueId, Guid? keptVenueId, CancellationToken cancellationToken)
    {
        VenueSummary? venue = null;
        if (venueId is { } id)
        {
            venue = (await venues.GetSummariesAsync([id], cancellationToken)).SingleOrDefault();
            if (id != keptVenueId && FixtureChanges.CheckVenue(venue) is { } refusal)
            {
                return (null, refusal);
            }
        }

        if (date is not { } day)
        {
            return (null, null);
        }

        if (!ScheduleFixtureRequest.TryParseTime(time ?? string.Empty, out var parsed))
        {
            throw new InvalidOperationException("Validate the request first.");
        }

        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A fixture is scheduled under the request's tenant.");
        var timeZone = venue?.TimeZone ?? await tenantAccess.GetTimeZoneAsync(tenantId, cancellationToken);
        return ContestSchedule.At(day, parsed, timeZone, FixtureEditions.DurationOf(edition)) is { } schedule
            ? (schedule, null)
            : (null, new(MatchOperationsErrors.FixtureTimeInvalid, "time"));
    }
}
