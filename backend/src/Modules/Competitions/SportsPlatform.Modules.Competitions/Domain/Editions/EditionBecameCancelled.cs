using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>An edition was cancelled (S09 D4). Published as <c>EditionCancelled.V1</c> (S10 D3).</summary>
public sealed record EditionBecameCancelled(Guid EditionId, Guid CompetitionId, DateTimeOffset CancelledAt) : IDomainEvent;
