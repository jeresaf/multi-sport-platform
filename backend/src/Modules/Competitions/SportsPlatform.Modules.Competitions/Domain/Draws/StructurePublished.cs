using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Draws;

/// <summary>
/// An edition's structure was published (S09 D13): <see cref="DrawId"/>'s stages, rounds and pairings, on rules version
/// <see cref="RulesVersion"/> (frozen by then). Published as <c>StageStructurePublished.V1</c>.
/// </summary>
public sealed record StructurePublished(
    Guid EditionId,
    Guid CompetitionId,
    Guid DrawId,
    string OutputHash,
    int RulesVersion,
    DateTimeOffset PublishedAt) : IDomainEvent;
