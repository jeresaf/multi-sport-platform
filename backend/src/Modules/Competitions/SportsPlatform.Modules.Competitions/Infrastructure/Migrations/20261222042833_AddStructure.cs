using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStructure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "current_draw_id",
                schema: "competition",
                table: "editions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "structure_status",
                schema: "competition",
                table: "editions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "NONE");

            migrationBuilder.CreateTable(
                name: "draws",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    seeding = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    entrants = table.Column<Guid?[]>(type: "uuid[]", nullable: false),
                    parameters = table.Column<string>(type: "jsonb", nullable: false),
                    seed = table.Column<decimal>(type: "numeric(20,0)", nullable: false),
                    format_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    format_version = table.Column<int>(type: "integer", nullable: false),
                    rules_template_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    rules_template_version = table.Column<int>(type: "integer", nullable: false),
                    rules_parameters = table.Column<string>(type: "jsonb", nullable: false),
                    output_hash = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    drawn_by = table.Column<Guid>(type: "uuid", nullable: false),
                    drawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_draws", x => x.id);
                    table.UniqueConstraint("ak_draws_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_draws_kind", "kind IN ('RUN', 'OVERRIDE')");
                    table.CheckConstraint("ck_draws_output_hash", "output_hash ~ '^sha256:[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_draws_parameters", "jsonb_typeof(parameters) = 'object' AND jsonb_typeof(rules_parameters) = 'object'");
                    table.CheckConstraint("ck_draws_reason", "(kind = 'OVERRIDE') = (reason IS NOT NULL) AND (reason IS NULL OR char_length(btrim(reason)) BETWEEN 1 AND 500)");
                    table.CheckConstraint("ck_draws_versions", "format_version >= 1 AND rules_template_version >= 1");
                    table.ForeignKey(
                        name: "fk_draws_editions",
                        columns: x => new { x.tenant_id, x.edition_id },
                        principalSchema: "competition",
                        principalTable: "editions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stages",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    draw_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stages", x => x.id);
                    table.UniqueConstraint("ak_stages_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_stages_position", "position >= 1");
                    table.CheckConstraint("ck_stages_type", "type IN ('LEAGUE', 'GROUP', 'KNOCKOUT', 'SERIES', 'SINGLE')");
                    table.ForeignKey(
                        name: "fk_stages_draws_tenant_id_draw_id",
                        columns: x => new { x.tenant_id, x.draw_id },
                        principalSchema: "competition",
                        principalTable: "draws",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rounds",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    bracket_places = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rounds", x => x.id);
                    table.UniqueConstraint("ak_rounds_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_rounds_bracket_places", "bracket_places IS NULL OR bracket_places >= 2");
                    table.CheckConstraint("ck_rounds_number", "number >= 1");
                    table.ForeignKey(
                        name: "fk_rounds_stages_tenant_id_stage_id",
                        columns: x => new { x.tenant_id, x.stage_id },
                        principalSchema: "competition",
                        principalTable: "stages",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pairings",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    round_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    home_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    home_registration_id = table.Column<Guid>(type: "uuid", nullable: true),
                    home_reference = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    away_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    away_registration_id = table.Column<Guid>(type: "uuid", nullable: true),
                    away_reference = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pairings", x => x.id);
                    table.CheckConstraint("ck_pairings_away_kind", "away_kind IN ('ENTRANT', 'WINNER_OF', 'LOSER_OF', 'BYE')");
                    table.CheckConstraint("ck_pairings_away_side", "(away_kind = 'ENTRANT' AND away_registration_id IS NOT NULL AND away_reference IS NULL) OR (away_kind IN ('WINNER_OF', 'LOSER_OF') AND away_registration_id IS NULL AND away_reference IS NOT NULL) OR (away_kind = 'BYE' AND away_registration_id IS NULL AND away_reference IS NULL)");
                    table.CheckConstraint("ck_pairings_home_kind", "home_kind IN ('ENTRANT', 'WINNER_OF', 'LOSER_OF', 'BYE')");
                    table.CheckConstraint("ck_pairings_home_side", "(home_kind = 'ENTRANT' AND home_registration_id IS NOT NULL AND home_reference IS NULL) OR (home_kind IN ('WINNER_OF', 'LOSER_OF') AND home_registration_id IS NULL AND home_reference IS NOT NULL) OR (home_kind = 'BYE' AND home_registration_id IS NULL AND home_reference IS NULL)");
                    table.CheckConstraint("ck_pairings_number", "number >= 1");
                    table.ForeignKey(
                        name: "fk_pairings_registrations_away",
                        columns: x => new { x.tenant_id, x.away_registration_id },
                        principalSchema: "competition",
                        principalTable: "registrations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pairings_registrations_home",
                        columns: x => new { x.tenant_id, x.home_registration_id },
                        principalSchema: "competition",
                        principalTable: "registrations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pairings_rounds_tenant_id_round_id",
                        columns: x => new { x.tenant_id, x.round_id },
                        principalSchema: "competition",
                        principalTable: "rounds",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_editions_tenant_id_current_draw_id",
                schema: "competition",
                table: "editions",
                columns: new[] { "tenant_id", "current_draw_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_editions_current_draw",
                schema: "competition",
                table: "editions",
                sql: "(structure_status = 'NONE') = (current_draw_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_editions_structure_status",
                schema: "competition",
                table: "editions",
                sql: "structure_status IN ('NONE', 'DRAFT', 'PUBLISHED')");

            migrationBuilder.CreateIndex(
                name: "ix_draws_tenant_id_edition_id_sequence",
                schema: "competition",
                table: "draws",
                columns: new[] { "tenant_id", "edition_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_pairings_tenant_id_away_registration_id",
                schema: "competition",
                table: "pairings",
                columns: new[] { "tenant_id", "away_registration_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pairings_tenant_id_home_registration_id",
                schema: "competition",
                table: "pairings",
                columns: new[] { "tenant_id", "home_registration_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pairings_tenant_id_round_id_number",
                schema: "competition",
                table: "pairings",
                columns: new[] { "tenant_id", "round_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rounds_tenant_id_stage_id_number",
                schema: "competition",
                table: "rounds",
                columns: new[] { "tenant_id", "stage_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stages_tenant_id_draw_id_position",
                schema: "competition",
                table: "stages",
                columns: new[] { "tenant_id", "draw_id", "position" },
                unique: true);

            migrationBuilder.EnableTenantRls("competition", "draws");
            migrationBuilder.AppendOnly("competition", "draws");

            migrationBuilder.EnableTenantRls("competition", "stages");
            migrationBuilder.AppendOnly("competition", "stages");

            migrationBuilder.EnableTenantRls("competition", "rounds");
            migrationBuilder.AppendOnly("competition", "rounds");

            migrationBuilder.EnableTenantRls("competition", "pairings");
            migrationBuilder.AppendOnly("competition", "pairings");

            migrationBuilder.AddForeignKey(
                name: "fk_editions_draws_current_draw",
                schema: "competition",
                table: "editions",
                columns: new[] { "tenant_id", "current_draw_id" },
                principalSchema: "competition",
                principalTable: "draws",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_editions_draws_current_draw",
                schema: "competition",
                table: "editions");

            migrationBuilder.DropTable(
                name: "pairings",
                schema: "competition");

            migrationBuilder.DropTable(
                name: "rounds",
                schema: "competition");

            migrationBuilder.DropTable(
                name: "stages",
                schema: "competition");

            migrationBuilder.DropTable(
                name: "draws",
                schema: "competition");

            migrationBuilder.DropIndex(
                name: "ix_editions_tenant_id_current_draw_id",
                schema: "competition",
                table: "editions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_editions_current_draw",
                schema: "competition",
                table: "editions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_editions_structure_status",
                schema: "competition",
                table: "editions");

            migrationBuilder.DropColumn(
                name: "current_draw_id",
                schema: "competition",
                table: "editions");

            migrationBuilder.DropColumn(
                name: "structure_status",
                schema: "competition",
                table: "editions");
        }
    }
}
