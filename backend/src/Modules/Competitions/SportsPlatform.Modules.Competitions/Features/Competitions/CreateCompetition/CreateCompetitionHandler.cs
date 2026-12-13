using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Competitions.Infrastructure.Configurations;
using SportsPlatform.Modules.Registry.Contracts.Organisations;
using SportsPlatform.Modules.Tenancy.Contracts.Sports;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.CreateCompetition;

/// <summary>
/// Creates a competition (S09 D2). The variant must be enabled for the tenant (<c>COMPETITION_SPORT_NOT_ENABLED</c>),
/// then the details' own rules. In a transaction holding <c>competition.competitions:&lt;tenantId&gt;</c>, the name is
/// checked against the variant's competitions that aren't archived (<c>COMPETITION_NAME_TAKEN</c>) and the first free
/// slug is proposed from the name (<c>-2</c>, <c>-3</c>… on a clash). Two creates of one name queue on the lock and the
/// second is refused.
/// </summary>
public sealed class CreateCompetitionHandler(
    CompetitionsDbContext context,
    IEnabledSports enabledSports,
    IOrganisationDirectory organisations,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(Guid? CompetitionId, ProblemHttpResult? Refusal)> HandleAsync(
        CreateCompetitionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A competition is created under the request's tenant.");

        // Described before anything can refuse, so a refused create is audited.
        audit.Describe(CompetitionsEndpoints.EntityType);

        var variant = request.Variant!.Trim();
        if (!await enabledSports.IsEnabledAsync(variant, cancellationToken))
        {
            return (null, new FieldRefusal(CompetitionsErrors.CompetitionSportNotEnabled, "variant").ToProblem());
        }

        var (details, refusal) = await CompetitionDetailsRules.CheckAsync(request, null, organisations, cancellationToken);
        if (details is null)
        {
            return (null, refusal);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await CompetitionChanges.LockCompetitionsAsync(context, tenantId, cancellationToken);

        // Read after the lock: a new statement, so in READ COMMITTED it sees every competition committed before it.
        if (await CompetitionChanges.CheckNameAsync(context, variant, details.Name, null, cancellationToken) is { } taken)
        {
            return (null, taken);
        }

        var competition = Competition.Create(
            variant, details, await SlugAsync(details.Name, cancellationToken), actor, timeProvider.GetUtcNow());
        context.Add(competition);
        audit.Describe(entityId: competition.Id);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: CompetitionConfiguration.NameKeyIndex,
        })
        {
            // Not reachable while every write of a name holds the lock; kept so a missed lock can't answer 500.
            return (null, new FieldRefusal(CompetitionsErrors.CompetitionNameTaken, "name").ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (competition.Id, null);
    }

    // The first free slug proposed from the name, among every competition of the tenant (archived ones included).
    private async Task<string> SlugAsync(string name, CancellationToken cancellationToken)
    {
        var proposal = Competition.ProposeSlug(name);
        var prefix = proposal + "-";
        var taken = (await context.Set<Competition>().AsNoTracking()
                .Where(c => c.Slug == proposal || c.Slug.StartsWith(prefix))
                .Select(c => c.Slug)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var number = 1;
        while (taken.Contains(Slugs.WithSuffix(proposal, number)))
        {
            number++;
        }

        return Slugs.WithSuffix(proposal, number);
    }
}
