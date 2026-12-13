using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Organisations;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.UpdateCompetition;

/// <summary>
/// Replaces a competition's details (S09 D2) in a transaction holding <c>competition.competitions:&lt;tenantId&gt;</c>:
/// an archived competition takes no change (<c>COMPETITION_ARCHIVED</c>); a new name is checked against the variant's
/// other competitions that aren't archived (<c>COMPETITION_NAME_TAKEN</c>); a governing organisation is checked only
/// when the request sets or changes it. The version guards the change.
/// </summary>
public sealed class UpdateCompetitionHandler(
    CompetitionsDbContext context,
    IOrganisationDirectory organisations,
    ITenantContext tenantContext,
    AuditScope audit)
{
    /// <summary>Null when saved and committed; otherwise the refusal.</summary>
    public async Task<ProblemHttpResult?> HandleAsync(
        Guid competitionId, UpdateCompetitionRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A competition is changed under the request's tenant.");
        audit.Describe(CompetitionsEndpoints.EntityType, competitionId);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await CompetitionChanges.LockCompetitionsAsync(context, tenantId, cancellationToken);

        // Read after the lock: a new statement, so in READ COMMITTED it sees every change committed before it.
        var (competition, notLoaded) = await CompetitionChanges.LoadAsync(
            context, competitionId, request.Version, ifMatch, withHistory: false, cancellationToken);
        if (competition is null)
        {
            return notLoaded!.ToProblem();
        }

        var accepts = competition.EnsureNotArchived();
        if (accepts.IsFailure)
        {
            return accepts.Error.ToProblem();
        }

        var (details, refusal) = await CompetitionDetailsRules.CheckAsync(
            request, competition.GoverningOrganisationId, organisations, cancellationToken);
        if (details is null)
        {
            return refusal;
        }

        if (Competition.NameKeyOf(details.Name) != competition.NameKey
            && await CompetitionChanges.CheckNameAsync(context, competition.Variant, details.Name, competition.Id, cancellationToken) is { } taken)
        {
            return taken;
        }

        var updated = competition.Update(details);
        if (updated.IsFailure)
        {
            return updated.Error.ToProblem();
        }

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }
}
