using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.Competitions.Contracts.Registrations;

/// <summary>Why an entrant left its edition (S09 D8).</summary>
public enum EntrantRemoval
{
    Withdrawn,
    Disqualified,
}

/// <summary>
/// An entrant left its edition (S09 D8, D17): its approved registration was withdrawn or disqualified. Published in the
/// transaction of the change; a registration's events arrive in order. IDs and codes only (ADR-0015): a disqualification's
/// reason isn't carried.
/// </summary>
public static class EntrantRemoved
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        Guid RegistrationId,
        Guid TeamId,
        EntrantRemoval Removal,
        DateTimeOffset RemovedAt) : IIntegrationEvent;
}
