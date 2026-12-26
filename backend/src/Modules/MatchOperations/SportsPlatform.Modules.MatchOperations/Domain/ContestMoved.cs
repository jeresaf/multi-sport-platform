using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>A published contest was rescheduled (S10 D13). Published as <c>ContestRescheduled.V1</c>.</summary>
public sealed record ContestMoved(
    Guid ContestId,
    Guid CompetitionId,
    Guid EditionId,
    int Version,
    DateTimeOffset OldStartsAt,
    Guid? OldVenueId,
    DateTimeOffset NewStartsAt,
    Guid? NewVenueId,
    DateTimeOffset MovedAt) : IDomainEvent;
