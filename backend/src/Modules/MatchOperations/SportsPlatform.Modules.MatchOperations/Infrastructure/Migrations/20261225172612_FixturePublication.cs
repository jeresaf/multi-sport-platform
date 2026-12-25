using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixturePublication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contest_schedule_versions",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    local_date = table.Column<DateOnly>(type: "date", nullable: false),
                    planned_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    venue_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    public_note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_schedule_versions", x => x.id);
                    table.CheckConstraint("ck_contest_schedule_versions_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_contest_schedule_versions_schedule", "planned_end_at >= starts_at");
                    table.CheckConstraint("ck_contest_schedule_versions_version", "version >= 1 AND (version = 1) = (reason IS NULL) AND (version > 1 OR public_note IS NULL)");
                    table.ForeignKey(
                        name: "fk_contest_schedule_versions_contests",
                        columns: x => new { x.tenant_id, x.contest_id },
                        principalSchema: "operations",
                        principalTable: "contests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contests_tenant_id_starts_at_planned_end_at",
                schema: "operations",
                table: "contests",
                columns: new[] { "tenant_id", "starts_at", "planned_end_at" });

            migrationBuilder.CreateIndex(
                name: "ix_contest_schedule_versions_tenant_id_contest_id_version",
                schema: "operations",
                table: "contest_schedule_versions",
                columns: new[] { "tenant_id", "contest_id", "version" },
                unique: true);

            migrationBuilder.EnableTenantRls("operations", "contest_schedule_versions");
            migrationBuilder.AppendOnly("operations", "contest_schedule_versions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contest_schedule_versions",
                schema: "operations");

            migrationBuilder.DropIndex(
                name: "ix_contests_tenant_id_starts_at_planned_end_at",
                schema: "operations",
                table: "contests");
        }
    }
}
