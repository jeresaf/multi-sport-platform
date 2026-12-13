using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Organisations;

namespace SportsPlatform.Modules.Competitions.Features.Competitions;

/// <summary><c>/api/admin/v1/competitions</c> (S09 D18): the competitions of the request's tenant (<c>X-Tenant-Id</c>).</summary>
internal static class CompetitionsEndpoints
{
    public const string Tag = "Competitions";

    /// <summary>The audit entity type of a competition.</summary>
    public const string EntityType = "Competition";

    /// <summary>The route value every route on one competition is scoped by (S09 D15).</summary>
    public const string CompetitionIdRouteValue = "competitionId";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) => admin.MapGroup("/competitions").WithTags(Tag);

    public static string PathOf(Guid competitionId) => $"/api/admin/v1/competitions/{competitionId}";
}

/// <summary>What the changes to a tenant's competitions share (S09 D2): the lock, the name check, loading and answering.</summary>
internal static class CompetitionChanges
{
    /// <summary>The competition that holds a taken name, in the Problem Details of <c>COMPETITION_NAME_TAKEN</c>.</summary>
    public const string HeldByExtension = "heldBy";

    /// <summary>
    /// Holds <c>competition.competitions:&lt;tenantId&gt;</c> until the transaction ends: creates, updates and moves out
    /// of the archive queue on it while they check names and slugs and save.
    /// </summary>
    public static async Task LockCompetitionsAsync(CompetitionsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"competition.competitions:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    /// <summary>
    /// <c>COMPETITION_NAME_TAKEN</c> on <c>name</c>, with the holder in <c>heldBy</c>, when another competition of
    /// <paramref name="variant"/> that isn't archived has the name key of <paramref name="name"/>. Call under
    /// <see cref="LockCompetitionsAsync"/>.
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckNameAsync(
        CompetitionsDbContext context, string variant, string name, Guid? competitionId, CancellationToken cancellationToken)
    {
        var nameKey = Competition.NameKeyOf(name);
        var holder = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Variant == variant && c.NameKey == nameKey && c.Status != CompetitionStatus.Archived
                && c.Id != competitionId)
            .Select(c => new CompetitionHolderResponse(c.Id, c.Name))
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is null)
        {
            return null;
        }

        var problem = new FieldRefusal(CompetitionsErrors.CompetitionNameTaken, "name").ToProblem();
        problem.ProblemDetails.Extensions[HeldByExtension] = holder;
        return problem;
    }

    /// <summary>
    /// <c>COMPETITION_GOVERNING_ORGANISATION_INVALID</c> on <c>governingOrganisationId</c> unless it is an organisation of
    /// the tenant that isn't archived (owner, S09-T1a plan: any other status is accepted).
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckGoverningOrganisationAsync(
        IOrganisationDirectory organisations, Guid organisationId, CancellationToken cancellationToken)
    {
        var found = await organisations.GetSummariesAsync([organisationId], cancellationToken);
        return found.Count == 1 && found[0].Status != OrganisationStatus.Archived
            ? null
            : new FieldRefusal(CompetitionsErrors.CompetitionGoverningOrganisationInvalid, "governingOrganisationId").ToProblem();
    }

    /// <summary>
    /// The competition, its history loaded when <paramref name="withHistory"/>, or <c>COMPETITION_NOT_FOUND</c>, or
    /// <c>COMPETITION_CONCURRENCY_CONFLICT</c> when <paramref name="version"/> or <paramref name="ifMatch"/> names another
    /// version.
    /// </summary>
    public static async Task<(Competition? Competition, FieldRefusal? Refusal)> LoadAsync(
        CompetitionsDbContext context,
        Guid competitionId,
        uint? version,
        IfMatch ifMatch,
        bool withHistory,
        CancellationToken cancellationToken)
    {
        var query = context.Set<Competition>().AsQueryable();
        if (withHistory)
        {
            query = query.Include(c => c.StatusHistory);
        }

        var competition = await query.SingleOrDefaultAsync(c => c.Id == competitionId, cancellationToken);
        if (competition is null)
        {
            return (null, new(CompetitionsErrors.CompetitionNotFound));
        }

        return RowVersion.IsSatisfied(context.Entry(competition).Property<uint>(AuditColumns.Version).CurrentValue, version, ifMatch)
            ? (competition, null)
            : (null, new(CompetitionsErrors.CompetitionConcurrencyConflict));
    }

    /// <summary>Reads <c>If-Match</c>, runs <paramref name="change"/>, and answers the refusal or the saved competition.</summary>
    public static async Task<Results<Ok<CompetitionResponse>, ProblemHttpResult>> AnswerAsync(
        Guid competitionId,
        GetCompetitionHandler read,
        HttpRequest httpRequest,
        HttpResponse response,
        Func<IfMatch, Task<ProblemHttpResult?>> change)
    {
        if (!RowVersion.TryReadIfMatch(httpRequest, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (await change(ifMatch) is { } refusal)
        {
            return refusal;
        }

        // Saved and committed: the read is not cancelled with the request.
        var competition = await read.HandleAsync(competitionId, CancellationToken.None);
        competition.Value.SetETag(response);
        return TypedResults.Ok(competition.Value);
    }
}
