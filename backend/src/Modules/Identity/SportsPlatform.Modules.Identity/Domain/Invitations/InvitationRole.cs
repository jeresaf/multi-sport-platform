using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Identity.Domain.Invitations;

/// <summary>
/// A role an invitation grants and where (<c>identity.invitation_roles</c>, tenant-owned, append-only, S08 D14): tenant-wide
/// (<see cref="ScopeId"/> null) or at one team. Accepting assigns it as invited. <see cref="Ordinal"/> keeps the order the
/// inviter gave.
/// </summary>
public sealed class InvitationRole : Entity, ITenantOwned
{
    private InvitationRole()
    {
        RoleCode = null!;
    }

    internal InvitationRole(Guid invitationId, int ordinal, string roleCode, AssignmentScope scopeType, Guid? scopeId)
        : base(NewId())
    {
        InvitationId = invitationId;
        Ordinal = ordinal;
        RoleCode = roleCode;
        ScopeType = scopeType;
        ScopeId = scopeId;
    }

    public Guid TenantId { get; private set; }

    public Guid InvitationId { get; private set; }

    /// <summary>The role's place in the invitation, from 0.</summary>
    public int Ordinal { get; private set; }

    public string RoleCode { get; private set; }

    public AssignmentScope ScopeType { get; private set; }

    /// <summary>The team (or other resource); null for <see cref="AssignmentScope.Tenant"/>.</summary>
    public Guid? ScopeId { get; private set; }

    /// <summary>
    /// A role for <paramref name="invitationId"/>, unchecked. An invitation makes its own (<see cref="Invitation.Create"/>);
    /// this is public for the isolation harness, which points one at another tenant's invitation.
    /// </summary>
    public static InvitationRole For(Guid invitationId, int ordinal, string roleCode, AssignmentScope scopeType, Guid? scopeId) =>
        new(invitationId, ordinal, roleCode, scopeType, scopeId);
}
