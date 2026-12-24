using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.Competitions.Contracts.Editions;

/// <summary>
/// An edition was cancelled (S09 D4, S10 D3), from any status, a draft included. Published once per edition, in the
/// transaction of the move; an edition's events arrive in order. IDs only (ADR-0015): the reason isn't carried.
/// </summary>
public static class EditionCancelled
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        DateTimeOffset CancelledAt) : IIntegrationEvent;
}
