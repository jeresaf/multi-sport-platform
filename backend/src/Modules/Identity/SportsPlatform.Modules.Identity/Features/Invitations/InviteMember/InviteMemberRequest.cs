using System.Text.Json.Serialization;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Privacy;

namespace SportsPlatform.Modules.Identity.Features.Invitations.InviteMember;

/// <summary>
/// Invite a person to the tenant: their email and the roles they get, either as <c>roleCodes</c> (each tenant-wide) or as
/// <c>roles</c> (each with its scope, S08 D14); exactly one of the two.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InviteMemberRequest(
    [property: PersonalData(PersonalDataClass.Private)] string? Email,
    IReadOnlyList<string>? RoleCodes = null,
    IReadOnlyList<InviteRoleRequest?>? Roles = null);

/// <summary>
/// A role to invite with: its code and scope (<c>TENANT</c> when not sent, without <c>scopeId</c>; <c>TEAM</c> with the
/// team's ID; <c>COMPETITION</c> with the competition's ID).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InviteRoleRequest(string? Code, AssignmentScope? ScopeType = null, Guid? ScopeId = null);
