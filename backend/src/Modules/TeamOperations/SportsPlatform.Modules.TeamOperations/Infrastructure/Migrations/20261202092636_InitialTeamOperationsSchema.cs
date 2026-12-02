using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SportsPlatform.Modules.TeamOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialTeamOperationsSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "teamops");

            migrationBuilder.CreateTable(
                name: "inbox_messages",
                schema: "teamops",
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
                schema: "teamops",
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
                name: "player_memberships",
                schema: "teamops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    end_reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    end_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    position = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    shirt_number = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true, collation: "C"),
                    is_loan = table.Column<bool>(type: "boolean", nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_player_memberships", x => x.id);
                    table.UniqueConstraint("ak_player_memberships_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_player_memberships_dates", "end_date IS NULL OR end_date >= start_date");
                    table.CheckConstraint("ck_player_memberships_end_note", "end_reason <> 'OTHER' OR end_note IS NOT NULL");
                    table.CheckConstraint("ck_player_memberships_end_reason", "end_reason IN ('RELEASED', 'TRANSFERRED_OUT', 'CONTRACT_EXPIRED', 'RETIRED', 'LOAN_RETURNED', 'OTHER')");
                    table.CheckConstraint("ck_player_memberships_ended", "(status = 'ENDED' AND end_date IS NOT NULL AND end_reason IS NOT NULL) OR (status <> 'ENDED' AND end_date IS NULL AND end_reason IS NULL AND end_note IS NULL)");
                    table.CheckConstraint("ck_player_memberships_position", "position <> ''");
                    table.CheckConstraint("ck_player_memberships_shirt_number", "shirt_number ~ '^[0-9]{1,3}$'");
                    table.CheckConstraint("ck_player_memberships_source", "source IN ('MANUAL', 'SEED')");
                    table.CheckConstraint("ck_player_memberships_status", "status IN ('ACTIVE', 'SUSPENDED', 'ENDED')");
                    table.CheckConstraint("ck_player_memberships_variant", "variant <> ''");
                });

            migrationBuilder.CreateTable(
                name: "player_membership_status_changes",
                schema: "teamops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_player_membership_status_changes", x => x.id);
                    table.CheckConstraint("ck_player_membership_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_player_membership_status_changes_from_status", "from_status IN ('ACTIVE', 'SUSPENDED', 'ENDED')");
                    table.CheckConstraint("ck_player_membership_status_changes_to_status", "to_status IN ('ACTIVE', 'SUSPENDED', 'ENDED')");
                    table.ForeignKey(
                        name: "fk_player_membership_status_changes_player_memberships_tenant_",
                        columns: x => new { x.tenant_id, x.membership_id },
                        principalSchema: "teamops",
                        principalTable: "player_memberships",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_aggregate_type_aggregate_id_sequence",
                schema: "teamops",
                table: "outbox_messages",
                columns: new[] { "aggregate_type", "aggregate_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_status_next_attempt_at_sequence",
                schema: "teamops",
                table: "outbox_messages",
                columns: new[] { "status", "next_attempt_at", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_player_membership_status_changes_tenant_id_membership_id_oc",
                schema: "teamops",
                table: "player_membership_status_changes",
                columns: new[] { "tenant_id", "membership_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_player_memberships_tenant_id_person_id_variant",
                schema: "teamops",
                table: "player_memberships",
                columns: new[] { "tenant_id", "person_id", "variant" });

            migrationBuilder.CreateIndex(
                name: "ix_player_memberships_tenant_id_team_id",
                schema: "teamops",
                table: "player_memberships",
                columns: new[] { "tenant_id", "team_id" });

            migrationBuilder.CreateIndex(
                name: "ux_player_memberships_tenant_id_team_id_person_id_open",
                schema: "teamops",
                table: "player_memberships",
                columns: new[] { "tenant_id", "team_id", "person_id" },
                unique: true,
                filter: "end_date IS NULL");

            migrationBuilder.EnableTenantRls("teamops", "player_memberships");
            migrationBuilder.EnableTenantRls("teamops", "player_membership_status_changes");
            migrationBuilder.AppendOnly("teamops", "player_membership_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inbox_messages",
                schema: "teamops");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "teamops");

            migrationBuilder.DropTable(
                name: "player_membership_status_changes",
                schema: "teamops");

            migrationBuilder.DropTable(
                name: "player_memberships",
                schema: "teamops");
        }
    }
}
