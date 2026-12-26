using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestStatusChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_published",
                schema: "operations",
                table: "contests");

            migrationBuilder.CreateTable(
                name: "contest_status_changes",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    to_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    public_note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_status_changes", x => x.id);
                    table.CheckConstraint("ck_contest_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_contest_status_changes_statuses", "from_status IN ('NOT_STARTED', 'POSTPONED', 'CANCELLED') AND to_status IN ('NOT_STARTED', 'POSTPONED', 'CANCELLED') AND from_status <> to_status");
                    table.ForeignKey(
                        name: "fk_contest_status_changes_contests",
                        columns: x => new { x.tenant_id, x.contest_id },
                        principalSchema: "operations",
                        principalTable: "contests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_published",
                schema: "operations",
                table: "contests",
                sql: "(publication = 'DRAFT' AND status = 'NOT_STARTED' AND published_at IS NULL AND schedule_version IS NULL) OR (publication = 'PUBLISHED' AND published_at IS NOT NULL AND schedule_version IS NOT NULL AND schedule_version >= 1 AND ((status = 'POSTPONED' AND starts_at IS NULL) OR status = 'CANCELLED' OR (status <> 'POSTPONED' AND starts_at IS NOT NULL)))");

            migrationBuilder.CreateIndex(
                name: "ix_contest_status_changes_tenant_id_contest_id_occurred_at",
                schema: "operations",
                table: "contest_status_changes",
                columns: new[] { "tenant_id", "contest_id", "occurred_at" });

            migrationBuilder.EnableTenantRls("operations", "contest_status_changes");
            migrationBuilder.AppendOnly("operations", "contest_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Local rollback only: it fails while a published contest has no date, because it was postponed.
            migrationBuilder.DropTable(
                name: "contest_status_changes",
                schema: "operations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_published",
                schema: "operations",
                table: "contests");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_published",
                schema: "operations",
                table: "contests",
                sql: "(publication = 'DRAFT' AND status = 'NOT_STARTED' AND published_at IS NULL AND schedule_version IS NULL) OR (publication = 'PUBLISHED' AND published_at IS NOT NULL AND starts_at IS NOT NULL AND schedule_version IS NOT NULL AND schedule_version >= 1)");
        }
    }
}
