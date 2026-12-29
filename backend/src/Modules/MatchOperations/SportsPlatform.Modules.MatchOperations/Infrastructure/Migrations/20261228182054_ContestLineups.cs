using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestLineups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contest_lineups",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    registration_id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_lineups", x => x.id);
                    table.UniqueConstraint("ak_contest_lineups_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_contest_lineups_side", "side IN ('HOME', 'AWAY')");
                    table.CheckConstraint("ck_contest_lineups_status", "status IN ('DRAFT', 'SUBMITTED', 'APPROVED', 'LOCKED')");
                    table.ForeignKey(
                        name: "fk_contest_lineups_contests",
                        columns: x => new { x.tenant_id, x.contest_id },
                        principalSchema: "operations",
                        principalTable: "contests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "contest_lineup_players",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lineup_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    roster_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    shirt_number = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    position = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    special_roles = table.Column<string[]>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_lineup_players", x => x.id);
                    table.CheckConstraint("ck_contest_lineup_players_role", "role IN ('STARTER', 'BENCH')");
                    table.CheckConstraint("ck_contest_lineup_players_sequence", "sequence > 0");
                    table.ForeignKey(
                        name: "fk_contest_lineup_players_contest_lineups",
                        columns: x => new { x.tenant_id, x.lineup_id },
                        principalSchema: "operations",
                        principalTable: "contest_lineups",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "contest_lineup_staff",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lineup_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_lineup_staff", x => x.id);
                    table.CheckConstraint("ck_contest_lineup_staff_sequence", "sequence > 0");
                    table.ForeignKey(
                        name: "fk_contest_lineup_staff_contest_lineups",
                        columns: x => new { x.tenant_id, x.lineup_id },
                        principalSchema: "operations",
                        principalTable: "contest_lineups",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contest_lineup_players_tenant_id_lineup_id_person_id",
                schema: "operations",
                table: "contest_lineup_players",
                columns: new[] { "tenant_id", "lineup_id", "person_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contest_lineup_players_tenant_id_lineup_id_shirt_number",
                schema: "operations",
                table: "contest_lineup_players",
                columns: new[] { "tenant_id", "lineup_id", "shirt_number" },
                unique: true,
                filter: "shirt_number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_contest_lineup_staff_tenant_id_lineup_id_person_id_role",
                schema: "operations",
                table: "contest_lineup_staff",
                columns: new[] { "tenant_id", "lineup_id", "person_id", "role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contest_lineups_tenant_id_contest_id_side",
                schema: "operations",
                table: "contest_lineups",
                columns: new[] { "tenant_id", "contest_id", "side" },
                unique: true);
            migrationBuilder.EnableTenantRls("operations", "contest_lineups");
            migrationBuilder.EnableTenantRls("operations", "contest_lineup_players");
            migrationBuilder.EnableTenantRls("operations", "contest_lineup_staff");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contest_lineup_players",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "contest_lineup_staff",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "contest_lineups",
                schema: "operations");
        }
    }
}
