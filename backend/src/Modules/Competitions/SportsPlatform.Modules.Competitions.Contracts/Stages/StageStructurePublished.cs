using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.Competitions.Contracts.Stages;

/// <summary>
/// An edition's structure was published (S09 D13, D17): the stages, rounds and pairings of draw <c>DrawId</c> are the ones
/// fixtures are generated from (S10). Published in the transaction of the publish, after <c>EditionRulesFrozen.V1</c> when
/// publishing froze a draft's rules. IDs and codes only (ADR-0015): <c>OutputHash</c> is the draw's (<c>sha256:</c> and
/// hex), <c>RulesVersion</c> the edition's current rules version when published. A reopen publishes nothing; publishing
/// again publishes this again.
/// </summary>
public static class StageStructurePublished
{
    public sealed record V1(
        Guid TenantId,
        Guid CompetitionId,
        Guid EditionId,
        Guid DrawId,
        string OutputHash,
        int RulesVersion,
        DateTimeOffset PublishedAt) : IIntegrationEvent;
}
