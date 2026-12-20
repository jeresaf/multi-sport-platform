using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.Competitions.Contracts.Rosters;

/// <summary>
/// An entrant's roster was locked (S09 D9, D17): it takes no change until reopened. Published in the transaction of the
/// lock; a roster's events arrive in order. IDs only (ADR-0015). No consumer in S09.
/// </summary>
public static class RosterLocked
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        Guid RosterId,
        Guid RegistrationId,
        Guid TeamId,
        DateTimeOffset LockedAt) : IIntegrationEvent;
}
