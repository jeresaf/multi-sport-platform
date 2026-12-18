using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Editions.GetEditionRules;

/// <summary>
/// An edition's rules (S09 D6, D7, D18): the draft snapshot while the edition is a draft, otherwise every frozen version,
/// newest first, each read back through Sports Configuration's <see cref="IRulesSnapshots"/> (AR-14: Competitions never
/// parses the rules itself). Another competition's edition is not found (D15).
/// </summary>
public sealed class GetEditionRulesHandler(CompetitionsDbContext context, IRulesSnapshots snapshots)
{
    public async Task<Result<EditionRulesReadResponse>> HandleAsync(
        Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await context.Set<Edition>().AsNoTracking()
            .Where(e => e.Id == editionId && e.CompetitionId == competitionId)
            .Select(e => new { e.CurrentRulesVersion, e.RulesCanonicalJson })
            .SingleOrDefaultAsync(cancellationToken);
        if (edition is null)
        {
            return CompetitionsErrors.EditionNotFound;
        }

        if (edition.CurrentRulesVersion is null)
        {
            return Result.Success(new EditionRulesReadResponse(
                false, null, RulesSnapshotResponse.From(snapshots.Read(edition.RulesCanonicalJson)), []));
        }

        var versions = await context.Set<EditionRulesVersion>().AsNoTracking()
            .Where(v => v.EditionId == editionId)
            .OrderByDescending(v => v.Version)
            .ToListAsync(cancellationToken);
        return Result.Success(new EditionRulesReadResponse(
            true,
            edition.CurrentRulesVersion,
            null,
            versions.Select(v => new EditionRulesVersionResponse(
                    v.Version,
                    new EditionTemplateResponse(v.TemplateCode, v.TemplateVersion),
                    new EditionFormatResponse(v.FormatCode, v.FormatVersion, GetEditionHandler.ValuesOf(v.ParametersJson)),
                    GetEditionHandler.ValuesOf(v.OverridesJson),
                    v.Hash,
                    v.Reason,
                    v.EffectiveFrom,
                    v.ActorKind,
                    v.ActorId,
                    RulesSnapshotResponse.From(snapshots.Read(v.CanonicalJson))))
                .ToList()));
    }
}

internal static class GetEditionRulesEndpoint
{
    public static void Map(IEndpointRouteBuilder editions) => editions
        .MapGet("/{editionId:guid}/rules", HandleAsync)
        .WithName("GetEditionRules")
        .WithSummary("Get an edition's rules and their versions")
        .WithDescription(
            "While the edition is a DRAFT: `frozen` false, `draft` the effective-rules snapshot its rules resolve to (as the " +
            "ruleset preview answers it, with its `hash`), `versions` empty. Once it has left DRAFT: `frozen` true, " +
            "`currentVersion`, and `versions`, newest first: each with what was asked of the resolver (`template`, `format` " +
            "with its parameters, `overrides`), `hash`, `reason` (null for version 1, when the rules froze), `effectiveFrom` " +
            "(the moment it was stored), who stored it (`actorKind`, `actorId`) and its `snapshot`. Versions are never " +
            "changed or removed. An edition of another competition is EDITION_NOT_FOUND.")
        .RequireAction(CompetitionsActions.EditionRead)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ProducesErrors(CompetitionsErrors.EditionNotFound);

    private static async Task<Results<Ok<EditionRulesReadResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId, Guid editionId, GetEditionRulesHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
