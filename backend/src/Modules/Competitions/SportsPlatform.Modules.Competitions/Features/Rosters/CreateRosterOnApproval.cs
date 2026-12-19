using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Rosters;

/// <summary>
/// Creates the <c>DRAFT</c> roster of a registration that becomes an entrant (S09 D9), in the transaction of the approval
/// or the direct entry, by the same actor. A registration becomes an entrant once, so it gets one roster.
/// </summary>
public sealed class CreateRosterOnApproval(CompetitionsDbContext context, ICurrentActor actor)
    : IDomainEventSubscriber<RegistrationBecameEntrant>
{
    public Task HandleAsync(RegistrationBecameEntrant domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        context.Add(Roster.Create(domainEvent.RegistrationId, domainEvent.EditionId, domainEvent.TeamId, actor, domainEvent.ApprovedAt));
        return Task.CompletedTask;
    }
}
