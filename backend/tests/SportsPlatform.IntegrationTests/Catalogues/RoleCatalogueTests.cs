using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Host.Catalogues;
using SportsPlatform.Host.Modules;
using SportsPlatform.Modules.Identity.Domain.Roles;

namespace SportsPlatform.IntegrationTests.Catalogues;

/// <summary><c>docs/generated/roles.md</c> and <c>contracts/roles.json</c> (S03 D9): who can do what.</summary>
public sealed class RoleCatalogueTests
{
    private static readonly RoleCatalogue _roles = new(IdentityRoles.All);

    [Fact]
    public void The_system_roles_are_the_platform_roles_then_the_tenant_roles_of_authorization_md()
    {
        _roles.Roles.Select(role => role.Code).ShouldBe(
        [
            "PLATFORM_ADMIN", "PLATFORM_SUPPORT",
            "TENANT_OWNER", "TENANT_ADMIN", "REGISTRAR", "COMPETITION_MANAGER", "RESULTS_OFFICER", "SCORER", "TEAM_MANAGER",
            "DATA_ENTRY", "VIEWER",
        ]);
    }

    // Owner (S03-T3): admin holds every platform action, support exactly the reads; a new platform action fails here.
    [Fact]
    public void Platform_admin_holds_every_platform_action_and_support_the_reads()
    {
        var platformActions = ActionCatalogue.Build(ModuleRegistry.All)
            .Where(entry => entry.Action.Scope == ActionScope.Platform)
            .Select(entry => entry.Action.Code.Value)
            .ToList();

        _roles.Find("PLATFORM_ADMIN").ShouldNotBeNull().Actions.ShouldBe(platformActions, ignoreOrder: true);
        _roles.Find("PLATFORM_SUPPORT").ShouldNotBeNull().Actions
            .ShouldBe(platformActions.Where(code => code.EndsWith(".read", StringComparison.Ordinal)), ignoreOrder: true);
    }

    // Owner (S03-T3): every role assigned tenant-wide reads the settings; owners and admins change them.
    [Fact]
    public void Tenant_roles_assigned_tenant_wide_read_the_settings_and_only_owners_and_admins_change_them()
    {
        var tenantRoles = _roles.Roles.Where(role => role.Scope == RoleScope.Tenant).ToList();

        tenantRoles.Where(role => role.Actions.Contains("tenant.settings.read")).Select(role => role.Code)
            .ShouldBe(tenantRoles.Where(role => role.AssignableAt.Contains(AssignmentScope.Tenant)).Select(role => role.Code));
        tenantRoles.Where(role => role.Actions.Contains("tenant.settings.update")).Select(role => role.Code)
            .ShouldBe([IdentityRoles.TenantOwner, IdentityRoles.TenantAdmin]);

        // S08 Q65: a team manager holds its team's read, images, memberships and staff, and no tenant-wide action; S09 D14: its
        // team's registrations (read, apply, submit, withdraw), never a decision; S09-T4a1/T4a2: its rosters' read, entries and submit, never a roster decision;
        // S10 D18: fixtures' read.
        _roles.Find(IdentityRoles.TeamManager).ShouldNotBeNull().Actions.Order(StringComparer.Ordinal).ShouldBe(
        [
            "fixture.read",
            "lineup.candidates",
            "lineup.read",
            "lineup.submit",
            "lineup.update",
            "player_membership.candidates",
            "player_membership.create",
            "player_membership.end",
            "player_membership.read",
            "player_membership.reinstate",
            "player_membership.suspend",
            "player_membership.update",
            "registration.create",
            "registration.read",
            "registration.submit",
            "registration.withdraw",
            "roster.candidates",
            "roster.eligibility.recheck",
            "roster.entry.add",
            "roster.entry.remove",
            "roster.entry.update",
            "roster.read",
            "roster.submit",
            "staff_assignment.candidates",
            "staff_assignment.create",
            "staff_assignment.end",
            "staff_assignment.read",
            "staff_assignment.reinstate",
            "staff_assignment.suspend",
            "team.badge.remove",
            "team.badge.set",
            "team.logo.remove",
            "team.logo.set",
            "team.read",
        ]);
    }

    [Fact]
    public void Every_role_assigned_tenant_wide_and_every_platform_role_reads_its_capabilities()
    {
        var tenantRoles = _roles.Roles.Where(role => role.Scope == RoleScope.Tenant).ToList();

        tenantRoles.Where(role => role.Actions.Contains("tenant.capabilities.read")).Select(role => role.Code)
            .ShouldBe(tenantRoles.Where(role => role.AssignableAt.Contains(AssignmentScope.Tenant)).Select(role => role.Code));
        _roles.Roles.Where(role => role.Actions.Contains("platform.capabilities.read")).Select(role => role.Code)
            .ShouldBe(_roles.Roles.Where(role => role.Scope == RoleScope.Platform).Select(role => role.Code));
    }

    // S03 D11: what stays open on a suspended or archived tenant is the owner's alone.
    [Fact]
    public void Only_the_tenant_owner_holds_the_actions_available_when_blocked()
    {
        var blockedActions = ActionCatalogue.Build(ModuleRegistry.All)
            .Where(entry => entry.Action.AvailableWhenBlocked)
            .Select(entry => entry.Action.Code.Value)
            .ToList();

        blockedActions.ShouldBe(["tenant.access.read"]);
        _roles.Roles.Where(role => role.Actions.Intersect(blockedActions).Any()).Select(role => role.Code)
            .ShouldBe([IdentityRoles.TenantOwner]);
    }

    [Fact]
    public void The_setup_roles_are_the_tenant_owner_and_admin_assigned_tenant_wide()
    {
        IdentityRoles.SetupRoles.ShouldBe([IdentityRoles.TenantOwner, IdentityRoles.TenantAdmin]);
        IdentityRoles.SetupRoles.ShouldAllBe(code => _roles.Find(code)!.AssignableAt.Contains(AssignmentScope.Tenant));
    }

    [Fact]
    public void Markdown_and_JSON_carry_every_field()
    {
        var markdown = RoleCatalogueExport.ToMarkdown(_roles);
        var json = RoleCatalogueExport.ToJson(_roles);

        markdown.ShouldContain("**Actions** is what a role grants today; **Description** is the role's purpose");
        markdown.ShouldContain("| `VIEWER` | TENANT | TENANT | `competition.read`, `contest.read`, `edition.read`, `fixture.read`, `fixture_policy.read`, `format.read`, `lineup.read`, `membership.read`, `organisation.read`, `person.read`, `player_membership.read`, `registration.read`, `roster.read`, `ruleset.read`, `sport.read`, `staff_assignment.read`, `stage.read`, `team.read`, `team_policy.read`, `tenant.capabilities.read`, `tenant.settings.read`, `tenant.sport.read`, `tenant.subscription.read`, `venue.read` | Read-only admin. |\n");
        markdown.ShouldContain("| `SCORER` | TENANT | TENANT, COMPETITION, CONTEST | `competition.read`, `contest.delay`, `contest.end`, `contest.interrupt`, `contest.read`, `contest.resume`, `contest.start`, `edition.read`, `fixture.read`, `format.read`, `lineup.candidates`, `lineup.late_change`, `lineup.read`, `lineup.submit`, `lineup.update`, `registration.read`, `roster.read`, `ruleset.read`, `sport.read`, `stage.read`, `tenant.capabilities.read`, `tenant.settings.read`, `tenant.sport.read` |");
        markdown.ShouldContain("| `TEAM_MANAGER` | TENANT | TEAM | `fixture.read`, `lineup.candidates`, `lineup.read`, `lineup.submit`, `lineup.update`, `player_membership.candidates`, `player_membership.create`, `player_membership.end`, `player_membership.read`, `player_membership.reinstate`, `player_membership.suspend`, `player_membership.update`, `registration.create`, `registration.read`, `registration.submit`, `registration.withdraw`, `roster.candidates`, `roster.eligibility.recheck`, `roster.entry.add`, `roster.entry.remove`, `roster.entry.update`, `roster.read`, `roster.submit`, `staff_assignment.candidates`, `staff_assignment.create`, `staff_assignment.end`, `staff_assignment.read`, `staff_assignment.reinstate`, `staff_assignment.suspend`, `team.badge.remove`, `team.badge.set`, `team.logo.remove`, `team.logo.set`, `team.read` |");
        markdown.ShouldContain("| `PLATFORM_SUPPORT` | PLATFORM | — | `plan.read`, `platform.audit.read`, `platform.capabilities.read`, `platform.outbox.read`, `platform.sport.read`, `subscription.read`, `tenant.read` |");
        markdown.ShouldNotContain("\r");
        json.ShouldNotContain("\r");
        json.ShouldEndWith("}\n");
        using var document = JsonDocument.Parse(json);
        var roles = document.RootElement.GetProperty("roles").EnumerateArray().ToList();
        roles.Select(role => role.GetProperty("code").GetString()).ShouldBe(_roles.Roles.Select(role => role.Code));
        var owner = roles.Single(role => role.GetProperty("code").GetString() == "TENANT_OWNER");
        owner.GetProperty("scope").GetString().ShouldBe("TENANT");
        owner.GetProperty("description").GetString().ShouldNotBeNullOrWhiteSpace();
        owner.GetProperty("assignableAt").EnumerateArray().Select(scope => scope.GetString()).ShouldBe(["TENANT"]);
        owner.GetProperty("actions").EnumerateArray().Select(action => action.GetString()).ShouldBe(
        [
            "athlete_profile.create", "athlete_profile.status.change", "athlete_profile.update", "competition.create", "competition.logo.remove", "competition.logo.set", "competition.read",
            "competition.status.change", "competition.update", "contest.abandon", "contest.cancel", "contest.delay", "contest.end", "contest.interrupt", "contest.official.assign", "contest.official.candidates", "contest.official.remove", "contest.postpone", "contest.read", "contest.readiness.override", "contest.reopen", "contest.resume", "contest.start", "contest.suspend", "edition.cancel", "edition.create", "edition.quick_create", "edition.read", "edition.registration.close",
            "edition.registration.open", "edition.rosters.lock", "edition.rules.amend", "edition.start", "edition.team_candidates", "edition.update", "fixture.create", "fixture.discard", "fixture.generate", "fixture.publish", "fixture.read", "fixture.reschedule", "fixture.schedule", "fixture.venue_candidates", "fixture_policy.read", "fixture_policy.update", "format.read", "invitation.revoke", "lineup.approve", "lineup.candidates", "lineup.late_change", "lineup.read", "lineup.return", "lineup.submit", "lineup.update", "membership.invite", "membership.read", "membership.remove", "membership.restore",
            "membership.suspend", "official_profile.create", "official_profile.status.change", "official_profile.update", "organisation.alias.add",
            "organisation.alias.remove", "organisation.create", "organisation.duplicate_check", "organisation.external_id.add",
            "organisation.external_id.end", "organisation.logo.remove", "organisation.logo.set", "organisation.parent.set", "organisation.read", "organisation.status.change", "organisation.update", "person.alias.add", "person.alias.remove", "person.archive", "person.consent.record", "person.consent.withdraw",
            "person.consent_evidence.upload", "person.create", "person.deactivate", "person.duplicate_check", "person.external_id.add",
            "person.external_id.end", "person.mark_deceased", "person.photo.remove", "person.photo.set", "person.public_profile.disable",
            "person.public_profile.enable", "person.reactivate", "person.read", "person.read_private", "person.unarchive", "person.update", "player_membership.candidates", "player_membership.create", "player_membership.end", "player_membership.read", "player_membership.reinstate",
            "player_membership.suspend", "player_membership.update", "registration.approve", "registration.candidates", "registration.create",
            "registration.disqualify", "registration.enter", "registration.read", "registration.reject", "registration.submit",
            "registration.waitlist", "registration.withdraw", "role.assign", "role.revoke", "roster.approve", "roster.candidates", "roster.eligibility.override", "roster.eligibility.recheck", "roster.entry.add", "roster.entry.remove", "roster.entry.update", "roster.lock", "roster.read", "roster.reopen", "roster.return", "roster.submit", "ruleset.read", "sport.read", "staff_assignment.candidates", "staff_assignment.create", "staff_assignment.end", "staff_assignment.read", "staff_assignment.reinstate", "staff_assignment.suspend", "staff_profile.create", "staff_profile.status.change",
            "staff_profile.update", "stage.draw.override", "stage.draw.run", "stage.publish", "stage.read", "stage.reopen", "team.alias.add", "team.alias.remove", "team.badge.remove", "team.badge.set", "team.create", "team.duplicate_check", "team.external_id.add", "team.external_id.end", "team.logo.remove", "team.logo.set", "team.read", "team.rename", "team.status.change", "team.update", "team_policy.read", "team_policy.update", "tenant.access.read", "tenant.capabilities.read", "tenant.settings.read", "tenant.settings.update", "tenant.sport.disable", "tenant.sport.enable", "tenant.sport.read",
            "tenant.subscription.read", "venue.alias.add", "venue.alias.remove", "venue.create", "venue.duplicate_check", "venue.external_id.add",
            "venue.external_id.end", "venue.read", "venue.status.change", "venue.update",
        ]);
    }
}
