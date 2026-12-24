namespace SportsPlatform.Modules.Registry.Contracts.Venues;

/// <summary>A venue's stored states (docs/domain/state-machines.md, Registry; S07 D12).</summary>
public enum VenueStatus
{
    Active,
    TemporarilyUnavailable,
    Closed,
    Archived,
}

/// <summary>
/// What another module may show of a venue (S07 D18): its names, where it is, its time zone (the local time of its
/// contests), the sport variants it can host (codes), its status and its slug.
/// </summary>
public sealed record VenueSummary(
    Guid Id,
    string Name,
    string? ShortName,
    string TimeZone,
    string City,
    string Country,
    IReadOnlyList<string> SupportedVariants,
    VenueStatus Status,
    string Slug);

/// <summary>At most the asked number of venues matching a search (S10 D3), and whether more matched.</summary>
public sealed record VenueSearchResult(IReadOnlyList<VenueSummary> Items, bool HasMore);

/// <summary>
/// The venues of the scope's tenant, for modules that point at venues (editions, fixtures; S07 D18). Call it after
/// the scope's tenant is set. The caller checks its own action; these reads check none and aren't
/// audited.
/// </summary>
public interface IVenueDirectory
{
    /// <summary>
    /// The summaries of the venues among <paramref name="venueIds"/> that exist in the scope's tenant, whatever their
    /// status, in no particular order; unknown IDs and other tenants' venues are left out.
    /// </summary>
    Task<IReadOnlyList<VenueSummary>> GetSummariesAsync(IReadOnlyCollection<Guid> venueIds, CancellationToken cancellationToken);

    /// <summary>
    /// At most <paramref name="limit"/> (1 or more) of the scope's tenant's venues that are neither closed nor archived,
    /// matching <paramref name="text"/> as the Venues directory's <c>q</c> does (a name or alias by prefix or similarity, an
    /// external identifier exactly), and whether more matched. Those that list <paramref name="variant"/> come first;
    /// each part is sorted as the directory (name, ID). For a fixture's venue candidates (S10 D3, D19).
    /// </summary>
    Task<VenueSearchResult> SearchAsync(string text, string variant, int limit, CancellationToken cancellationToken);
}
