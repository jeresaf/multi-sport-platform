using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRegistrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "registrations",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_registrations", x => x.id);
                    table.UniqueConstraint("ak_registrations_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_registrations_note", "note IS NULL OR btrim(note) <> ''");
                    table.CheckConstraint("ck_registrations_reason", "(status IN ('REJECTED', 'DISQUALIFIED')) = (decision_reason IS NOT NULL)");
                    table.CheckConstraint("ck_registrations_source", "source IN ('DIRECT', 'APPLIED')");
                    table.CheckConstraint("ck_registrations_status", "status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'REJECTED', 'WAITLISTED', 'WITHDRAWN', 'DISQUALIFIED')");
                    table.ForeignKey(
                        name: "fk_registrations_editions_tenant_id_edition_id",
                        columns: x => new { x.tenant_id, x.edition_id },
                        principalSchema: "competition",
                        principalTable: "editions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "registration_status_changes",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    registration_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_registration_status_changes", x => x.id);
                    table.CheckConstraint("ck_registration_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_registration_status_changes_from_status", "from_status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'REJECTED', 'WAITLISTED', 'WITHDRAWN', 'DISQUALIFIED')");
                    table.CheckConstraint("ck_registration_status_changes_to_status", "to_status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'REJECTED', 'WAITLISTED', 'WITHDRAWN', 'DISQUALIFIED')");
                    table.ForeignKey(
                        name: "fk_registration_status_changes_registrations_tenant_id_registr",
                        columns: x => new { x.tenant_id, x.registration_id },
                        principalSchema: "competition",
                        principalTable: "registrations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_registration_status_changes_tenant_id_registration_id_occur",
                schema: "competition",
                table: "registration_status_changes",
                columns: new[] { "tenant_id", "registration_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_registrations_tenant_id_edition_id_status",
                schema: "competition",
                table: "registrations",
                columns: new[] { "tenant_id", "edition_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_registrations_tenant_id_team_id",
                schema: "competition",
                table: "registrations",
                columns: new[] { "tenant_id", "team_id" });

            migrationBuilder.CreateIndex(
                name: "ux_registrations_tenant_id_edition_id_team_id_place",
                schema: "competition",
                table: "registrations",
                columns: new[] { "tenant_id", "edition_id", "team_id" },
                unique: true,
                filter: "status NOT IN ('WITHDRAWN', 'REJECTED')");

            migrationBuilder.EnableTenantRls("competition", "registrations");
            migrationBuilder.EnableTenantRls("competition", "registration_status_changes");
            migrationBuilder.AppendOnly("competition", "registration_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "registration_status_changes",
                schema: "competition");

            migrationBuilder.DropTable(
                name: "registrations",
                schema: "competition");
        }
    }
}
