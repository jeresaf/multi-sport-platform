using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.Competitions.Contracts.Editions;

/// <summary>
/// An edition's frozen rules were amended (S09 D7): <c>Version</c> is the new current version, <c>PreviousVersion</c> the
/// one it follows (kept, still readable). A contest that starts at or after <c>EffectiveFrom</c> plays under the new
/// version (S11). Published in the transaction of the amendment; an edition's events arrive in order. IDs and codes only
/// (ADR-0015): the reason isn't carried.
/// </summary>
public static class EditionRulesAmended
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        int Version,
        int PreviousVersion,
        string Hash,
        DateTimeOffset EffectiveFrom) : IIntegrationEvent;
}
