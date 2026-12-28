using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Identity.Domain.Memberships;
using SportsPlatform.Modules.Identity.Domain.Roles;

namespace SportsPlatform.Modules.Identity.Features.Members.AssignRole;

/// <summary>
/// Gives a member a tenant role, tenant-wide or at one resource (S08 D14). An unknown role, a platform role or a scope
/// the role can't be held at is <c>AUTH_ROLE_NOT_ASSIGNABLE</c>; a resource its module doesn't know in the tenant (an
/// unknown, another tenant's or an archived team or competition, S09 D17; a draft contest, or one that is over or off, S11 D1) is
/// <c>AUTH_SCOPE_NOT_FOUND</c>. Only an owner grants <c>TENANT_OWNER</c>. Takes effect on the member's next request.
/// </summary>
public sealed class AssignRoleHandler(
    MemberChanges changes, RoleCatalogue roles, ScopeChains scopeChains, ICurrentActor actor, TimeProvider timeProvider)
{
    public async Task<Result<MemberResponse>> HandleAsync(
        Guid membershipId, AssignRoleRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scopeType = request.ScopeType ?? AssignmentScope.Tenant;
        if (roles.Find(request.RoleCode!) is not { } role || !RoleAssignment.IsAssignable(role, scopeType, request.ScopeId))
        {
            return IdentityErrors.RoleNotAssignable;
        }

        // Asked before the membership is loaded (the change runs inside it), and answered only from the change: an unknown
        // member, a stale version and a removed membership are refused first, as for any other assignment. A team or
        // competition archived between this read and the save keeps the assignment, as one archived later does (D14;
        // review #152 R2). A role already held at a team or competition archived since, or a contest over since, is
        // AUTH_SCOPE_NOT_FOUND, not ALREADY_ASSIGNED: it takes no role now (review #152 R3).
        var scopeFound = scopeType == AssignmentScope.Tenant
            || await scopeChains.ExistsAsync(new ScopeRef(scopeType, request.ScopeId!.Value), cancellationToken);

        return await changes.ApplyAsync(
            membershipId,
            reason: null,
            request.Version,
            ifMatch,
            _ => role.Code == IdentityRoles.TenantOwner ? OwnerImpact.ChangesOwner : OwnerImpact.None,
            membership => membership.Status == MembershipStatus.Removed || scopeFound
                ? (Result)membership.AssignRole(role, scopeType, request.ScopeId, actor, timeProvider.GetUtcNow())
                : Result.Failure(IdentityErrors.ScopeNotFound),
            cancellationToken);
    }
}
