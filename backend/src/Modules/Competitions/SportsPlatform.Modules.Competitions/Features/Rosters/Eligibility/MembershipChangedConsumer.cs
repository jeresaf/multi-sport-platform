using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Messaging;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;

/// <summary>
/// Re-evaluates a person's active entries on their team's rosters when one of their player memberships changes (S09 D11,
/// T4c; the first consumer of <c>TeamMembershipChanged.V1</c>). Under the event's tenant and the rosters lock, in any roster
/// status, on each roster's day. Skipped: staff assignments, and rosters whose edition is cancelled or ended before the
/// tenant's today, whose competition is archived or whose team is no longer an entrant (owner, T4c plan). The memberships
/// are read again at each evaluation, so events out of order or delivered twice do no harm. The outbox processor saves.
/// </summary>
internal sealed class MembershipChangedConsumer(
    CompetitionsDbContext context,
    RosterEligibility eligibility,
    TenantToday tenantToday) : IIntegrationEventConsumer<TeamMembershipChanged.V1>
{
    /// <summary>Stored in the inbox: never rename it.</summary>
    public const string Name = "competitions.roster_eligibility";

    public async Task HandleAsync(TeamMembershipChanged.V1 integrationEvent, IntegrationEventEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (integrationEvent.Kind != MembershipKind.Player)
        {
            return;
        }

        await RosterChanges.LockRostersAsync(context, integrationEvent.TenantId, cancellationToken);
        var today = await tenantToday.GetAsync(cancellationToken);
        var rosterIds = await (
                from roster in context.Set<Roster>().AsNoTracking()
                join edition in context.Set<Edition>().AsNoTracking() on roster.EditionId equals edition.Id
                join competition in context.Set<Competition>().AsNoTracking() on edition.CompetitionId equals competition.Id
                join registration in context.Set<Registration>().AsNoTracking() on roster.RegistrationId equals registration.Id
                where roster.TeamId == integrationEvent.TeamId
                    && roster.Entries.Any(e => e.PersonId == integrationEvent.PersonId && e.Status == RosterEntryStatus.Active)
                    && edition.Status != EditionStatus.Cancelled
                    && edition.EndDate >= today
                    && competition.Status != CompetitionStatus.Archived
                    && registration.Status == RegistrationStatus.Approved
                select roster.Id)
            .ToListAsync(cancellationToken);

        foreach (var rosterId in rosterIds)
        {
            var roster = await context.Set<Roster>().Include(r => r.Entries).SingleAsync(r => r.Id == rosterId, cancellationToken);
            var edition = await context.Set<Edition>().AsNoTracking().SingleAsync(e => e.Id == roster.EditionId, cancellationToken);
            await eligibility.EvaluateAsync(
                edition, roster, roster.Entries.Where(e => e.PersonId == integrationEvent.PersonId), today, cancellationToken);
        }
    }
}
