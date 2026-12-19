using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Rosters;

/// <summary>A roster was locked (S09 D9, D17). Published as <c>RosterLocked.V1</c>.</summary>
public sealed record RosterBecameLocked(
    Guid RosterId, Guid RegistrationId, Guid EditionId, Guid CompetitionId, Guid TeamId, DateTimeOffset LockedAt) : IDomainEvent;
