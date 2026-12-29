using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestLineupHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "revision",
                schema: "operations",
                table: "contest_lineups",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "rules_version",
                schema: "operations",
                table: "contest_lineups",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "short_confirmed",
                schema: "operations",
                table: "contest_lineups",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "contest_lineup_revisions",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lineup_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rules_version = table.Column<int>(type: "integer", nullable: false),
                    short_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    canonical_json = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_lineup_revisions", x => x.id);
                    table.CheckConstraint("ck_contest_lineup_revisions_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_contest_lineup_revisions_kind", "kind IN ('SUBMIT', 'LATE_CHANGE')");
                    table.CheckConstraint("ck_contest_lineup_revisions_reason", "(kind = 'LATE_CHANGE') = (reason IS NOT NULL)");
                    table.CheckConstraint("ck_contest_lineup_revisions_revision", "revision > 0 AND rules_version > 0");
                    table.ForeignKey(
                        name: "fk_contest_lineup_revisions_contest_lineups",
                        columns: x => new { x.tenant_id, x.lineup_id },
                        principalSchema: "operations",
                        principalTable: "contest_lineups",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "contest_lineup_status_changes",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lineup_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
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
                    table.PrimaryKey("pk_contest_lineup_status_changes", x => x.id);
                    table.CheckConstraint("ck_contest_lineup_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_contest_lineup_status_changes_reason", "(to_status = 'DRAFT') = (reason IS NOT NULL)");
                    table.CheckConstraint("ck_contest_lineup_status_changes_revision", "revision > 0");
                    table.CheckConstraint("ck_contest_lineup_status_changes_statuses", "from_status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'LOCKED') AND to_status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'LOCKED') AND from_status <> to_status");
                    table.ForeignKey(
                        name: "fk_contest_lineup_status_changes_contest_lineups",
                        columns: x => new { x.tenant_id, x.lineup_id },
                        principalSchema: "operations",
                        principalTable: "contest_lineups",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_contest_lineups_revision",
                schema: "operations",
                table: "contest_lineups",
                sql: "(revision = 0 AND rules_version IS NULL AND status = 'DRAFT') OR (revision > 0 AND rules_version > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contest_lineups_short_confirmed",
                schema: "operations",
                table: "contest_lineups",
                sql: "NOT short_confirmed OR status <> 'DRAFT'");

            migrationBuilder.CreateIndex(
                name: "ix_contest_lineup_revisions_tenant_id_lineup_id_revision",
                schema: "operations",
                table: "contest_lineup_revisions",
                columns: new[] { "tenant_id", "lineup_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contest_lineup_status_changes_tenant_id_lineup_id_occurred_",
                schema: "operations",
                table: "contest_lineup_status_changes",
                columns: new[] { "tenant_id", "lineup_id", "occurred_at" });

            migrationBuilder.EnableTenantRls("operations", "contest_lineup_revisions");
            migrationBuilder.AppendOnly("operations", "contest_lineup_revisions");

            migrationBuilder.EnableTenantRls("operations", "contest_lineup_status_changes");
            migrationBuilder.AppendOnly("operations", "contest_lineup_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contest_lineup_revisions",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "contest_lineup_status_changes",
                schema: "operations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contest_lineups_revision",
                schema: "operations",
                table: "contest_lineups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contest_lineups_short_confirmed",
                schema: "operations",
                table: "contest_lineups");

            migrationBuilder.DropColumn(
                name: "revision",
                schema: "operations",
                table: "contest_lineups");

            migrationBuilder.DropColumn(
                name: "rules_version",
                schema: "operations",
                table: "contest_lineups");

            migrationBuilder.DropColumn(
                name: "short_confirmed",
                schema: "operations",
                table: "contest_lineups");
        }
    }
}
