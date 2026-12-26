using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>A published contest changed status (S10 D14). Published as <c>ContestStatusChanged.V1</c>.</summary>
public sealed record ContestStatusMoved(
    Guid ContestId, Guid CompetitionId, Guid EditionId, ContestStatus From, ContestStatus To, DateTimeOffset MovedAt) : IDomainEvent;
