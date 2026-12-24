using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialMatchOperationsSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "operations");

            migrationBuilder.CreateTable(
                name: "contests",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    competition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    shape = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    draw_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage_position = table.Column<int>(type: "integer", nullable: false),
                    stage_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    round_id = table.Column<Guid>(type: "uuid", nullable: false),
                    round_number = table.Column<int>(type: "integer", nullable: false),
                    round_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    pairing_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pairing_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    publication = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    local_date = table.Column<DateOnly>(type: "date", nullable: true),
                    planned_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    venue_id = table.Column<Guid>(type: "uuid", nullable: true),
                    schedule_version = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contests", x => x.id);
                    table.UniqueConstraint("ak_contests_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_contests_pairing", "(pairing_id IS NULL) = (pairing_code IS NULL) AND (source = 'MANUAL' OR pairing_id IS NOT NULL)");
                    table.CheckConstraint("ck_contests_places", "stage_position >= 1 AND round_number >= 1 AND sequence >= 1");
                    table.CheckConstraint("ck_contests_publication", "publication IN ('DRAFT', 'PUBLISHED')");
                    table.CheckConstraint("ck_contests_published", "(publication = 'DRAFT' AND status = 'NOT_STARTED' AND published_at IS NULL AND schedule_version IS NULL) OR (publication = 'PUBLISHED' AND published_at IS NOT NULL AND starts_at IS NOT NULL AND schedule_version IS NOT NULL AND schedule_version >= 1)");
                    table.CheckConstraint("ck_contests_schedule", "num_nulls(starts_at, time_zone, local_date, planned_end_at) IN (0, 4) AND planned_end_at >= starts_at");
                    table.CheckConstraint("ck_contests_shape", "shape IN ('HEAD_TO_HEAD', 'FIELD')");
                    table.CheckConstraint("ck_contests_source", "source IN ('GENERATED', 'MANUAL')");
                    table.CheckConstraint("ck_contests_status", "status IN ('NOT_STARTED', 'POSTPONED', 'CANCELLED')");
                });

            migrationBuilder.CreateTable(
                name: "fixture_generation_runs",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    draw_id = table.Column<Guid>(type: "uuid", nullable: false),
                    draw_output_hash = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    rules_version = table.Column<int>(type: "integer", nullable: false),
                    contests_created = table.Column<int>(type: "integer", nullable: false),
                    drafts_removed = table.Column<int>(type: "integer", nullable: false),
                    output_hash = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fixture_generation_runs", x => x.id);
                    table.CheckConstraint("ck_fixture_generation_runs_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_fixture_generation_runs_counts", "contests_created >= 0 AND drafts_removed >= 0 AND contests_created + drafts_removed > 0");
                    table.CheckConstraint("ck_fixture_generation_runs_hashes", "output_hash ~ '^sha256:[0-9a-f]{64}$' AND draw_output_hash ~ '^sha256:[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_fixture_generation_runs_rules_version", "rules_version >= 1");
                });

            migrationBuilder.CreateTable(
                name: "inbox_messages",
                schema: "operations",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consumer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inbox_messages", x => new { x.message_id, x.consumer });
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    event_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    event_version = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    causation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    aggregate_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    aggregate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                    table.CheckConstraint("ck_outbox_messages_status", "status IN ('PENDING', 'PROCESSED', 'FAILED')");
                });

            migrationBuilder.CreateTable(
                name: "contest_participants",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    registration_id = table.Column<Guid>(type: "uuid", nullable: true),
                    team_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_pairing_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_participants", x => x.id);
                    table.CheckConstraint("ck_contest_participants_kind", "kind IN ('ENTRANT', 'WINNER_OF', 'LOSER_OF')");
                    table.CheckConstraint("ck_contest_participants_reference", "(kind = 'ENTRANT' AND registration_id IS NOT NULL AND team_id IS NOT NULL AND source_pairing_code IS NULL) OR (kind <> 'ENTRANT' AND registration_id IS NULL AND team_id IS NULL AND source_pairing_code IS NOT NULL)");
                    table.CheckConstraint("ck_contest_participants_side", "side IN ('HOME', 'AWAY')");
                    table.ForeignKey(
                        name: "fk_contest_participants_contests",
                        columns: x => new { x.tenant_id, x.contest_id },
                        principalSchema: "operations",
                        principalTable: "contests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contest_participants_tenant_id_contest_id_side",
                schema: "operations",
                table: "contest_participants",
                columns: new[] { "tenant_id", "contest_id", "side" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contest_participants_tenant_id_team_id",
                schema: "operations",
                table: "contest_participants",
                columns: new[] { "tenant_id", "team_id" });

            migrationBuilder.CreateIndex(
                name: "ix_contests_tenant_id_edition_id_stage_position_round_number",
                schema: "operations",
                table: "contests",
                columns: new[] { "tenant_id", "edition_id", "stage_position", "round_number" });

            migrationBuilder.CreateIndex(
                name: "ux_contests_tenant_id_pairing_id",
                schema: "operations",
                table: "contests",
                columns: new[] { "tenant_id", "pairing_id" },
                unique: true,
                filter: "status <> 'CANCELLED'");

            migrationBuilder.CreateIndex(
                name: "ix_fixture_generation_runs_tenant_id_edition_id_occurred_at",
                schema: "operations",
                table: "fixture_generation_runs",
                columns: new[] { "tenant_id", "edition_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_aggregate_type_aggregate_id_sequence",
                schema: "operations",
                table: "outbox_messages",
                columns: new[] { "aggregate_type", "aggregate_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_status_next_attempt_at_sequence",
                schema: "operations",
                table: "outbox_messages",
                columns: new[] { "status", "next_attempt_at", "sequence" });

            migrationBuilder.EnableTenantRls("operations", "contests");
            migrationBuilder.EnableTenantRls("operations", "contest_participants");
            migrationBuilder.EnableTenantRls("operations", "fixture_generation_runs");
            migrationBuilder.AppendOnly("operations", "fixture_generation_runs");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contest_participants",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "fixture_generation_runs",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "inbox_messages",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "contests",
                schema: "operations");
        }
    }
}
