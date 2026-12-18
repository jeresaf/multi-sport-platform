using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Editions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary>
/// <c>EditionRulesFrozen.V1</c> for version 1, <c>EditionRulesAmended.V1</c> for a later one (S09 D6, D7, D17), in the
/// Competitions outbox in the transaction of the change. The outbox aggregate is the edition, so its events are delivered
/// in order.
/// </summary>
public sealed class PublishEditionRulesEvents(CompetitionsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<EditionRulesVersionAdded>
{
    public Task HandleAsync(EditionRulesVersionAdded domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("An edition's rules change under its tenant's context.");
        if (domainEvent.PreviousVersion is { } previous)
        {
            context.Publish(
                new EditionRulesAmended.V1(
                    tenantId, domainEvent.CompetitionId, domainEvent.EditionId, domainEvent.Version, previous, domainEvent.Hash,
                    domainEvent.EffectiveFrom),
                EditionsEndpoints.EntityType,
                domainEvent.EditionId);
        }
        else
        {
            context.Publish(
                new EditionRulesFrozen.V1(
                    tenantId, domainEvent.CompetitionId, domainEvent.EditionId, domainEvent.Version, domainEvent.Hash,
                    domainEvent.EffectiveFrom),
                EditionsEndpoints.EntityType,
                domainEvent.EditionId);
        }

        return Task.CompletedTask;
    }
}
