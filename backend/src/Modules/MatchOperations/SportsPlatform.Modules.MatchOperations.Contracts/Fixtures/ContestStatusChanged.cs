using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

/// <summary>
/// A published fixture was postponed, cancelled, or put back on by a reschedule (S10 D14), in the transaction of the
/// change. The reason isn't here: it stays inside the organisation (Q86).
/// </summary>
public static class ContestStatusChanged
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        Guid ContestId,
        ContestStatus From,
        ContestStatus To,
        DateTimeOffset ChangedAt) : IIntegrationEvent;
}
