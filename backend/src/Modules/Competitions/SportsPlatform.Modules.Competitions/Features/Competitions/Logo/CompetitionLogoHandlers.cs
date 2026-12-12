using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Media;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Platform.Contracts.Media;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.Logo;

/// <summary>
/// Sets a competition's logo (S09 D20, as a team's): refused on an archived competition and at the <c>STORAGE_GB</c>
/// limit (checked before storing). Platform checks the file and stores it as a <c>PUBLIC</c> <c>COMPETITION_LOGO</c>; the
/// competition then names it, and only after that save is the old asset marked <c>REMOVED</c>.
/// </summary>
public sealed class SetCompetitionLogoHandler(
    CompetitionsDbContext context,
    IMediaAssets media,
    IEntitlements entitlements,
    AuditScope audit,
    ILogger<SetCompetitionLogoHandler> logger)
{
    public async Task<ProblemHttpResult?> HandleAsync(Guid competitionId, Stream file, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        audit.Describe(CompetitionsEndpoints.EntityType, competitionId);

        var (competition, refusal) = await CompetitionChanges.LoadAsync(
            context, competitionId, version: null, ifMatch, withHistory: false, cancellationToken);
        if (competition is null)
        {
            return refusal!.ToProblem();
        }

        var accepts = competition.EnsureNotArchived();
        if (accepts.IsFailure)
        {
            return accepts.Error.ToProblem();
        }

        if (await CompetitionMedia.CheckStorageAsync(media, entitlements, cancellationToken) is { } overQuota)
        {
            return overQuota.ToProblem();
        }

        var stored = await media.StoreAsync(file, MediaPurpose.CompetitionLogo, cancellationToken);
        if (stored.IsFailure)
        {
            return new FieldRefusal(stored.Error, CompetitionMedia.FileField).ToProblem();
        }

        var set = competition.SetLogo(stored.Value);
        if (set.IsFailure)
        {
            return set.Error.ToProblem();
        }

        audit.Describe(metadata: new CompetitionImageAuditMetadata(stored.Value, set.Value));
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        if (set.Value is { } previous)
        {
            await CompetitionMedia.RemoveUnreferencedAsync(media, logger, previous);
        }

        return null;
    }
}

/// <summary>
/// Removes a competition's logo in any status: <c>COMPETITION_LOGO_NOT_FOUND</c> without one. The asset is marked
/// <c>REMOVED</c> after the competition's save.
/// </summary>
public sealed class RemoveCompetitionLogoHandler(
    CompetitionsDbContext context, IMediaAssets media, AuditScope audit, ILogger<RemoveCompetitionLogoHandler> logger)
{
    public async Task<ProblemHttpResult?> HandleAsync(Guid competitionId, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        audit.Describe(CompetitionsEndpoints.EntityType, competitionId);

        var (competition, refusal) = await CompetitionChanges.LoadAsync(
            context, competitionId, version: null, ifMatch, withHistory: false, cancellationToken);
        if (competition is null)
        {
            return refusal!.ToProblem();
        }

        Result<Guid> removed = competition.RemoveLogo();
        if (removed.IsFailure)
        {
            return removed.Error.ToProblem();
        }

        audit.Describe(metadata: new CompetitionImageAuditMetadata(null, removed.Value));
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        await CompetitionMedia.RemoveUnreferencedAsync(media, logger, removed.Value);
        return null;
    }
}
