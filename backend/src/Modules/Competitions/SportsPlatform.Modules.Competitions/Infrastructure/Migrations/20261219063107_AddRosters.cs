using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRosters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rosters",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    registration_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    checked_rules_version = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rosters", x => x.id);
                    table.UniqueConstraint("ak_rosters_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_rosters_status", "status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'LOCKED', 'REOPENED')");
                    table.ForeignKey(
                        name: "fk_rosters_editions_tenant_id_edition_id",
                        columns: x => new { x.tenant_id, x.edition_id },
                        principalSchema: "competition",
                        principalTable: "editions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rosters_registrations_tenant_id_registration_id",
                        columns: x => new { x.tenant_id, x.registration_id },
                        principalSchema: "competition",
                        principalTable: "registrations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "roster_entries",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    roster_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shirt_number = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    position = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    added_on = table.Column<DateOnly>(type: "date", nullable: false),
                    removed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    removal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_roster_entries", x => x.id);
                    table.CheckConstraint("ck_roster_entries_removal", "(status = 'REMOVED') = (removed_on IS NOT NULL AND removal_reason IS NOT NULL)");
                    table.CheckConstraint("ck_roster_entries_shirt_number", "shirt_number IS NULL OR shirt_number ~ '^[0-9]{1,3}$'");
                    table.CheckConstraint("ck_roster_entries_status", "status IN ('ACTIVE', 'REMOVED')");
                    table.ForeignKey(
                        name: "fk_roster_entries_rosters_tenant_id_roster_id",
                        columns: x => new { x.tenant_id, x.roster_id },
                        principalSchema: "competition",
                        principalTable: "rosters",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "roster_status_changes",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    roster_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    to_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_roster_status_changes", x => x.id);
                    table.CheckConstraint("ck_roster_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_roster_status_changes_from_status", "from_status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'LOCKED', 'REOPENED')");
                    table.CheckConstraint("ck_roster_status_changes_to_status", "to_status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'LOCKED', 'REOPENED')");
                    table.ForeignKey(
                        name: "fk_roster_status_changes_rosters_tenant_id_roster_id",
                        columns: x => new { x.tenant_id, x.roster_id },
                        principalSchema: "competition",
                        principalTable: "rosters",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_roster_entries_tenant_id_person_id",
                schema: "competition",
                table: "roster_entries",
                columns: new[] { "tenant_id", "person_id" });

            migrationBuilder.CreateIndex(
                name: "ux_roster_entries_tenant_id_roster_id_person_id_active",
                schema: "competition",
                table: "roster_entries",
                columns: new[] { "tenant_id", "roster_id", "person_id" },
                unique: true,
                filter: "status = 'ACTIVE'");

            migrationBuilder.CreateIndex(
                name: "ux_roster_entries_tenant_id_roster_id_shirt_number_active",
                schema: "competition",
                table: "roster_entries",
                columns: new[] { "tenant_id", "roster_id", "shirt_number" },
                unique: true,
                filter: "status = 'ACTIVE' AND shirt_number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_roster_status_changes_tenant_id_roster_id_occurred_at",
                schema: "competition",
                table: "roster_status_changes",
                columns: new[] { "tenant_id", "roster_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_rosters_tenant_id_edition_id_status",
                schema: "competition",
                table: "rosters",
                columns: new[] { "tenant_id", "edition_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_rosters_tenant_id_registration_id",
                schema: "competition",
                table: "rosters",
                columns: new[] { "tenant_id", "registration_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rosters_tenant_id_team_id",
                schema: "competition",
                table: "rosters",
                columns: new[] { "tenant_id", "team_id" });

            // A DRAFT roster for every registration approved before S09-T4a1 (rosters are created with approval from now
            // on), with the first row of its history. Forced RLS hides the registrations from the migrator, their owner:
            // the helper lifts FORCE on them for the copy, and the new tables get RLS only after it. The roster is
            // created as of the registration's decision, by whoever decided it.
            migrationBuilder.UpdateTenantRowsAsOwner("competition", "registrations", """
                INSERT INTO competition.rosters
                    (id, tenant_id, registration_id, edition_id, team_id, status, checked_rules_version,
                     created_at, created_by, updated_at, updated_by)
                SELECT gen_random_uuid(), r.tenant_id, r.id, r.edition_id, r.team_id, 'DRAFT', NULL,
                       r.updated_at, r.updated_by, r.updated_at, r.updated_by
                FROM competition.registrations r
                WHERE r.status = 'APPROVED'
                  AND NOT EXISTS (SELECT 1 FROM competition.rosters x WHERE x.tenant_id = r.tenant_id AND x.registration_id = r.id);
                """);

            // The history's first row reads the approval from registration_status_changes, forced too: lifted on its own.
            migrationBuilder.UpdateTenantRowsAsOwner("competition", "registration_status_changes", """
                INSERT INTO competition.roster_status_changes
                    (id, tenant_id, roster_id, from_status, to_status, reason, actor_kind, actor_id, occurred_at,
                     created_at, created_by)
                SELECT gen_random_uuid(), x.tenant_id, x.id, NULL, 'DRAFT', NULL, c.actor_kind, c.actor_id, c.occurred_at,
                       x.created_at, x.created_by
                FROM competition.rosters x
                CROSS JOIN LATERAL (
                    SELECT s.actor_kind, s.actor_id, s.occurred_at
                    FROM competition.registration_status_changes s
                    WHERE s.tenant_id = x.tenant_id AND s.registration_id = x.registration_id AND s.to_status = 'APPROVED'
                    ORDER BY s.occurred_at DESC
                    LIMIT 1) c;
                """);

            migrationBuilder.EnableTenantRls("competition", "rosters");
            migrationBuilder.EnableTenantRls("competition", "roster_entries");
            migrationBuilder.EnableTenantRls("competition", "roster_status_changes");
            migrationBuilder.AppendOnly("competition", "roster_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "roster_entries",
                schema: "competition");

            migrationBuilder.DropTable(
                name: "roster_status_changes",
                schema: "competition");

            migrationBuilder.DropTable(
                name: "rosters",
                schema: "competition");
        }
    }
}
