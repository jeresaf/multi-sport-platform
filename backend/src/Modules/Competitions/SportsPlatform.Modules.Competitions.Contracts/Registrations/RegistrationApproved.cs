using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.Competitions.Contracts.Registrations;

/// <summary>
/// A team became an entrant of an edition (S09 D8, D17): its registration was approved, or the competition entered it
/// directly. Published in the transaction of the change; a registration's events arrive in order. IDs only (ADR-0015).
/// </summary>
public static class RegistrationApproved
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        Guid RegistrationId,
        Guid TeamId,
        DateTimeOffset ApprovedAt) : IIntegrationEvent;
}
