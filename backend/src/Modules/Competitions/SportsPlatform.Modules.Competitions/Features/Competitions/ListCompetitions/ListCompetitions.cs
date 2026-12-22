using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitions;

/// <summary>A competition in the directory: enough to recognise it and open it (S09 D18; every field is public, D19).</summary>
public sealed record CompetitionListItem(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] CompetitionStatus Status,
    [property: PersonalData(PersonalDataClass.Public)] CompetitionListEdition? CurrentEdition);

/// <summary>
/// A competition's current edition in the directory (S09 D21): the latest start that isn't cancelled, else the latest
/// start; null without an edition. Every field is public (D19).
/// </summary>
public sealed record CompetitionListEdition(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] EditionStatus Status);

// PUBLIC: every item field is one the public pages may show (D19), and the cursor carries only a sort key built from the
// public name. A plain comment: a summary would reach OpenAPI.
public sealed record ListCompetitionsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<CompetitionListItem> Items,
    [property: PersonalData(PersonalDataClass.Public)] PageInfo Page);

/// <summary>
/// The competition directory of the request's tenant (query filter and RLS), sorted by sort key (the normalised name,
/// word order kept, collation "C") and ID (S09 D18). <c>q</c> matches the name by prefix (of the name or of one of its
/// words), ignoring case, accents and punctuation. Without a status, archived competitions are left
/// out. Each item carries its current edition (<see cref="CompetitionListEdition"/>), ordered as the competition's
/// read orders its editions (latest start first, then ID) with cancelled ones last.
/// </summary>
public sealed class ListCompetitionsHandler(CompetitionsDbContext context)
{
    public async Task<ListCompetitionsResponse> HandleAsync(CompetitionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var competitions = context.Set<Competition>().AsNoTracking();
        var editions = context.Set<Edition>().AsNoTracking();
        competitions = query.Status is { } status
            ? competitions.Where(c => c.Status == status)
            : competitions.Where(c => c.Status != CompetitionStatus.Archived);

        if (query.Variant is { } variant)
        {
            competitions = competitions.Where(c => c.Variant == variant);
        }

        if (query.Search is { } search)
        {
            competitions = Matching(competitions, search);
        }

        if (query.After is { } after)
        {
            competitions = competitions.Where(c =>
                c.SortKey.CompareTo(after.SortKey) > 0 || (c.SortKey == after.SortKey && c.Id.CompareTo(after.Id) > 0));
        }

        var rows = await competitions
            .OrderBy(c => c.SortKey).ThenBy(c => c.Id)
            .Take(query.Limit + 1)
            .Select(c => new
            {
                c.Id,
                c.Variant,
                c.Name,
                c.ShortName,
                c.Slug,
                c.Status,
                c.SortKey,
                Current = editions
                    .Where(e => e.CompetitionId == c.Id)
                    .OrderBy(e => e.Status == EditionStatus.Cancelled)
                    .ThenByDescending(e => e.StartDate).ThenBy(e => e.Id)
                    .Select(e => new { e.Id, e.Label, e.Status })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > query.Limit;
        var page = rows.Take(query.Limit).ToList();
        var next = hasMore ? new DirectoryCursor(page[^1].SortKey, page[^1].Id).Encode() : null;
        return new ListCompetitionsResponse(
            [.. page.Select(row => new CompetitionListItem(
                row.Id,
                row.Variant,
                row.Name,
                row.ShortName,
                row.Slug,
                row.Status,
                row.Current is null ? null : new CompetitionListEdition(row.Current.Id, row.Current.Label, row.Current.Status)))],
            new PageInfo(next, hasMore));
    }

    private static IQueryable<Competition> Matching(IQueryable<Competition> competitions, string search)
    {
        // The normalised text as typed ("metro foot"); text without a letter or a digit matches nothing. Sort keys hold
        // letters, digits and spaces only, so no pattern has a wildcard of its own.
        var prefix = Competition.SortKeyOf(search);
        if (prefix.Length == 0)
        {
            return competitions.Where(c => false);
        }

        var prefixPattern = prefix + "%";
        var wordPattern = "% " + prefix + "%";
        return competitions.Where(c =>
            EF.Functions.Like(c.SortKey, prefixPattern)
            || EF.Functions.Like(c.SortKey, wordPattern));
    }
}

internal static class ListCompetitionsEndpoint
{
    public static void Map(IEndpointRouteBuilder competitions) => competitions
        .MapGet("", HandleAsync)
        .WithName("ListCompetitions")
        .WithSummary("List the tenant's competitions")
        .WithDescription(
            "The competitions of the tenant named by `X-Tenant-Id`, sorted by name (ignoring case, accents and punctuation) " +
            "and ID. `q` matches the name or one of its words by prefix. `variant` keeps competitions of " +
            "that sport variant; `status` filters by status (without it, archived competitions are left out). Each item has " +
            "its current edition: the latest start that isn't cancelled, else the latest start, null without one. `limit` is " +
            "1–100 (25). Available while the tenant is read-only.")
        .RequireAction(CompetitionsActions.CompetitionRead)
        .ValidateRequest<ListCompetitionsRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryValues("status", ListCompetitionsRequest.Statuses)
        .DocumentsQueryInteger("limit", 1, ListCompetitionsRequest.MaxLimit, ListCompetitionsRequest.DefaultLimit);

    private static async Task<Ok<ListCompetitionsResponse>> HandleAsync(
        [AsParameters] ListCompetitionsRequest request,
        ListCompetitionsHandler handler,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken));
}
