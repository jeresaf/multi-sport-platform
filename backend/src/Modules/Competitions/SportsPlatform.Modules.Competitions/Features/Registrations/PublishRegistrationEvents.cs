using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Registrations;

/// <summary>
/// <c>RegistrationApproved.V1</c> when a registration becomes an entrant and <c>EntrantRemoved.V1</c> when an entrant is
/// withdrawn or disqualified (S09 D8, D17), in the Competitions outbox in the transaction of the change. The outbox
/// aggregate is the registration, so its events are delivered in order.
/// </summary>
public sealed class PublishRegistrationEvents(CompetitionsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<RegistrationBecameEntrant>, IDomainEventSubscriber<RegistrationEntrantRemoved>
{
    public Task HandleAsync(RegistrationBecameEntrant domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        context.Publish(
            new RegistrationApproved.V1(
                TenantId(), domainEvent.CompetitionId, domainEvent.EditionId, domainEvent.RegistrationId, domainEvent.TeamId,
                domainEvent.ApprovedAt),
            RegistrationsEndpoints.EntityType,
            domainEvent.RegistrationId);
        return Task.CompletedTask;
    }

    public Task HandleAsync(RegistrationEntrantRemoved domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var removal = domainEvent.Status switch
        {
            RegistrationStatus.Withdrawn => EntrantRemoval.Withdrawn,
            RegistrationStatus.Disqualified => EntrantRemoval.Disqualified,
            _ => throw new InvalidOperationException("An entrant leaves by withdrawal or disqualification only."),
        };
        context.Publish(
            new EntrantRemoved.V1(
                TenantId(), domainEvent.CompetitionId, domainEvent.EditionId, domainEvent.RegistrationId, domainEvent.TeamId,
                removal, domainEvent.RemovedAt),
            RegistrationsEndpoints.EntityType,
            domainEvent.RegistrationId);
        return Task.CompletedTask;
    }

    private Guid TenantId() =>
        tenantContext.TenantId ?? throw new InvalidOperationException("A registration changes under its tenant's context.");
}
