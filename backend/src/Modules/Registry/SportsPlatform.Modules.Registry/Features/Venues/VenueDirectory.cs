using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Registry.Domain.Venues;
using SportsPlatform.Modules.Registry.Infrastructure;
using DomainStatus = SportsPlatform.Modules.Registry.Domain.Venues.VenueStatus;
using VenueStatus = SportsPlatform.Modules.Registry.Contracts.Venues.VenueStatus;

namespace SportsPlatform.Modules.Registry.Features.Venues;

/// <summary><see cref="IVenueDirectory"/> over the scope's tenant (query filter and RLS).</summary>
public sealed class VenueDirectory(RegistryDbContext context) : IVenueDirectory
{
    public async Task<IReadOnlyList<VenueSummary>> GetSummariesAsync(
        IReadOnlyCollection<Guid> venueIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(venueIds);
        if (venueIds.Count == 0)
        {
            return [];
        }

        var ids = venueIds.Distinct().ToArray();
        var rows = await context.Set<Venue>().AsNoTracking()
            .Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.Name, v.ShortName, v.TimeZone, v.City, v.Country, v.SupportedVariants, v.Status, v.Slug })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new VenueSummary(
            row.Id, row.Name, row.ShortName, row.TimeZone, row.City, row.Country, [.. row.SupportedVariants], Map(row.Status), row.Slug))];
    }

    public async Task<VenueSearchResult> SearchAsync(string text, string variant, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        var venues = context.Set<Venue>().AsNoTracking()
            .Where(v => v.Status != DomainStatus.Closed && v.Status != DomainStatus.Archived);
        var ids = await VenueSearch.Matching(context, venues, text.Trim())
            .OrderByDescending(v => v.SupportedVariants.Contains(variant)).ThenBy(v => v.SortKey).ThenBy(v => v.Id)
            .Select(v => v.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        var page = ids.Take(limit).ToList();
        var summaries = (await GetSummariesAsync(page, cancellationToken)).ToDictionary(v => v.Id);
        return new VenueSearchResult([.. page.Select(id => summaries[id])], ids.Count > limit);
    }

    private static VenueStatus Map(DomainStatus status) => status switch
    {
        DomainStatus.Active => VenueStatus.Active,
        DomainStatus.TemporarilyUnavailable => VenueStatus.TemporarilyUnavailable,
        DomainStatus.Closed => VenueStatus.Closed,
        DomainStatus.Archived => VenueStatus.Archived,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}
