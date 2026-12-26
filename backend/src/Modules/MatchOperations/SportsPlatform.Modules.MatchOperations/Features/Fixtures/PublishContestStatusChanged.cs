using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary><c>ContestStatusChanged.V1</c> (S10 D14), in the module's outbox in the transaction of the change, with the contest as its aggregate.</summary>
public sealed class PublishContestStatusChanged(MatchOperationsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<ContestStatusMoved>
{
    public Task HandleAsync(ContestStatusMoved domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A contest changes status under its tenant's context.");
        context.Publish(
            new ContestStatusChanged.V1(
                tenantId,
                domainEvent.CompetitionId,
                domainEvent.EditionId,
                domainEvent.ContestId,
                domainEvent.From,
                domainEvent.To,
                domainEvent.MovedAt),
            FixturesEndpoints.ContestEntityType,
            domainEvent.ContestId);
        return Task.CompletedTask;
    }
}
