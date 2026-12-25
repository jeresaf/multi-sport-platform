using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.FixturePolicies.UpdateFixturePolicy;

/// <summary>
/// Replaces the tenant's fixture rules (S10 D11) under <c>operations.fixtures:&lt;tenantId&gt;</c> (D17), so of two first
/// changes the second reads the first's row. A sent <c>version</c> or <c>If-Match</c> that isn't the current one is
/// <c>FIXTURE_POLICY_CONCURRENCY_CONFLICT</c>. A request that changes nothing saves nothing (the Host still audits it).
/// </summary>
public sealed class UpdateFixturePolicyHandler(MatchOperationsDbContext context, ITenantContext tenantContext, AuditScope audit)
{
    public async Task<Result<FixturePolicyResponse>> HandleAsync(
        UpdateFixturePolicyRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("The fixture rules change under the request's tenant.");
        if (request is not
            {
                EntrantConflict: { } entrantConflict, EntrantGapMinutes: { } entrantGap,
                VenueConflict: { } venueConflict, VenueBufferMinutes: { } venueBuffer,
            })
        {
            throw new InvalidOperationException("Validate the request first.");
        }

        var rules = new FixtureRules(entrantConflict, entrantGap, venueConflict, venueBuffer);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        var policy = await context.Set<FixturePolicy>().SingleOrDefaultAsync(cancellationToken);
        var before = FixturePolicyResponse.From(context, policy);
        if (!RowVersion.IsSatisfied(before.Version, request.Version, ifMatch))
        {
            audit.Describe(FixturePoliciesEndpoints.EntityType, policy?.Id);
            return MatchOperationsErrors.FixturePolicyConcurrencyConflict;
        }

        var changed = true;
        if (policy is null)
        {
            policy = FixturePolicy.Create(rules);
            context.Add(policy);
        }
        else
        {
            changed = policy.Change(rules);
        }

        audit.Describe(
            FixturePoliciesEndpoints.EntityType,
            policy.Id,
            metadata: new FixturePolicyAuditMetadata(
                before.EntrantConflict, before.EntrantGapMinutes, before.VenueConflict, before.VenueBufferMinutes,
                entrantConflict, entrantGap, venueConflict, venueBuffer));
        if (changed)
        {
            var saved = await context.SaveChangesResultAsync(cancellationToken);
            if (saved.IsFailure)
            {
                return saved.Error;
            }

            // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
            await transaction.CommitAsync(CancellationToken.None);
        }

        return Result.Success(FixturePolicyResponse.From(context, policy));
    }
}
