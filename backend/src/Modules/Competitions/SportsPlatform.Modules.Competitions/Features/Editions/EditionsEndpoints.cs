using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Competitions.Infrastructure.Configurations;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary><c>/api/admin/v1/competitions/{competitionId}/editions</c> (S09 D15, D18): one competition's editions.</summary>
internal static class EditionsEndpoints
{
    /// <summary>The audit entity type of an edition.</summary>
    public const string EntityType = "Edition";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder competitions) =>
        competitions.MapGroup($"/{{{CompetitionsEndpoints.CompetitionIdRouteValue}:guid}}/editions").WithTags(CompetitionsEndpoints.Tag);

    public static string PathOf(Guid competitionId, Guid editionId) => $"{CompetitionsEndpoints.PathOf(competitionId)}/editions/{editionId}";
}

/// <summary>
/// The expected failures the edition endpoints document. A rule the resolver refuses carries Sports Configuration's code
/// (the preview's), which Competitions can't declare: the descriptions name them.
/// </summary>
internal static class EditionProblems
{
    public static readonly Error[] Create =
    [
        CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionUnavailable,
        CompetitionsErrors.EditionDatesInvalid, CompetitionsErrors.EditionLabelTaken, CompetitionsErrors.EditionTemplateNotFound,
        CompetitionsErrors.EditionTemplateVariantMismatch,
    ];

    public static readonly Error[] Update =
    [
        CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived,
        CompetitionsErrors.EditionNotFound, CompetitionsErrors.EditionConcurrencyConflict, CompetitionsErrors.EditionDatesInvalid,
        CompetitionsErrors.EditionLabelTaken, CompetitionsErrors.EditionTemplateNotFound,
        CompetitionsErrors.EditionTemplateVariantMismatch, CompetitionsErrors.EditionStatusInvalid,
        CompetitionsErrors.EditionRulesFrozen, CompetitionsErrors.EditionEntrantsFull,
    ];

    /// <summary>The resolver's codes, as the endpoint descriptions name them.</summary>
    public const string ResolverCodes =
        "RULESET_PARAMETER_UNKNOWN, RULESET_PARAMETER_OUT_OF_RANGE, RULESET_INCOMPATIBLE_FORMAT, RULESET_UNKNOWN_TIEBREAKER, " +
        "RULESET_TIE_RESOLUTION_UNSUPPORTED or FORMAT_PARAMETER_INVALID";
}

/// <summary>What the changes to a tenant's editions share (S09 D3, D4, D22): the lock, the checks, loading and answering.</summary>
internal static class EditionChanges
{
    /// <summary>The edition that holds a taken label, in the Problem Details of <c>EDITION_LABEL_TAKEN</c>.</summary>
    public const string HeldByExtension = "heldBy";

    /// <summary>
    /// Holds <c>competition.editions:&lt;tenantId&gt;</c> until the transaction ends (D22): creates and label changes queue
    /// on it while they check labels, slugs and the quota and save.
    /// </summary>
    public static async Task LockEditionsAsync(CompetitionsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"competition.editions:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    /// <summary>The body's details, or <c>EDITION_DATES_INVALID</c> on the first date that breaks the rules.</summary>
    public static (EditionDetails? Details, ProblemHttpResult? Refusal) DetailsOf(IEditionBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var details = new EditionDetails(
            body.Label!.Trim(),
            body.StartDate!.Value,
            body.EndDate!.Value,
            body.RegistrationOpensOn,
            body.RegistrationClosesOn,
            body.EntryMode!.Value);
        return details.InvalidDateField() is { } field
            ? (null, new FieldRefusal(CompetitionsErrors.EditionDatesInvalid, field).ToProblem())
            : (details, null);
    }

    /// <summary>
    /// <c>EDITION_LABEL_TAKEN</c> on <c>label</c>, with the holder in <c>heldBy</c>, when another edition of the
    /// competition that isn't cancelled has the label's key. Call under <see cref="LockEditionsAsync"/>.
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckLabelAsync(
        CompetitionsDbContext context, Guid competitionId, string label, Guid? editionId, CancellationToken cancellationToken)
    {
        var labelKey = Edition.LabelKeyOf(label);
        var holder = await context.Set<Edition>().AsNoTracking()
            .Where(e => e.CompetitionId == competitionId && e.LabelKey == labelKey && e.Status != EditionStatus.Cancelled
                && e.Id != editionId)
            .Select(e => new EditionHolderResponse(e.Id, e.Label))
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is null)
        {
            return null;
        }

        var problem = new FieldRefusal(CompetitionsErrors.EditionLabelTaken, "label").ToProblem();
        problem.ProblemDetails.Extensions[HeldByExtension] = holder;
        return problem;
    }

    /// <summary>
    /// The competition's status, read under a share lock on its row (null when not found): a status change committed
    /// before it is seen, and one that starts later waits for the caller's transaction, so an edition is never added to or
    /// changed under a competition archived at the same moment.
    /// </summary>
    public static Task<CompetitionStatus?> LockCompetitionAsync(
        CompetitionsDbContext context, Guid competitionId, CancellationToken cancellationToken) =>
        context.Set<Competition>()
            .FromSql($"SELECT * FROM competition.competitions WHERE id = {competitionId} FOR SHARE")
            .AsNoTracking()
            .Select(c => (CompetitionStatus?)c.Status)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary><c>ENTITLEMENT_QUOTA_EXCEEDED</c> ("The limit is N active editions.") when the tenant is at its limit.</summary>
    public static async Task<FieldRefusal?> CheckQuotaAsync(
        EditionCount editions, IEntitlements entitlements, CancellationToken cancellationToken)
    {
        var quota = await entitlements.CheckQuotaAsync(EditionCount.Code, await editions.CountAsync(cancellationToken), cancellationToken);
        if (quota.IsSuccess)
        {
            return null;
        }

        var limit = await entitlements.GetLimitAsync(EditionCount.Code, cancellationToken);
        return new(quota.Error, Detail: limit == 1 ? "The limit is 1 active edition." : $"The limit is {limit} active editions.");
    }

    /// <summary>The first free slug proposed from <paramref name="label"/> among every edition of the competition.</summary>
    public static async Task<string> SlugAsync(
        CompetitionsDbContext context, Guid competitionId, string label, CancellationToken cancellationToken)
    {
        var proposal = Edition.ProposeSlug(label);
        var prefix = proposal + "-";
        var taken = (await context.Set<Edition>().AsNoTracking()
                .Where(e => e.CompetitionId == competitionId && (e.Slug == proposal || e.Slug.StartsWith(prefix)))
                .Select(e => e.Slug)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var number = 1;
        while (taken.Contains(Slugs.WithSuffix(proposal, number)))
        {
            number++;
        }

        return Slugs.WithSuffix(proposal, number);
    }

    /// <summary>
    /// The edition of <paramref name="competitionId"/>, or <c>EDITION_NOT_FOUND</c> (another competition's edition too:
    /// the route's IDs must belong together, D15), or <c>EDITION_CONCURRENCY_CONFLICT</c> when <paramref name="version"/>
    /// or <paramref name="ifMatch"/> names another version.
    /// </summary>
    public static async Task<(Edition? Edition, FieldRefusal? Refusal)> LoadAsync(
        CompetitionsDbContext context, Guid competitionId, Guid editionId, uint? version, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var edition = await context.Set<Edition>()
            .SingleOrDefaultAsync(e => e.Id == editionId && e.CompetitionId == competitionId, cancellationToken);
        if (edition is null)
        {
            return (null, new(CompetitionsErrors.EditionNotFound));
        }

        return RowVersion.IsSatisfied(context.Entry(edition).Property<uint>(AuditColumns.Version).CurrentValue, version, ifMatch)
            ? (edition, null)
            : (null, new(CompetitionsErrors.EditionConcurrencyConflict));
    }

    /// <summary>
    /// Loads the edition of <paramref name="competitionId"/> (version-checked), applies <paramref name="change"/> and saves
    /// it in one transaction, under a share lock on the competition's row: an archived competition's edition is
    /// <c>COMPETITION_ARCHIVED</c>, and an archive that starts meanwhile waits. Null when saved and committed; otherwise the
    /// refusal (the change's error without a field).
    /// </summary>
    public static async Task<ProblemHttpResult?> ChangeAsync(
        CompetitionsDbContext context,
        Guid competitionId,
        Guid editionId,
        uint? version,
        IfMatch ifMatch,
        Func<Edition, Result> change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await LockCompetitionAsync(context, competitionId, cancellationToken) is not { } status)
        {
            return CompetitionsErrors.CompetitionNotFound.ToProblem();
        }

        if (status == CompetitionStatus.Archived)
        {
            return CompetitionsErrors.CompetitionArchived.ToProblem();
        }

        var (edition, notLoaded) = await LoadAsync(context, competitionId, editionId, version, ifMatch, cancellationToken);
        if (edition is null)
        {
            return notLoaded!.ToProblem();
        }

        var changed = change(edition);
        if (changed.IsFailure)
        {
            return changed.Error.ToProblem();
        }

        var saved = await SaveRulesChangeAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    /// <summary>
    /// Saves a change that may add a rules version. Two requests that read the same edition at once (leaving
    /// <c>DRAFT</c> or amending, without <c>version</c> or <c>If-Match</c>) both add the same version number: the
    /// second meets the unique index and answers <c>EDITION_CONCURRENCY_CONFLICT</c>, as a stale row version does.
    /// </summary>
    public static async Task<Result> SaveRulesChangeAsync(CompetitionsDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            return await context.SaveChangesResultAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: EditionRulesVersionConfiguration.VersionIndex,
        })
        {
            return Result.Failure(CompetitionsErrors.EditionConcurrencyConflict);
        }
    }

    /// <summary>
    /// Reads <c>If-Match</c>, runs <paramref name="change"/> and answers the saved edition as <c>GET
    /// …/editions/{editionId}</c> does, or the refusal.
    /// </summary>
    public static async Task<Results<Ok<EditionResponse>, ProblemHttpResult>> AnswerAsync(
        Guid competitionId, Guid editionId, GetEditionHandler read, HttpContext httpContext, Func<IfMatch, Task<ProblemHttpResult?>> change)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(change);
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (await change(ifMatch) is { } refusal)
        {
            return refusal;
        }

        return TypedResults.Ok(await ReadAsync(read, competitionId, editionId, httpContext.Response));
    }

    /// <summary>Answers the saved edition as <c>GET …/editions/{editionId}</c> does, with its <c>ETag</c>.</summary>
    public static async Task<EditionResponse> ReadAsync(
        GetEditionHandler read, Guid competitionId, Guid editionId, HttpResponse response)
    {
        // Saved and committed: the read is not cancelled with the request.
        var edition = await read.HandleAsync(competitionId, editionId, CancellationToken.None);
        edition.Value.SetETag(response);
        return edition.Value;
    }
}
