using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.InvitationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Identity;

/// <summary>
/// The migration that stores each invited role with its scope (S08-T3b) keeps the roles of invitations saved before it,
/// tenant-wide and in their order, in every tenant, through forced RLS. It migrates Identity down (the roles go back to
/// <c>role_codes</c>) and up again; the database ends at the latest migration whatever happens.
/// </summary>
public sealed class InvitationRolesMigrationTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _before = "20261020065644_AcceptInvitations";

    [Fact]
    public async Task Invitations_saved_before_the_migration_keep_their_roles_tenant_wide_and_in_order()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        var grace = await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        var agnes = await CreateMemberAsync(App.Services, elssc, "agnes.namutebi@elssc.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        using var kmsaOwner = App.ClientFor(grace.UserId, kmsa);
        using var elsscOwner = App.ClientFor(agnes.UserId, elssc);
        var brian = await kmsaOwner.InvitedAsync("brian.ssemakula@kmsa.example", Ct, IdentityRoles.Viewer, IdentityRoles.Registrar);
        var esther = await elsscOwner.InvitedAsync("esther.nabirye@elssc.example", Ct, IdentityRoles.ResultsOfficer);

        try
        {
            await MigrateAsync(_before);
            (await QueryAsync(
                DatabaseRoles.Migrator,
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'identity' AND table_name = 'invitation_roles'",
                r => r.GetInt64(0))).ShouldBe([0L]);
            (await QueryAsync(
                DatabaseRoles.Platform,
                "SELECT id, array_to_string(role_codes, ',') FROM identity.invitations",
                r => (r.GetGuid(0), r.GetString(1)))).ShouldBe(
                [(brian.InvitationId, "VIEWER,REGISTRAR"), (esther.InvitationId, "RESULTS_OFFICER")], ignoreOrder: true);
            (await QueryAsync(
                DatabaseRoles.Migrator,
                "SELECT column_default IS NULL FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'invitations' AND column_name = 'role_codes'",
                r => r.GetBoolean(0))).ShouldBe([true]);
        }
        finally
        {
            await MigrateAsync(target: null);
        }

        (await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT tenant_id, invitation_id, ordinal, role_code, scope_type, scope_id IS NULL FROM identity.invitation_roles",
            r => (r.GetGuid(0), r.GetGuid(1), r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetBoolean(5)))).ShouldBe(
            [
                (kmsa, brian.InvitationId, 0, IdentityRoles.Viewer, "TENANT", true),
                (kmsa, brian.InvitationId, 1, IdentityRoles.Registrar, "TENANT", true),
                (elssc, esther.InvitationId, 0, IdentityRoles.ResultsOfficer, "TENANT", true),
            ],
            ignoreOrder: true);
        (await QueryAsync(
            DatabaseRoles.Migrator,
            "SELECT relname, relforcerowsecurity FROM pg_class WHERE oid IN ('identity.invitations'::regclass, 'identity.invitation_roles'::regclass)",
            r => (r.GetString(0), r.GetBoolean(1)))).ShouldBe([("invitations", true), ("invitation_roles", true)], ignoreOrder: true);

        // The app reads them back as before.
        using var read = await kmsaOwner.GetAsync(InvitationPath(brian.InvitationId), Ct);
        (await read.ReadInvitationAsync(Ct)).RoleCodes.ShouldBe([IdentityRoles.Viewer, IdentityRoles.Registrar]);
    }

    private async Task MigrateAsync(string? target)
    {
        var database = App.Services.GetServices<ModuleDatabase>().Single(d => d.Schema == IdentityModule.SchemaName);
        await using var context = database.CreateContext(Fixture.ConnectionString(DatabaseRoles.Migrator));
        await context.GetService<IMigrator>().MigrateAsync(target, cancellationToken: Ct);
    }
}
