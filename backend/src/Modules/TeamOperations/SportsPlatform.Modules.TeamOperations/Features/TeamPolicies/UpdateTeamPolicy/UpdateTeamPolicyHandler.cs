using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Infrastructure.Configurations;

namespace SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.UpdateTeamPolicy;

/// <summary>
/// Replaces the tenant's team rules (S08 D11). The first change creates the row (the defaults are version 0); a sent
/// <c>version</c> or <c>If-Match</c> that isn't the current one, or a change saved by someone else in between (two first
/// changes meet the unique index), is <c>TEAM_POLICY_CONCURRENCY_CONFLICT</c>. A request that changes nothing saves
/// nothing (the Host still audits it). The rules apply to later requests only.
/// </summary>
public sealed class UpdateTeamPolicyHandler(TeamOperationsDbContext context, AuditScope audit)
{
    public async Task<Result<TeamPolicyResponse>> HandleAsync(
        UpdateTeamPolicyRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ifMatch);
        var concurrency = request.MembershipConcurrency!.Value;
        var clash = request.ShirtNumberClash!.Value;

        var policy = await context.Set<TeamPolicy>().SingleOrDefaultAsync(cancellationToken);
        var before = TeamPolicyResponse.From(context, policy);
        if (!RowVersion.IsSatisfied(before.Version, request.Version, ifMatch))
        {
            audit.Describe(TeamPoliciesEndpoints.EntityType, policy?.Id);
            return TeamOperationsErrors.TeamPolicyConcurrencyConflict;
        }

        var changed = true;
        if (policy is null)
        {
            policy = TeamPolicy.Create(concurrency, clash);
            context.Add(policy);
        }
        else
        {
            changed = policy.Change(concurrency, clash);
        }

        audit.Describe(
            TeamPoliciesEndpoints.EntityType,
            policy.Id,
            metadata: new TeamPolicyAuditMetadata(before.MembershipConcurrency, before.ShirtNumberClash, concurrency, clash));
        if (changed)
        {
            try
            {
                var saved = await context.SaveChangesResultAsync(cancellationToken);
                if (saved.IsFailure)
                {
                    return saved.Error;
                }
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: TeamPolicyConfiguration.TenantIndex,
            })
            {
                // Another first change was saved since this one read the defaults.
                return TeamOperationsErrors.TeamPolicyConcurrencyConflict;
            }
        }

        return Result.Success(TeamPolicyResponse.From(context, policy));
    }
}
