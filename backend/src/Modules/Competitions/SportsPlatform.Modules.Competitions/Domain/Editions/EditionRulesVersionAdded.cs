using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// An edition stored a rules version (S09 D6, D7): version 1 when its rules froze (<see cref="PreviousVersion"/> null), a
/// later one when they were amended. Published as <c>EditionRulesFrozen.V1</c> or <c>EditionRulesAmended.V1</c>.
/// </summary>
public sealed record EditionRulesVersionAdded(
    Guid EditionId,
    Guid CompetitionId,
    int Version,
    int? PreviousVersion,
    string Hash,
    DateTimeOffset EffectiveFrom) : IDomainEvent;
