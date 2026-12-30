using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Identity.Domain.Invitations;
using SportsPlatform.Modules.Identity.Domain.Memberships;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Identity.Features.Authorization;
using SportsPlatform.Modules.Identity.Infrastructure;

namespace SportsPlatform.Modules.Identity.Features.Invitations;

/// <summary>The invitations a member change revoked (Q20): IDs only, never the emails.</summary>
public sealed record RevokedInvitationsAuditMetadata(IReadOnlyList<Guid> RevokedInvitationIds);

/// <summary>
/// An invitation lasts only while its inviter may give its roles (Q20): the pending ones a member sent, for the member
/// changes that revoke them, and the check when one is used, for one sent at the same instant as such a change.
/// </summary>
public sealed class SentInvitations(IdentityDbContext context, RoleCatalogue roles, Permissions permissions)
{
    /// <summary>The request's tenant's (RLS) pending, unexpired invitations sent by the membership's user, tracked.</summary>
    public Task<List<Invitation>> PendingByAsync(Guid membershipId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var inviter = context.Set<TenantMembership>().Where(m => m.Id == membershipId).Select(m => m.UserId);
        return context.Set<Invitation>()
            .Where(i => i.Status == InvitationStatus.Pending && i.ExpiresAt > now && inviter.Contains(i.InvitedBy))
            .OrderBy(i => i.Id)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Revokes invitations <see cref="PendingByAsync"/> loaded at <paramref name="now"/>.</summary>
    public static RevokedInvitationsAuditMetadata Revoke(IReadOnlyList<Invitation> pending, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pending);
        foreach (var invitation in pending)
        {
            if (invitation.Revoke(actor, now).IsFailure)
            {
                throw new InvalidOperationException($"Invitation {invitation.Id} was loaded as pending and unexpired.");
            }
        }

        return new RevokedInvitationsAuditMetadata([.. pending.Select(invitation => invitation.Id)]);
    }

    /// <summary>Whether a member holding these roles may invite with the invitation's: <c>membership.invite</c>, and an owner for an owner.</summary>
    public bool MayGive(IEnumerable<RoleAssignment> held, Invitation invitation)
    {
        ArgumentNullException.ThrowIfNull(held);
        return MayGive(held.Where(a => a.ScopeType == AssignmentScope.Tenant).Select(a => roles.Find(a.RoleCode)).OfType<RoleDefinition>(), invitation);
    }

    /// <summary>
    /// Whether the inviter may still give the invitation's roles: the system, an active member as above, or platform staff
    /// who may invite a tenant's owner. Run under the invitation's tenant.
    /// </summary>
    public async Task<bool> InviterMayStillGiveAsync(Invitation invitation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invitation);
        var inviter = new Inviter(invitation.InvitedBy);
        if (inviter.Kind == ActorKind.System)
        {
            return true;
        }

        var member = await permissions.TenantRolesAsync(inviter, invitation.TenantId, cancellationToken);
        if (MayGive(member.Held.Where(h => h.ScopeType == AssignmentScope.Tenant).Select(h => h.Role), invitation))
        {
            return true;
        }

        return invitation.RoleCodes is [IdentityRoles.TenantOwner]
            && (await permissions.PlatformRolesAsync(inviter, cancellationToken)).Held
                .Any(h => h.Role.Actions.Contains(IdentityActions.TenantOwnerInvite.Code.Value));
    }

    private static bool MayGive(IEnumerable<RoleDefinition> tenantWide, Invitation invitation)
    {
        var held = tenantWide.ToList();
        return held.Any(role => role.Actions.Contains(IdentityActions.MembershipInvite.Code.Value))
            && (!InvitationRules.InvitesOwner(invitation) || held.Any(role => role.Code == IdentityRoles.TenantOwner));
    }
}

/// <summary>Whoever sent an invitation: a user, or the system for seeds. Accepting grants the roles in their name.</summary>
internal sealed record Inviter(Guid ActorId) : ICurrentActor
{
    public ActorKind Kind => ActorId == SystemActor.Id ? ActorKind.System : ActorKind.User;
}
