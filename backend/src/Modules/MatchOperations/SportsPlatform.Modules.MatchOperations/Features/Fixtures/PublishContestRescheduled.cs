using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary><c>ContestRescheduled.V1</c> (S10 D13), in the module's outbox in the transaction of the change, with the contest as its aggregate.</summary>
public sealed class PublishContestRescheduled(MatchOperationsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<ContestMoved>
{
    public Task HandleAsync(ContestMoved domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A contest is rescheduled under its tenant's context.");
        context.Publish(
            new ContestRescheduled.V1(
                tenantId,
                domainEvent.CompetitionId,
                domainEvent.EditionId,
                domainEvent.ContestId,
                domainEvent.Version,
                domainEvent.OldStartsAt,
                domainEvent.OldVenueId,
                domainEvent.NewStartsAt,
                domainEvent.NewVenueId,
                domainEvent.MovedAt),
            FixturesEndpoints.ContestEntityType,
            domainEvent.ContestId);
        return Task.CompletedTask;
    }
}
