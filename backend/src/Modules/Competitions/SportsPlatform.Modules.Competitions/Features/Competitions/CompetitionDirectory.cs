using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features.Draws;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Competitions;

/// <summary><see cref="ICompetitionDirectory"/> over the scope's tenant (query filter and RLS). Reads only the summaries' columns.</summary>
internal sealed class CompetitionDirectory(CompetitionsDbContext context) : ICompetitionDirectory
{
    public async Task<IReadOnlyList<EditionSummary>> GetEditionsAsync(
        IReadOnlyCollection<Guid> editionIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(editionIds);
        if (editionIds.Count == 0)
        {
            return [];
        }

        var ids = editionIds.Distinct().ToArray();
        return await SummariesAsync(edition => ids.Contains(edition.Id), _ => true, cancellationToken);
    }

    public async Task<EditionSummary?> FindEditionAsync(
        string competitionSlug, string editionSlug, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(competitionSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(editionSlug);

        // At most one: a competition's slug is unique in the tenant, an edition's in its competition.
        return (await SummariesAsync(
            edition => edition.Slug == editionSlug, competition => competition.Slug == competitionSlug, cancellationToken)).SingleOrDefault();
    }

    public async Task<bool> ExistsAsync(Guid competitionId, CancellationToken cancellationToken) =>
        await context.Set<Competition>().AsNoTracking().AnyAsync(c => c.Id == competitionId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListArchivedIdsAsync(CancellationToken cancellationToken) =>
        await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Status == CompetitionStatus.Archived)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

    private async Task<List<EditionSummary>> SummariesAsync(
        Expression<Func<Edition, bool>> editions, Expression<Func<Competition, bool>> competitions, CancellationToken cancellationToken)
    {
        var rows = await context.Set<Edition>().AsNoTracking().Where(editions)
            .Join(
                context.Set<Competition>().AsNoTracking().Where(competitions),
                edition => edition.CompetitionId,
                competition => competition.Id,
                (edition, competition) => new
                {
                    edition.Id,
                    edition.Label,
                    edition.Slug,
                    edition.StartDate,
                    edition.EndDate,
                    edition.Status,
                    CompetitionId = competition.Id,
                    competition.Name,
                    competition.ShortName,
                    CompetitionSlug = competition.Slug,
                    competition.Variant,
                    competition.LogoAssetId,
                    IsArchived = competition.Status == CompetitionStatus.Archived,
                })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new EditionSummary(
            row.Id, row.Label, row.Slug, row.StartDate, row.EndDate, CompetitionStructureService.StateOf(row.Status),
            new CompetitionSummary(
                row.CompetitionId, row.Name, row.ShortName, row.CompetitionSlug, row.Variant, row.LogoAssetId, row.IsArchived)))];
    }
}
