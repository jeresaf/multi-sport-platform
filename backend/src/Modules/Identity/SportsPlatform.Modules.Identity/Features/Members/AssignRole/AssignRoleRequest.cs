using System.Text.Json.Serialization;
using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.Modules.Identity.Features.Members.AssignRole;

/// <summary>
/// A role to give a member: its code and scope (<c>TENANT</c> when not sent, without <c>scopeId</c>; <c>TEAM</c> with the
/// team's ID, S08 D14; <c>COMPETITION</c> with the competition's ID, S09 D17). <c>version</c>, when sent, must be the
/// membership's current one.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssignRoleRequest(
    string? RoleCode, AssignmentScope? ScopeType = null, Guid? ScopeId = null, uint? Version = null);
