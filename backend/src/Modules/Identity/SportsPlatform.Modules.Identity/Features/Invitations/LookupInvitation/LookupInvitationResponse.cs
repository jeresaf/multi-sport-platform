using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Privacy;

namespace SportsPlatform.Modules.Identity.Features.Invitations.LookupInvitation;

/// <summary>
/// A pending invitation as its invitee sees it: the tenant's display name, the invited email (the token proves the
/// invitee holds it), the roles' codes and the roles with their scopes and the scopes' names (S08 D14, S08-T5d3), when it expires, and whether the email has an account: if it does, the
/// invitee signs in with it before accepting; if not, they choose a password when accepting.
/// </summary>
public sealed record LookupInvitationResponse(
    string TenantDisplayName,
    [property: PersonalData(PersonalDataClass.Private)] string Email,
    IReadOnlyList<string> RoleCodes,
    IReadOnlyList<LookupInvitationRoleResponse> Roles,
    DateTimeOffset ExpiresAt,
    bool AccountExists);

/// <summary>
/// A role the invitation grants, as its invitee reads it: its code and scope (<c>TENANT</c> without <c>scopeId</c>, or
/// <c>TEAM</c> and the team) and the scope's name ("Kisaasi Kestrels FC Senior Men", S08-T5d3); <c>scopeName</c> is null
/// for a tenant-wide role or a scope whose module can't name it.
/// </summary>
public sealed record LookupInvitationRoleResponse(string Code, AssignmentScope ScopeType, Guid? ScopeId, string? ScopeName);
