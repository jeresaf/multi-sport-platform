using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

/// <summary>
/// Draft fixtures of an edition were published together (S10 D12), in the transaction of the publish: each of
/// <c>ContestIds</c> has schedule version 1 and is never a draft again. IDs only (ADR-0015).
/// </summary>
public static class FixturesPublished
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        IReadOnlyList<Guid> ContestIds,
        DateTimeOffset PublishedAt) : IIntegrationEvent;
}
