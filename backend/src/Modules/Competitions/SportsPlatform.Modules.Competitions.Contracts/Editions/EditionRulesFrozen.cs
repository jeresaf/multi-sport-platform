using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.Competitions.Contracts.Editions;

/// <summary>
/// An edition's rules froze (S09 D6, ADR-0006): when it first left <c>DRAFT</c>, its draft snapshot became version 1 of
/// its rules. Published once per edition, in the transaction of the move. IDs and codes only (ADR-0015).
/// <c>Hash</c> is the snapshot's (<c>sha256:</c> and hex); <c>EffectiveFrom</c> is the instant the version was stored.
/// </summary>
public static class EditionRulesFrozen
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        int Version,
        string Hash,
        DateTimeOffset EffectiveFrom) : IIntegrationEvent;
}
