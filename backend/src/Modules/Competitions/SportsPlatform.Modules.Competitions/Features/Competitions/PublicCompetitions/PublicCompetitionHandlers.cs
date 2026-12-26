using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Platform.Contracts.Media;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.PublicCompetitions;

/// <summary>
/// The competitions of the request's public tenant (query filter and RLS) that the public site shows (S10 D21): not
/// archived, with a public edition. The list is in the admin directory's order, with its cursor.
/// </summary>
public sealed class PublicCompetitionsHandler(CompetitionsDbContext context, IMediaAssets media)
{
    /// <summary>
    /// An edition is public once it has left <c>DRAFT</c>. One cancelled from <c>DRAFT</c> never was: its history has no
    /// move from there to anything else.
    /// </summary>
    private static readonly Expression<Func<Edition, bool>> _isPublic = edition =>
        edition.Status != EditionStatus.Draft
        && (edition.Status != EditionStatus.Cancelled
            || edition.StatusHistory.Any(h => h.FromStatus == EditionStatus.Draft && h.ToStatus != EditionStatus.Cancelled));

    public async Task<ListPublicCompetitionsResponse> ListAsync(CompetitionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var competitions = PublicCompetitions();
        if (query.Variant is { } variant)
        {
            competitions = competitions.Where(c => c.Variant == variant);
        }

        if (query.After is { } after)
        {
            competitions = competitions.Where(c =>
                c.SortKey.CompareTo(after.SortKey) > 0 || (c.SortKey == after.SortKey && c.Id.CompareTo(after.Id) > 0));
        }

        var rows = await competitions
            .OrderBy(c => c.SortKey).ThenBy(c => c.Id)
            .Take(query.Limit + 1)
            .Select(c => new { c.Id, c.Name, c.ShortName, c.Slug, c.Variant, c.LogoAssetId, c.SortKey })
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > query.Limit;
        var page = rows.Take(query.Limit).ToList();
        var next = hasMore ? new DirectoryCursor(page[^1].SortKey, page[^1].Id).Encode() : null;
        return new ListPublicCompetitionsResponse(
            [.. page.Select(c => new PublicCompetitionListItem(c.Id, c.Name, c.ShortName, c.Slug, c.Variant, LogoOf(c.LogoAssetId)))],
            new PublicPageInfo(next, hasMore));
    }

    /// <summary>
    /// One competition by <paramref name="idOrSlug"/>: a UUID in its usual form is an ID, anything else a slug (a slug never
    /// parses as a UUID); text that is neither finds nothing.
    /// </summary>
    public async Task<Result<PublicCompetitionResponse>> GetAsync(string idOrSlug, CancellationToken cancellationToken)
    {
        var isId = Guid.TryParseExact(idOrSlug, "D", out var id);
        if (!isId && !Slugs.IsValid(idOrSlug))
        {
            return CompetitionsErrors.CompetitionNotFound;
        }

        var competitions = PublicCompetitions();
        var c = await (isId ? competitions.Where(c => c.Id == id) : competitions.Where(c => c.Slug == idOrSlug))
            .Select(c => new { c.Id, c.Name, c.ShortName, c.Slug, c.Variant, c.LogoAssetId })
            .SingleOrDefaultAsync(cancellationToken);
        if (c is null)
        {
            return CompetitionsErrors.CompetitionNotFound;
        }

        var editions = await PublicEditions()
            .Where(e => e.CompetitionId == c.Id)
            .OrderByDescending(e => e.StartDate).ThenBy(e => e.Id)
            .Select(e => new PublicEditionResponse(e.Id, e.Label, e.Slug, e.StartDate, e.EndDate, e.Status))
            .ToListAsync(cancellationToken);
        return Result.Success(new PublicCompetitionResponse(
            c.Id, c.Name, c.ShortName, c.Slug, c.Variant, LogoOf(c.LogoAssetId), editions));
    }

    private IQueryable<Edition> PublicEditions() => context.Set<Edition>().AsNoTracking().Where(_isPublic);

    private IQueryable<Competition> PublicCompetitions()
    {
        var editions = PublicEditions();
        return context.Set<Competition>().AsNoTracking()
            .Where(c => c.Status != CompetitionStatus.Archived && editions.Any(e => e.CompetitionId == c.Id));
    }

    private PublicCompetitionLogoResponse? LogoOf(Guid? assetId) => assetId is { } id
        ? new(media.GetPublicPath(id, MediaVariant.Thumbnail), media.GetPublicPath(id, MediaVariant.Medium))
        : null;
}
