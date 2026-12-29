using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestReadinessOverrides : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contest_readiness_overrides",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_version = table.Column<int>(type: "integer", nullable: false),
                    check_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_readiness_overrides", x => x.id);
                    table.CheckConstraint("ck_contest_readiness_overrides_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_contest_readiness_overrides_check_code", "check_code IN ('LINEUPS_APPROVED', 'OFFICIALS_MINIMUM', 'VENUE_SET')");
                    table.CheckConstraint("ck_contest_readiness_overrides_schedule_version", "schedule_version > 0");
                    table.ForeignKey(
                        name: "fk_contest_readiness_overrides_contests",
                        columns: x => new { x.tenant_id, x.contest_id },
                        principalSchema: "operations",
                        principalTable: "contests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contest_readiness_overrides_once",
                schema: "operations",
                table: "contest_readiness_overrides",
                columns: new[] { "tenant_id", "contest_id", "schedule_version", "check_code" },
                unique: true);

            migrationBuilder.EnableTenantRls("operations", "contest_readiness_overrides");
            migrationBuilder.AppendOnly("operations", "contest_readiness_overrides");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contest_readiness_overrides",
                schema: "operations");
        }
    }
}
