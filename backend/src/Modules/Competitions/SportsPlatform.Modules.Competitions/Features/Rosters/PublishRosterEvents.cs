using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// <c>RosterLocked.V1</c> when a roster is locked (S09 D9, D17), in the Competitions outbox in the transaction of the lock.
/// The outbox aggregate is the roster, so its events are delivered in order.
/// </summary>
public sealed class PublishRosterEvents(CompetitionsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<RosterBecameLocked>
{
    public Task HandleAsync(RosterBecameLocked domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A roster is locked under its tenant's context.");
        context.Publish(
            new RosterLocked.V1(
                tenantId, domainEvent.CompetitionId, domainEvent.EditionId, domainEvent.RosterId, domainEvent.RegistrationId,
                domainEvent.TeamId, domainEvent.LockedAt),
            RostersEndpoints.EntityType,
            domainEvent.RosterId);
        return Task.CompletedTask;
    }
}
