using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Draws;

/// <summary>
/// <c>StageStructurePublished.V1</c> (S09 D13, D17), in the Competitions outbox in the transaction of the publish. The
/// outbox aggregate is the edition, as for its rules events, so a freeze at publish is delivered before it.
/// </summary>
public sealed class PublishStructureEvents(CompetitionsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<StructurePublished>
{
    public Task HandleAsync(StructurePublished domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("An edition's structure is published under its tenant's context.");
        context.Publish(
            new StageStructurePublished.V1(
                tenantId, domainEvent.CompetitionId, domainEvent.EditionId, domainEvent.DrawId, domainEvent.OutputHash,
                domainEvent.RulesVersion, domainEvent.PublishedAt),
            EditionsEndpoints.EntityType,
            domainEvent.EditionId);
        return Task.CompletedTask;
    }
}
