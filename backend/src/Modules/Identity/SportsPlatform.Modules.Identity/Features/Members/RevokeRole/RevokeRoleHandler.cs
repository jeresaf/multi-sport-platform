using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Identity.Domain.Invitations;
using SportsPlatform.Modules.Identity.Domain.Memberships;
using SportsPlatform.Modules.Identity.Features.Invitations;

namespace SportsPlatform.Modules.Identity.Features.Members.RevokeRole;

/// <summary>
/// Revokes a member's role assignment; the row stays with who revoked it and when. Only an owner revokes
/// <c>TENANT_OWNER</c>, and never from the last active owner (<c>AUTH_LAST_OWNER</c>). Takes effect on the member's next
/// request. Also revokes, in the same save, the member's pending, unexpired invitations with roles they could give until
/// now (Q20): all of them once they can't invite, those with <c>TENANT_OWNER</c> once they aren't an owner.
/// </summary>
public sealed class RevokeRoleHandler(
    MemberChanges changes, SentInvitations invitations, ICurrentActor actor, AuditScope audit, TimeProvider timeProvider)
{
    public async Task<Result<MemberResponse>> HandleAsync(
        Guid membershipId, Guid assignmentId, uint? version, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var sent = await invitations.PendingByAsync(membershipId, now, cancellationToken);
        return await changes.ApplyAsync(
            membershipId,
            reason: null,
            version,
            ifMatch,
            membership => ImpactOf(membership, assignmentId),
            membership => Revoke(membership, assignmentId, sent, now),
            cancellationToken);
    }

    private Result Revoke(TenantMembership membership, Guid assignmentId, List<Invitation> sent, DateTimeOffset now)
    {
        // What they couldn't give before isn't theirs as a member: an owner invitation from the platform console stays.
        var given = sent.Where(invitation => invitations.MayGive(membership.ActiveRoles, invitation)).ToList();
        var revoked = membership.RevokeRole(assignmentId, actor, now);
        if (revoked.IsFailure)
        {
            return revoked;
        }

        var lost = given.Where(invitation => !invitations.MayGive(membership.ActiveRoles, invitation)).ToList();
        if (lost.Count > 0)
        {
            audit.Describe(metadata: SentInvitations.Revoke(lost, actor, now));
        }

        return revoked;
    }

    private static OwnerImpact ImpactOf(TenantMembership membership, Guid assignmentId)
    {
        // A removed membership is no one's owner: the state machine refuses the change, whoever asks.
        if (membership.Status == MembershipStatus.Removed
            || membership.ActiveRoles.SingleOrDefault(a => a.Id == assignmentId) is not { } assignment
            || !MemberChanges.IsOwnerRole(assignment))
        {
            return OwnerImpact.None;
        }

        return membership.Status == MembershipStatus.Active ? OwnerImpact.RemovesOwner : OwnerImpact.ChangesOwner;
    }
}
