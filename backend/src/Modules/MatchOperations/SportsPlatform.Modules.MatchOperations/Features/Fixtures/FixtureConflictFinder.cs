using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>
/// The conflicts of an edition's drafts (S10 D10), on read and again at publish: against fixtures of the edition and the
/// tenant's published ones of any edition, never another edition's drafts. Takes no lock: a publish holds its own.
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

        var drafts = await chosen.Select(_toCheck).ToListAsync(cancellationToken);
        if (drafts.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<FixtureConflict>>();
        }

        var rules = (await context.Set<FixturePolicy>().AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.ToRules() ?? FixtureRules.Default;
        var venueIds = drafts.Select(d => d.VenueId).OfType<Guid>().Distinct().ToList();
        var places = venueIds.Count == 0 ? [] : (await venues.GetSummariesAsync(venueIds, cancellationToken)).ToDictionary(v => v.Id);

        return FixtureConflicts.Find(
            drafts, await OthersAsync(), rules, edition.Variant, edition.StartDate, edition.EndDate, places);

        // Everything that can clash with a draft: near the drafts' days, with a team or venue of theirs, or next to them in a bracket.
        async Task<IReadOnlyCollection<FixtureToCheck>> OthersAsync()
        {
            if (drafts.Min(d => d.StartsAt) is not { } first || drafts.Max(d => d.PlannedEndAt) is not { } last)
            {
                return [];
            }

            var gap = TimeSpan.FromMinutes(Math.Max(rules.EntrantGapMinutes, rules.VenueBufferMinutes));
            var (from, to) = (first - gap, last + gap);
            var teamIds = drafts.SelectMany(d => d.TeamIds).Distinct().ToList();
            var feeders = drafts.SelectMany(d => d.FeederCodes).Distinct().ToList();
            var filled = drafts.Select(d => d.PairingCode).OfType<string>().Distinct().ToList();
            var compared = withEveryDraft
                ? contests.Where(c => c.EditionId == edition.EditionId || c.Publication == FixturePublication.Published)
                : contests.Where(c => c.Publication == FixturePublication.Published || contestIds!.Contains(c.Id));
            return await compared
                .Where(c => c.Status != ContestStatus.Postponed && c.Status != ContestStatus.Cancelled && c.StartsAt != null)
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
