using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEditions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "editions",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    competition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    label_key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    slug = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false, collation: "C"),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    registration_opens_on = table.Column<DateOnly>(type: "date", nullable: true),
                    registration_closes_on = table.Column<DateOnly>(type: "date", nullable: true),
                    entry_mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rules_template_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rules_template_version = table.Column<int>(type: "integer", nullable: false),
                    rules_format_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rules_format_version = table.Column<int>(type: "integer", nullable: false),
                    rules_parameters = table.Column<string>(type: "jsonb", nullable: false),
                    rules_overrides = table.Column<string>(type: "jsonb", nullable: false),
                    rules_canonical_json = table.Column<string>(type: "text", nullable: false),
                    rules_hash = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_editions", x => x.id);
                    table.UniqueConstraint("ak_editions_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_editions_dates", "end_date >= start_date");
                    table.CheckConstraint("ck_editions_entry_mode", "entry_mode IN ('REGISTRATION', 'DIRECT')");
                    table.CheckConstraint("ck_editions_label_key", "label_key <> ''");
                    table.CheckConstraint("ck_editions_registration_days", "(registration_opens_on IS NULL OR registration_opens_on <= end_date) AND (registration_closes_on IS NULL OR registration_closes_on <= end_date) AND (registration_opens_on IS NULL OR registration_closes_on IS NULL OR registration_opens_on <= registration_closes_on)");
                    table.CheckConstraint("ck_editions_rules_hash", "rules_hash ~ '^sha256:[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_editions_rules_inputs", "jsonb_typeof(rules_parameters) = 'object' AND jsonb_typeof(rules_overrides) = 'object'");
                    table.CheckConstraint("ck_editions_rules_versions", "rules_template_version >= 1 AND rules_format_version >= 1");
                    table.CheckConstraint("ck_editions_slug", "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$' AND char_length(slug) BETWEEN 2 AND 80");
                    table.CheckConstraint("ck_editions_status", "status IN ('DRAFT', 'REGISTRATION_OPEN', 'REGISTRATION_CLOSED', 'IN_PROGRESS', 'CANCELLED')");
                    table.ForeignKey(
                        name: "fk_editions_competitions_tenant_id_competition_id",
                        columns: x => new { x.tenant_id, x.competition_id },
                        principalSchema: "competition",
                        principalTable: "competitions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "edition_status_changes",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_edition_status_changes", x => x.id);
                    table.CheckConstraint("ck_edition_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_edition_status_changes_from_status", "from_status IN ('DRAFT', 'REGISTRATION_OPEN', 'REGISTRATION_CLOSED', 'IN_PROGRESS', 'CANCELLED')");
                    table.CheckConstraint("ck_edition_status_changes_to_status", "to_status IN ('DRAFT', 'REGISTRATION_OPEN', 'REGISTRATION_CLOSED', 'IN_PROGRESS', 'CANCELLED')");
                    table.ForeignKey(
                        name: "fk_edition_status_changes_editions_tenant_id_edition_id",
                        columns: x => new { x.tenant_id, x.edition_id },
                        principalSchema: "competition",
                        principalTable: "editions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_edition_status_changes_tenant_id_edition_id_occurred_at",
                schema: "competition",
                table: "edition_status_changes",
                columns: new[] { "tenant_id", "edition_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_editions_tenant_id_status",
                schema: "competition",
                table: "editions",
                columns: new[] { "tenant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_editions_tenant_id_competition_id_label_key",
                schema: "competition",
                table: "editions",
                columns: new[] { "tenant_id", "competition_id", "label_key" },
                unique: true,
                filter: "status <> 'CANCELLED'");

            migrationBuilder.CreateIndex(
                name: "ux_editions_tenant_id_competition_id_slug",
                schema: "competition",
                table: "editions",
                columns: new[] { "tenant_id", "competition_id", "slug" },
                unique: true);

            migrationBuilder.EnableTenantRls("competition", "editions");
            migrationBuilder.EnableTenantRls("competition", "edition_status_changes");
            migrationBuilder.AppendOnly("competition", "edition_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "edition_status_changes",
                schema: "competition");

            migrationBuilder.DropTable(
                name: "editions",
                schema: "competition");
        }
    }
}
