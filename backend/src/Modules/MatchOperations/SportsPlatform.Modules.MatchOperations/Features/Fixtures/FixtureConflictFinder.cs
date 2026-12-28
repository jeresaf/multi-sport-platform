using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>
/// The conflicts of an edition's drafts (S10 D10), on read and again at publish, and of a published contest at the
/// schedule it would move to: against fixtures of the edition and the tenant's published ones of any edition, never another
/// edition's drafts. Takes no lock: a publish and a reschedule hold their own.
/// </summary>
public sealed class FixtureConflictFinder(MatchOperationsDbContext context, IVenueDirectory venues)
{
    private static readonly Expression<Func<Contest, FixtureToCheck>> _toCheck = c => new FixtureToCheck(
        c.Id,
        c.Publication == FixturePublication.Published,
        c.DrawId,
        c.PairingCode,
        c.StartsAt,
        c.PlannedEndAt,
        c.LocalDate,
        c.VenueId,
        c.Participants.Where(p => p.TeamId != null).Select(p => p.TeamId!.Value).ToList(),
        c.Participants.Where(p => p.SourcePairingCode != null).Select(p => p.SourcePairingCode!).ToList());

    /// <summary>
    /// The conflicts of the edition's drafts that have any, by contest, with its other drafts too; only of those among
    /// <paramref name="contestIds"/> when it is given.
    /// </summary>
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>>> FindAsync(
        EditionStructureView edition, IReadOnlyCollection<Guid>? contestIds, CancellationToken cancellationToken) =>
        FindAsync(edition, contestIds, withEveryDraft: true, cancellationToken);

    /// <summary>
    /// The conflicts of the drafts <paramref name="contestIds"/> if they were published together: with each other and
    /// published fixtures only, so a draft left behind never stops them (D10).
    /// </summary>
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>>> FindToPublishAsync(
        EditionStructureView edition, IReadOnlyCollection<Guid> contestIds, CancellationToken cancellationToken) =>
        FindAsync(edition, contestIds, withEveryDraft: false, cancellationToken);

    /// <summary>The conflicts <paramref name="contest"/> (its sides loaded) would have at <paramref name="schedule"/> and the venue, with published fixtures only.</summary>
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>>> FindToRescheduleAsync(
        EditionStructureView edition, Contest contest, ContestSchedule schedule, Guid? venueId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(schedule);
        var moved = new FixtureToCheck(
            contest.Id,
            IsPublished: true,
            contest.DrawId,
            contest.PairingCode,
            schedule.StartsAt,
            schedule.PlannedEndAt,
            schedule.LocalDate,
            venueId,
            [.. contest.Participants.Select(p => p.TeamId).OfType<Guid>()],
            [.. contest.Participants.Select(p => p.SourcePairingCode).OfType<string>()]);
        return CompareAsync(
            edition,
            [moved],
            context.Set<Contest>().AsNoTracking().Where(c => c.Publication == FixturePublication.Published && c.Id != contest.Id),
            cancellationToken);
    }

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>>> FindAsync(
        EditionStructureView edition, IReadOnlyCollection<Guid>? contestIds, bool withEveryDraft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var contests = context.Set<Contest>().AsNoTracking();
        var chosen = contests.Where(c => c.EditionId == edition.EditionId && c.Publication == FixturePublication.Draft
            && (c.StartsAt != null || c.VenueId != null));
        if (contestIds is not null)
        {
            chosen = chosen.Where(c => contestIds.Contains(c.Id));
        }

        return await CompareAsync(
            edition,
            await chosen.Select(_toCheck).ToListAsync(cancellationToken),
            withEveryDraft
                ? contests.Where(c => c.EditionId == edition.EditionId || c.Publication == FixturePublication.Published)
                : contests.Where(c => c.Publication == FixturePublication.Published || contestIds!.Contains(c.Id)),
            cancellationToken);
    }

    /// <summary>The conflicts of <paramref name="fixtures"/>, all of the edition, with those of <paramref name="compared"/> that are on.</summary>
    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>>> CompareAsync(
        EditionStructureView edition, List<FixtureToCheck> fixtures, IQueryable<Contest> compared, CancellationToken cancellationToken)
    {
        if (fixtures.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<FixtureConflict>>();
        }

        var rules = (await context.Set<FixturePolicy>().AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.ToRules() ?? FixtureRules.Default;
        var venueIds = fixtures.Select(d => d.VenueId).OfType<Guid>().Distinct().ToList();
        var places = venueIds.Count == 0 ? [] : (await venues.GetSummariesAsync(venueIds, cancellationToken)).ToDictionary(v => v.Id);

        return FixtureConflicts.Find(
            fixtures, await OthersAsync(), rules, edition.Variant, edition.StartDate, edition.EndDate, places);

        // Everything that can clash with them: near their days, with a team or venue of theirs, or next to them in a bracket.
        async Task<IReadOnlyCollection<FixtureToCheck>> OthersAsync()
        {
            if (fixtures.Min(d => d.StartsAt) is not { } first || fixtures.Max(d => d.PlannedEndAt) is not { } last)
            {
                return [];
            }

            var gap = TimeSpan.FromMinutes(Math.Max(rules.EntrantGapMinutes, rules.VenueBufferMinutes));
            var (from, to) = (first - gap, last + gap);
            var teamIds = fixtures.SelectMany(d => d.TeamIds).Distinct().ToList();
            var feeders = fixtures.SelectMany(d => d.FeederCodes).Distinct().ToList();
            var filled = fixtures.Select(d => d.PairingCode).OfType<string>().Distinct().ToList();
            return await compared
                // One that has started holds its teams and venue still; one abandoned no longer does (S11 D17).
                .Where(c => c.Status != ContestStatus.Postponed && c.Status != ContestStatus.Cancelled
                    && c.Status != ContestStatus.Abandoned && c.StartsAt != null)
                .Where(c =>
                    (c.StartsAt < to && c.PlannedEndAt > from
                        && ((c.VenueId != null && venueIds.Contains(c.VenueId.Value))
                            || c.Participants.Any(p => p.TeamId != null && teamIds.Contains(p.TeamId.Value))))
                    || (c.EditionId == edition.EditionId
                        && ((c.PairingCode != null && feeders.Contains(c.PairingCode))
                            || c.Participants.Any(p => p.SourcePairingCode != null && filled.Contains(p.SourcePairingCode)))))
                .Select(_toCheck)
                .ToListAsync(cancellationToken);
        }
    }
}
