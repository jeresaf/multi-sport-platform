using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvitationRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_invitations_tenant_id_id",
                schema: "identity",
                table: "invitations",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "invitation_roles",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invitation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    role_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    scope_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    scope_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invitation_roles", x => x.id);
                    table.CheckConstraint("ck_invitation_roles_ordinal", "ordinal >= 0");
                    table.CheckConstraint("ck_invitation_roles_scope_id", "(scope_type = 'TENANT') = (scope_id IS NULL)");
                    table.CheckConstraint("ck_invitation_roles_scope_type", "scope_type IN ('TENANT', 'COMPETITION', 'TEAM', 'CONTEST')");
                    table.ForeignKey(
                        name: "fk_invitation_roles_invitations_tenant_id_invitation_id",
                        columns: x => new { x.tenant_id, x.invitation_id },
                        principalSchema: "identity",
                        principalTable: "invitations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_invitation_roles_invitation_ordinal",
                schema: "identity",
                table: "invitation_roles",
                columns: new[] { "tenant_id", "invitation_id", "ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_invitation_roles_invitation_role_scope",
                schema: "identity",
                table: "invitation_roles",
                columns: new[] { "tenant_id", "invitation_id", "role_code", "scope_type", "scope_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            // Each role code of an invitation saved before S08-T3b becomes a tenant-wide role, in its place. Forced RLS
            // hides the invitations from the migrator, their owner: the helper lifts FORCE on them for the copy, and the
            // new table gets RLS only after it.
            migrationBuilder.UpdateTenantRowsAsOwner("identity", "invitations", """
                INSERT INTO identity.invitation_roles
                    (id, tenant_id, invitation_id, ordinal, role_code, scope_type, scope_id, created_at, created_by)
                SELECT gen_random_uuid(), i.tenant_id, i.id, (r.ordinality - 1)::integer, r.code, 'TENANT', NULL,
                       i.created_at, i.created_by
                FROM identity.invitations i
                CROSS JOIN LATERAL unnest(i.role_codes) WITH ORDINALITY AS r(code, ordinality);
                """);

            migrationBuilder.EnableTenantRls("identity", "invitation_roles");
            migrationBuilder.AppendOnly("identity", "invitation_roles");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invitations_role_codes",
                schema: "identity",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "role_codes",
                schema: "identity",
                table: "invitations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "role_codes",
                schema: "identity",
                table: "invitations",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            // Back to the codes, in their order (a role's scope is lost: S03's invitations were tenant-wide only, so a pending
            // invitation with a team role then carries it tenant-wide, and accepting it answers AUTH_ROLE_NOT_ASSIGNABLE). The roles'
            // table is dropped below, so its FORCE is lifted for good; the helper lifts the invitations' for the update.
            migrationBuilder.Sql("ALTER TABLE identity.invitation_roles NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.UpdateTenantRowsAsOwner("identity", "invitations", """
                UPDATE identity.invitations i
                SET role_codes = ARRAY(
                    SELECT r.role_code FROM identity.invitation_roles r
                    WHERE r.tenant_id = i.tenant_id AND r.invitation_id = i.id
                    GROUP BY r.role_code ORDER BY min(r.ordinal));
                """);

            // The default only filled the column for the update; AddInvitations created it without one.
            migrationBuilder.Sql("ALTER TABLE identity.invitations ALTER COLUMN role_codes DROP DEFAULT;");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitations_role_codes",
                schema: "identity",
                table: "invitations",
                sql: "cardinality(role_codes) >= 1");

            migrationBuilder.DropTable(
                name: "invitation_roles",
                schema: "identity");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_invitations_tenant_id_id",
                schema: "identity",
                table: "invitations");
        }
    }
}
