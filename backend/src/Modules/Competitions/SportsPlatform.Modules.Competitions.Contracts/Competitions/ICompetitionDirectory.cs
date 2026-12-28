using SportsPlatform.Modules.Competitions.Contracts.Stages;

namespace SportsPlatform.Modules.Competitions.Contracts.Competitions;

/// <summary>
/// What another module may show of a competition (S10 D3): its names, slug, sport variant (a code) and logo (a Platform
/// media asset, null without one), and whether it is archived (its fixtures then take no change and aren't public).
/// </summary>
public sealed record CompetitionSummary(
    Guid Id,
    string Name,
    string? ShortName,
    string Slug,
    string Variant,
    Guid? LogoAssetId,
    bool IsArchived);

/// <summary>What another module may show of an edition (S10 D3): its label, slug, dates and status, and its competition.</summary>
public sealed record EditionSummary(
    Guid Id,
    string Label,
    string Slug,
    DateOnly StartDate,
    DateOnly EndDate,
    EditionState Status,
    CompetitionSummary Competition);

/// <summary>
/// The competitions and editions of the scope's tenant, for modules that point at editions (fixtures; S10 D3). Call it
/// after the scope's tenant is set. The caller checks its own action; these reads check none, aren't audited and take no
/// lock. An edition's rules, entrants and structure are <see cref="ICompetitionStructure"/>'s.
/// </summary>
public interface ICompetitionDirectory
{
    /// <summary>
    /// The summaries of the editions among <paramref name="editionIds"/> that exist in the scope's tenant, whatever their
    /// status or their competition's, in no particular order; unknown IDs and other tenants' editions are left out.
    /// </summary>
    Task<IReadOnlyList<EditionSummary>> GetEditionsAsync(IReadOnlyCollection<Guid> editionIds, CancellationToken cancellationToken);

    /// <summary>
    /// The scope's tenant's edition with <paramref name="editionSlug"/> in the competition with
    /// <paramref name="competitionSlug"/> (slugs match exactly), whatever their status, or null. For seeders that name
    /// an edition by its slugs (S10 D25).
    /// </summary>
    Task<EditionSummary?> FindEditionAsync(string competitionSlug, string editionSlug, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="competitionId"/> is a competition of the scope's tenant, whatever its status, so a read under a
    /// competition can refuse an unknown one or another tenant's (S11 D2).
    /// </summary>
    Task<bool> ExistsAsync(Guid competitionId, CancellationToken cancellationToken);

    /// <summary>
    /// The IDs of the scope's tenant's archived competitions, in no particular order, so a public read leaves out what
    /// belongs to them in its query, before it pages (S10 D21).
    /// </summary>
    Task<IReadOnlyList<Guid>> ListArchivedIdsAsync(CancellationToken cancellationToken);
}
