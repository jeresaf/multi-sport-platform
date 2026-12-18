using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEditionRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "current_rules_version",
                schema: "competition",
                table: "editions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "edition_rules",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    template_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    template_version = table.Column<int>(type: "integer", nullable: false),
                    format_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    format_version = table.Column<int>(type: "integer", nullable: false),
                    parameters = table.Column<string>(type: "jsonb", nullable: false),
                    overrides = table.Column<string>(type: "jsonb", nullable: false),
                    canonical_json = table.Column<string>(type: "text", nullable: false),
                    hash = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_edition_rules", x => x.id);
                    table.CheckConstraint("ck_edition_rules_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_edition_rules_hash", "hash ~ '^sha256:[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_edition_rules_inputs", "jsonb_typeof(parameters) = 'object' AND jsonb_typeof(overrides) = 'object'");
                    table.CheckConstraint("ck_edition_rules_reason", "(version = 1) = (reason IS NULL)");
                    table.CheckConstraint("ck_edition_rules_version", "version >= 1");
                    table.CheckConstraint("ck_edition_rules_versions", "template_version >= 1 AND format_version >= 1");
                    table.ForeignKey(
                        name: "fk_edition_rules_editions_tenant_id_edition_id",
                        columns: x => new { x.tenant_id, x.edition_id },
                        principalSchema: "competition",
                        principalTable: "editions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_editions_current_rules_version",
                schema: "competition",
                table: "editions",
                sql: "current_rules_version IS NULL OR current_rules_version >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_editions_rules_frozen",
                schema: "competition",
                table: "editions",
                sql: "status = 'DRAFT' OR current_rules_version IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_edition_rules_tenant_id_edition_id_version",
                schema: "competition",
                table: "edition_rules",
                columns: new[] { "tenant_id", "edition_id", "version" },
                unique: true);

            migrationBuilder.EnableTenantRls("competition", "edition_rules");
            migrationBuilder.AppendOnly("competition", "edition_rules");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "edition_rules",
                schema: "competition");

            migrationBuilder.DropCheckConstraint(
                name: "ck_editions_current_rules_version",
                schema: "competition",
                table: "editions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_editions_rules_frozen",
                schema: "competition",
                table: "editions");

            migrationBuilder.DropColumn(
                name: "current_rules_version",
                schema: "competition",
                table: "editions");
        }
    }
}
