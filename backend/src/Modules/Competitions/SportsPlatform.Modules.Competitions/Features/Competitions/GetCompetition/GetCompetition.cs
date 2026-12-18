using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Media;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Organisations;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;

/// <summary>
/// One competition of the request's tenant, whatever its status, with its governing organisation as Registry names it
/// and its logo's signed URLs and its editions (the latest start first); another tenant's competition is not found (RLS).
/// </summary>
public sealed class GetCompetitionHandler(
    CompetitionsDbContext context, IOrganisationDirectory organisations, CompetitionImageUrls images)
{
    public async Task<Result<CompetitionResponse>> HandleAsync(Guid competitionId, CancellationToken cancellationToken)
    {
        var found = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Id == competitionId)
            .Select(c => new { Competition = c, Version = EF.Property<uint>(c, AuditColumns.Version) })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return CompetitionsErrors.CompetitionNotFound;
        }

        var c = found.Competition;
        GoverningOrganisationResponse? governing = null;
        if (c.GoverningOrganisationId is { } organisationId)
        {
            var summaries = await organisations.GetSummariesAsync([organisationId], cancellationToken);
            governing = summaries.Select(o => new GoverningOrganisationResponse(o.Id, o.DisplayName, o.Status)).SingleOrDefault();
        }

        var logo = await images.SignAsync(c.Id, c.LogoAssetId, cancellationToken);
        var editions = await context.Set<Edition>().AsNoTracking()
            .Where(e => e.CompetitionId == c.Id)
            .OrderByDescending(e => e.StartDate).ThenBy(e => e.Id)
            .Select(e => new EditionSummaryResponse(e.Id, e.Label, e.Slug, e.StartDate, e.EndDate, e.EntryMode, e.Status))
            .ToListAsync(cancellationToken);
        return Result.Success(new CompetitionResponse(
            c.Id, c.Variant, c.Name, c.ShortName, c.Slug, governing, c.Description, c.Status, logo, editions, found.Version));
    }
}

internal static class GetCompetitionEndpoint
{
    public static void Map(IEndpointRouteBuilder competitions) => competitions
        .MapGet("/{competitionId:guid}", HandleAsync)
        .WithName("GetCompetition")
        .WithSummary("Get a competition")
        .WithDescription(
            "A competition of the tenant named by `X-Tenant-Id`, whatever its status: variant, name and short name, slug, " +
            "governing organisation (id, display name and its status now), description, status, logo (signed URLs), its " +
            "editions (every status, the latest start first: label, slug, dates, entry mode, status) and `version` (also " +
            "the `ETag`; a change to an edition doesn't move it).")
        .RequireAction(CompetitionsActions.CompetitionRead)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ReturnsETag()
        .ProducesErrors(CompetitionsErrors.CompetitionNotFound);

    private static async Task<Results<Ok<CompetitionResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        GetCompetitionHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
