using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.TeamOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StaffAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "staff_assignments",
                schema: "teamops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    role = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    end_reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    end_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_assignments", x => x.id);
                    table.UniqueConstraint("ak_staff_assignments_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_staff_assignments_dates", "end_date IS NULL OR end_date >= start_date");
                    table.CheckConstraint("ck_staff_assignments_end_note", "end_reason <> 'OTHER' OR end_note IS NOT NULL");
                    table.CheckConstraint("ck_staff_assignments_end_reason", "end_reason IN ('RELEASED', 'TRANSFERRED_OUT', 'CONTRACT_EXPIRED', 'RETIRED', 'OTHER', 'ADDED_IN_ERROR')");
                    table.CheckConstraint("ck_staff_assignments_ended", "(status = 'ENDED' AND end_date IS NOT NULL AND end_reason IS NOT NULL) OR (status <> 'ENDED' AND end_date IS NULL AND end_reason IS NULL AND end_note IS NULL)");
                    table.CheckConstraint("ck_staff_assignments_role", "role <> ''");
                    table.CheckConstraint("ck_staff_assignments_source", "source IN ('MANUAL', 'SEED')");
                    table.CheckConstraint("ck_staff_assignments_status", "status IN ('ACTIVE', 'SUSPENDED', 'ENDED')");
                    table.CheckConstraint("ck_staff_assignments_variant", "variant <> ''");
                });

            migrationBuilder.CreateTable(
                name: "staff_assignment_status_changes",
                schema: "teamops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_staff_assignment_status_changes", x => x.id);
                    table.CheckConstraint("ck_staff_assignment_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_staff_assignment_status_changes_from_status", "from_status IN ('ACTIVE', 'SUSPENDED', 'ENDED')");
                    table.CheckConstraint("ck_staff_assignment_status_changes_to_status", "to_status IN ('ACTIVE', 'SUSPENDED', 'ENDED')");
                    table.ForeignKey(
                        name: "fk_staff_assignment_status_changes_staff_assignments_tenant_id",
                        columns: x => new { x.tenant_id, x.assignment_id },
                        principalSchema: "teamops",
                        principalTable: "staff_assignments",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_staff_assignment_status_changes_tenant_id_assignment_id_occ",
                schema: "teamops",
                table: "staff_assignment_status_changes",
                columns: new[] { "tenant_id", "assignment_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_staff_assignments_tenant_id_person_id",
                schema: "teamops",
                table: "staff_assignments",
                columns: new[] { "tenant_id", "person_id" });

            migrationBuilder.CreateIndex(
                name: "ix_staff_assignments_tenant_id_team_id",
                schema: "teamops",
                table: "staff_assignments",
                columns: new[] { "tenant_id", "team_id" });

            migrationBuilder.CreateIndex(
                name: "ux_staff_assignments_tenant_id_team_id_person_id_role_open",
                schema: "teamops",
                table: "staff_assignments",
                columns: new[] { "tenant_id", "team_id", "person_id", "role" },
                unique: true,
                filter: "end_date IS NULL");

            migrationBuilder.EnableTenantRls("teamops", "staff_assignments");
            migrationBuilder.EnableTenantRls("teamops", "staff_assignment_status_changes");
            migrationBuilder.AppendOnly("teamops", "staff_assignment_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staff_assignment_status_changes",
                schema: "teamops");

            migrationBuilder.DropTable(
                name: "staff_assignments",
                schema: "teamops");
        }
    }
}
