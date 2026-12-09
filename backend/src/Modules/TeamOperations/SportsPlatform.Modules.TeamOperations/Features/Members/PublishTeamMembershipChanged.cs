using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Domain;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.Members;

/// <summary>
/// <c>TeamMembershipChanged.V1</c> in the Team Operations outbox, in the transaction of the change (S08 D16). The
/// outbox aggregate is the membership or the assignment, so its changes are delivered in order.
/// </summary>
public sealed class PublishTeamMembershipChanged(TeamOperationsDbContext context, ITenantContext tenantContext)
    : IDomainEventSubscriber<MembershipChangedDomainEvent>
{
    public Task HandleAsync(MembershipChangedDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A membership changes under its tenant's context.");
        var aggregateType = domainEvent.Kind == MembershipKind.Player
            ? PlayerMembershipsEndpoints.EntityType
            : StaffAssignmentsEndpoints.EntityType;
        context.Publish(
            new TeamMembershipChanged.V1(
                tenantId,
                domainEvent.MembershipId,
                domainEvent.Kind,
                domainEvent.TeamId,
                domainEvent.PersonId,
                domainEvent.Variant,
                domainEvent.Status,
                domainEvent.StartDate,
                domainEvent.EndDate,
                domainEvent.Change),
            aggregateType,
            domainEvent.MembershipId);
        return Task.CompletedTask;
    }
}
