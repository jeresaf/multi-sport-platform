using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Identity.Features.Authorization;

namespace SportsPlatform.UnitTests.Identity;

/// <summary>
/// <see cref="HeldRoles.Allows"/> for an action granted to every member (S08 D14, Q61): any tenant role at any scope
/// allows it; a platform role and no role don't.
/// </summary>
public sealed class HeldRolesTests
{
    private static readonly ActionDefinition _settingsRead = new(
        "tenant.settings.read", "View the settings.", ActionScope.Tenant, AuditRequirement.Required, "S02", [AssignmentScope.Tenant],
        availableWhenReadOnly: true, grantedToEveryMember: true);

    private static readonly ActionDefinition _peopleRead = new(
        "person.read", "View people.", ActionScope.Tenant, AuditRequirement.Required, "S06", [AssignmentScope.Tenant],
        availableWhenReadOnly: true);

    private static readonly IReadOnlySet<ScopeRef> _noResource = new HashSet<ScopeRef>();

    private static RoleDefinition Role(string code) => IdentityRoles.All.Single(role => role.Code == code);

    [Fact]
    public void A_team_role_alone_allows_what_every_member_reads_and_nothing_tenant_wide_else()
    {
        var held = new HeldRoles([new HeldRole(Role(IdentityRoles.TeamManager), AssignmentScope.Team, Guid.CreateVersion7())]);

        held.Allows(_settingsRead, _noResource).ShouldBeTrue();
        held.Allows(_peopleRead, _noResource).ShouldBeFalse();
    }

    [Fact]
    public void No_role_and_a_platform_role_allow_none_of_it()
    {
        HeldRoles.None.Allows(_settingsRead, _noResource).ShouldBeFalse();
        new HeldRoles([new HeldRole(Role("PLATFORM_SUPPORT"), ScopeType: null, ScopeId: null)])
            .Allows(_settingsRead, _noResource).ShouldBeFalse();
    }
}
