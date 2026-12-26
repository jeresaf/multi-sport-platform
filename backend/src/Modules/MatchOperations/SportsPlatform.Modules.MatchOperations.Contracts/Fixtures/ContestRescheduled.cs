using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

/// <summary>
/// A published fixture moved to another time, venue or both (S10 D13), in the transaction of the reschedule.
/// <c>Version</c> is its new schedule version, from 2. A null venue is one still to be confirmed. The reason isn't here: it
/// stays inside the organisation (Q86).
/// </summary>
public static class ContestRescheduled
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        Guid ContestId,
        int Version,
        DateTimeOffset OldStartsAt,
        Guid? OldVenueId,
        DateTimeOffset NewStartsAt,
        Guid? NewVenueId,
        DateTimeOffset RescheduledAt) : IIntegrationEvent;
}
