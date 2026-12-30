using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Identity.Features.Invitations.Acceptance;
using SportsPlatform.Modules.Identity.Infrastructure;
using SportsPlatform.Modules.Identity.Infrastructure.Users;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;

namespace SportsPlatform.Modules.Identity.Features.Invitations.LookupInvitation;

/// <summary>
/// <c>invitation.read</c> (S03-T4c2): what an invitation link is for, refused as accepting it would be (unknown,
/// revoked, expired or accepted token; an inviter who may no longer give its roles, Q20; archived tenant). Changes nothing. A scoped role is named by its scope's module
/// (<see cref="ScopeChains.NamesAsync"/>, S08-T5d3) under the invitation's tenant, set by <see cref="InvitationByToken"/>.
/// </summary>
public sealed class LookupInvitationHandler(
    InvitationByToken invitations, SentInvitations sentInvitations, IdentityDbContext context, ITenantDirectory tenants, ScopeChains scopeChains,
    TimeProvider timeProvider)
{
    public async Task<Result<LookupInvitationResponse>> HandleAsync(LookupInvitationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await invitations.FindAsync(request.Token!, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var invitation = found.Value;
        var usable = invitation.CheckUsableAt(timeProvider.GetUtcNow());
        if (usable.IsFailure)
        {
            return usable.Error!;
        }

        if (!await sentInvitations.InviterMayStillGiveAsync(invitation, cancellationToken))
        {
            return IdentityErrors.InvitationTokenInvalid;
        }

        var tenant = await tenants.GetByIdAsync(invitation.TenantId, cancellationToken);
        if (tenant.IsFailure)
        {
            // Tenants are never deleted (history over overwrite): an invitation's tenant always exists.
            throw new InvalidOperationException($"The tenant {invitation.TenantId} of invitation {invitation.Id} was not found.");
        }

        if (tenant.Value.Status == TenantStatus.Archived)
        {
            return IdentityErrors.TenantArchived;
        }

        var accountExists = await context.Set<User>().AnyAsync(u => u.NormalizedEmail == invitation.NormalizedEmail, cancellationToken);
        var names = await scopeChains.NamesAsync(
            invitation.Roles.Where(r => r.ScopeId is not null).Select(r => new ScopeRef(r.ScopeType, r.ScopeId!.Value)), cancellationToken);
        IReadOnlyList<LookupInvitationRoleResponse> roles = [.. invitation.Roles.Select(role => new LookupInvitationRoleResponse(
            role.RoleCode, role.ScopeType, role.ScopeId,
            role.ScopeId is { } scopeId ? names.GetValueOrDefault(new ScopeRef(role.ScopeType, scopeId)) : null))];
        return Result.Success(new LookupInvitationResponse(
            tenant.Value.DisplayName, invitation.Email, invitation.RoleCodes, roles, invitation.ExpiresAt, accountExists));
    }
}
