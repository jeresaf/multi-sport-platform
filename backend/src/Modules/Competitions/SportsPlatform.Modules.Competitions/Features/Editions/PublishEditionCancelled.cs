using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Editions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary>
/// <c>EditionCancelled.V1</c> (S10 D3), in the Competitions outbox in the transaction of the change. The outbox aggregate
/// is the edition, as its rules events' (<see cref="PublishEditionRulesEvents"/>), so they are delivered in order.
/// </summary>
public sealed class PublishEditionCancelled(CompetitionsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<EditionBecameCancelled>
{
    public Task HandleAsync(EditionBecameCancelled domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("An edition is cancelled under its tenant's context.");
        context.Publish(
            new EditionCancelled.V1(tenantId, domainEvent.CompetitionId, domainEvent.EditionId, domainEvent.CancelledAt),
            EditionsEndpoints.EntityType,
            domainEvent.EditionId);
        return Task.CompletedTask;
    }
}
