using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;

namespace SportsPlatform.Modules.Identity.Features.Account.GetMe;

/// <summary>The signed-in user: their own email, platform roles and the tenants they are an active member of.</summary>
public sealed record MeResponse(
    Guid Id,
    [property: PersonalData(PersonalDataClass.Private)] string Email,
    IReadOnlyList<string> PlatformRoles,
    IReadOnlyList<MeTenantResponse> Tenants);

/// <summary>
/// A tenant the user is an active member of: its slug (the workspace URL), display name and status, the codes of the
/// roles they hold there (any scope), and <c>assignments</c>, each role with its scope (<c>TENANT</c> without
/// <c>scopeId</c>, or <c>TEAM</c> and the team, S08 D14), so a member whose roles are all at teams finds their teams. Every status is listed. A <c>SUSPENDED</c> or <c>ARCHIVED</c> tenant's workspace is
/// blocked, and its owner can read why; a <c>PROVISIONING</c> tenant's opens only for those setting it up (others get
/// <c>TENANT_PROVISIONING</c>).
/// </summary>
public sealed record MeTenantResponse(
    Guid TenantId,
    string Slug,
    string DisplayName,
    TenantStatus Status,
    IReadOnlyList<string> Roles,
    IReadOnlyList<MeAssignmentResponse> Assignments);

/// <summary>A role the user holds in the tenant and where.</summary>
public sealed record MeAssignmentResponse(string RoleCode, AssignmentScope ScopeType, Guid? ScopeId);
