using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Registrations;

/// <summary>
/// Reads an edition's registrations as the admin sees them (S09 D18): each with its team named as it was on the edition's
/// start date (Registry's <see cref="ITeamDirectory"/>), oldest first. Takes no lock.
/// </summary>
public sealed class RegistrationReader(CompetitionsDbContext context, ITeamDirectory teams)
{
    /// <summary>The edition's start date when it is <paramref name="competitionId"/>'s; null when not found.</summary>
    public Task<DateOnly?> EditionStartAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken) =>
        context.Set<Edition>().AsNoTracking()
            .Where(e => e.Id == editionId && e.CompetitionId == competitionId)
            .Select(e => (DateOnly?)e.StartDate)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The edition's registrations that <paramref name="filter"/> keeps, oldest first, with their history when
    /// <paramref name="withHistory"/>.
    /// </summary>
    public async Task<IReadOnlyList<RegistrationResponse>> ReadAsync(
        Guid editionId,
        DateOnly editionStart,
        Func<IQueryable<Registration>, IQueryable<Registration>> filter,
        bool withHistory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        IQueryable<Registration> query = context.Set<Registration>().AsNoTracking().Where(r => r.EditionId == editionId);
        if (withHistory)
        {
            query = query.Include(r => r.StatusHistory);
        }

        var found = await filter(query)
            .OrderBy(r => EF.Property<DateTimeOffset>(r, AuditColumns.CreatedAt)).ThenBy(r => r.Id)
            .Select(r => new { Registration = r, Version = EF.Property<uint>(r, AuditColumns.Version) })
            .ToListAsync(cancellationToken);
        if (found.Count == 0)
        {
            return [];
        }

        var named = (await teams.GetSummariesAsync([.. found.Select(f => f.Registration.TeamId).Distinct()], editionStart, cancellationToken))
            .ToDictionary(team => team.Id);
        return [.. found.Select(f => ToResponse(f.Registration, f.Version, named))];
    }

    private static RegistrationResponse ToResponse(Registration r, uint version, Dictionary<Guid, TeamSummary> teams)
    {
        // A team is never deleted (S07: history over overwrite), so a registered one is always named.
        var team = teams.TryGetValue(r.TeamId, out var summary)
            ? summary
            : throw new InvalidOperationException("A registered team exists in its tenant.");
        return new RegistrationResponse(
            r.Id,
            r.EditionId,
            new RegistrationTeamResponse(team.Id, team.Name, team.ShortName, team.Code, team.Status),
            r.Status,
            r.Source,
            r.SubmittedAt,
            r.DecidedAt,
            r.DecisionReason,
            r.Note,
            [.. r.StatusHistory.OrderBy(c => c.OccurredAt).ThenBy(c => c.Id)
                .Select(c => new RegistrationStatusChangeResponse(c.FromStatus, c.ToStatus, c.Reason, c.ActorKind, c.ActorId, c.OccurredAt))],
            version);
    }
}
