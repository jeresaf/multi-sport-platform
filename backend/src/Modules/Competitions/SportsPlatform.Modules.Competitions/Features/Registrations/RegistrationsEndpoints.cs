using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Registrations.GetRegistration;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Competitions.Infrastructure.Configurations;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;

namespace SportsPlatform.Modules.Competitions.Features.Registrations;

/// <summary>
/// <c>/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations</c> (S09 D8, D15, D18): the
/// competition's side of an edition's registrations. The team's side is <see cref="TeamDoor.TeamRegistrationsEndpoints"/>.
/// </summary>
internal static class RegistrationsEndpoints
{
    /// <summary>The audit entity type of a registration.</summary>
    public const string EntityType = "Registration";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder editions) =>
        editions.MapGroup("/{editionId:guid}/registrations").WithTags(CompetitionsEndpoints.Tag);

    public static string PathOf(Guid competitionId, Guid editionId, Guid registrationId) =>
        $"{EditionsEndpoints.PathOf(competitionId, editionId)}/registrations/{registrationId}";
}

/// <summary>
/// What the changes to a tenant's registrations share (S09 D8, D22): the lock, the competition, edition and team checks,
/// the entrant limit, loading, saving and answering. Every change runs in one transaction under
/// <c>competition.registrations:&lt;tenantId&gt;</c>, with share locks on the competition's and the edition's rows, so an
/// archive or an edition move that starts meanwhile waits for it. A single-contest edition's two entrants come with the
/// edition itself, which nothing else sees yet, so without that lock (S10 D20).
/// </summary>
internal static class RegistrationChanges
{
    /// <summary>The registration that holds the team's place, in the Problem Details of <c>REGISTRATION_EXISTS</c>.</summary>
    public const string CurrentExtension = "current";

    /// <summary>The field a team refusal names in a direct entry.</summary>
    public const string TeamField = "teamId";

    /// <summary>
    /// Holds <c>competition.registrations:&lt;tenantId&gt;</c> until the transaction ends (D22): one registration per team
    /// and edition, and the entrant limit.
    /// </summary>
    public static async Task LockRegistrationsAsync(CompetitionsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"competition.registrations:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    /// <summary>
    /// The competition's variant under a share lock on its row, or <c>COMPETITION_NOT_FOUND</c>, or
    /// <c>COMPETITION_ARCHIVED</c> (an archived competition's editions take no change, as in S09-T2b).
    /// </summary>
    public static async Task<(string? Variant, ProblemHttpResult? Refusal)> LockCompetitionAsync(
        CompetitionsDbContext context, Guid competitionId, CancellationToken cancellationToken)
    {
        var competition = await context.Set<Competition>()
            .FromSql($"SELECT * FROM competition.competitions WHERE id = {competitionId} FOR SHARE")
            .AsNoTracking()
            .Select(c => new { c.Variant, c.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (competition is null)
        {
            return (null, CompetitionsErrors.CompetitionNotFound.ToProblem());
        }

        return competition.Status == CompetitionStatus.Archived
            ? (null, CompetitionsErrors.CompetitionArchived.ToProblem())
            : (competition.Variant, null);
    }

    /// <summary>
    /// The edition of <paramref name="competitionId"/> under a share lock on its row (not tracked: a registration's
    /// change doesn't change the edition), or <c>EDITION_NOT_FOUND</c>.
    /// </summary>
    public static async Task<(Edition? Edition, ProblemHttpResult? Refusal)> LockEditionAsync(
        CompetitionsDbContext context, Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await context.Set<Edition>()
            .FromSql($"SELECT *, xmin FROM competition.editions WHERE id = {editionId} FOR SHARE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return edition is null || edition.CompetitionId != competitionId
            ? (null, CompetitionsErrors.EditionNotFound.ToProblem())
            : (edition, null);
    }

    /// <summary>
    /// The team, or the refusal on <paramref name="field"/> (null for a registration's own team): not in the tenant
    /// (<c>REGISTRATION_TEAM_NOT_FOUND</c>), of another variant (<c>REGISTRATION_TEAM_VARIANT_MISMATCH</c>), or neither
    /// <c>ACTIVE</c> nor <c>INACTIVE</c> (<c>REGISTRATION_TEAM_UNAVAILABLE</c>).
    /// </summary>
    public static async Task<FieldRefusal?> CheckTeamAsync(
        ITeamDirectory teams, Guid teamId, string variant, string? field, CancellationToken cancellationToken) =>
        CheckTeam((await teams.GetSummariesAsync([teamId], null, cancellationToken)).SingleOrDefault(), variant, field);

    /// <summary><see cref="CheckTeamAsync"/> on a team already read (null when not in the tenant).</summary>
    public static FieldRefusal? CheckTeam(TeamSummary? team, string variant, string? field)
    {
        if (team is null)
        {
            return new(CompetitionsErrors.RegistrationTeamNotFound, field);
        }

        if (!string.Equals(team.Variant, variant, StringComparison.Ordinal))
        {
            return new(CompetitionsErrors.RegistrationTeamVariantMismatch, field);
        }

        return team.Status is TeamStatus.Active or TeamStatus.Inactive
            ? null
            : new(CompetitionsErrors.RegistrationTeamUnavailable, field);
    }

    /// <summary>
    /// <c>REGISTRATION_EXISTS</c> on <paramref name="field"/> (null when the team is the route's), with the holder in
    /// <c>current</c>, when the team has a registration for the edition that holds a place. Call under
    /// <see cref="LockRegistrationsAsync"/>.
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckPlaceAsync(
        CompetitionsDbContext context, Guid editionId, Guid teamId, string? field, CancellationToken cancellationToken)
    {
        var holder = await context.Set<Registration>().AsNoTracking()
            .Where(r => r.EditionId == editionId && r.TeamId == teamId
                && r.Status != RegistrationStatus.Withdrawn && r.Status != RegistrationStatus.Rejected)
            .Select(r => new RegistrationHolderResponse(r.Id, r.Status))
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is null)
        {
            return null;
        }

        var problem = new FieldRefusal(CompetitionsErrors.RegistrationExists, field).ToProblem();
        problem.ProblemDetails.Extensions[CurrentExtension] = holder;
        return problem;
    }

    /// <summary>
    /// <c>EDITION_ENTRANTS_FULL</c> when the edition already has as many entrants as its format's <c>participants.max</c>
    /// (D8). Call under <see cref="LockRegistrationsAsync"/>.
    /// </summary>
    public static async Task<ProblemHttpResult?> CheckEntrantLimitAsync(
        CompetitionsDbContext context, IFormatDefinitions formats, Edition edition, CancellationToken cancellationToken)
    {
        var format = await formats.GetAsync(edition.RulesFormatCode, edition.RulesFormatVersion, cancellationToken)
            ?? throw new InvalidOperationException("An edition's format was resolved when its rules were, so it exists.");
        var entrants = await context.Set<Registration>()
            .CountAsync(r => r.EditionId == edition.Id && r.Status == RegistrationStatus.Approved, cancellationToken);
        return entrants < format.Participants.Max
            ? null
            : CompetitionsErrors.EditionEntrantsFull.ToProblem(
                format.Participants.Max == 1 ? "The format takes 1 entrant." : $"The format takes {format.Participants.Max} entrants.");
    }

    /// <summary>
    /// The registration of <paramref name="editionId"/>, or <c>REGISTRATION_NOT_FOUND</c> (another edition's too: the
    /// route's IDs must belong together, D15), or <c>REGISTRATION_CONCURRENCY_CONFLICT</c> when <paramref name="version"/>
    /// or <paramref name="ifMatch"/> names another version.
    /// </summary>
    public static async Task<(Registration? Registration, ProblemHttpResult? Refusal)> LoadAsync(
        CompetitionsDbContext context, Guid editionId, Guid registrationId, uint? version, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var registration = await context.Set<Registration>()
            .SingleOrDefaultAsync(r => r.Id == registrationId && r.EditionId == editionId, cancellationToken);
        if (registration is null)
        {
            return (null, CompetitionsErrors.RegistrationNotFound.ToProblem());
        }

        return RowVersion.IsSatisfied(context.Entry(registration).Property<uint>(AuditColumns.Version).CurrentValue, version, ifMatch)
            ? (registration, null)
            : (null, CompetitionsErrors.RegistrationConcurrencyConflict.ToProblem());
    }

    /// <summary>
    /// Saves a registration change. Two entries of one team that miss each other's lock (never while every write holds
    /// it) meet the unique index: the second answers <c>REGISTRATION_EXISTS</c> instead of 500.
    /// </summary>
    public static async Task<Result> SaveAsync(CompetitionsDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await context.SaveChangesResultAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: RegistrationConfiguration.PlaceIndex,
        })
        {
            return Result.Failure(CompetitionsErrors.RegistrationExists);
        }
    }

    /// <summary>
    /// Reads <c>If-Match</c>, runs <paramref name="change"/> and answers the saved registration as <c>GET
    /// …/registrations/{registrationId}</c> does, or the refusal.
    /// </summary>
    public static async Task<Results<Ok<RegistrationResponse>, ProblemHttpResult>> AnswerAsync(
        Guid competitionId,
        Guid editionId,
        Guid registrationId,
        GetRegistrationHandler read,
        HttpContext httpContext,
        Func<IfMatch, Task<ProblemHttpResult?>> change)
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

        return TypedResults.Ok(await ReadAsync(read, competitionId, editionId, registrationId, httpContext.Response));
    }

    /// <summary>Answers the saved registration as <c>GET …/registrations/{registrationId}</c> does, with its <c>ETag</c>.</summary>
    public static async Task<RegistrationResponse> ReadAsync(
        GetRegistrationHandler read, Guid competitionId, Guid editionId, Guid registrationId, HttpResponse response)
    {
        // Saved and committed: the read is not cancelled with the request.
        var registration = await read.HandleAsync(competitionId, editionId, registrationId, CancellationToken.None);
        registration.Value.SetETag(response);
        return registration.Value;
    }
}
