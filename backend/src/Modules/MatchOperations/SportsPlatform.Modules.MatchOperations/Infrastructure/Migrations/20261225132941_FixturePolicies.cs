using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixturePolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fixture_policies",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entrant_conflict = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    entrant_gap_minutes = table.Column<int>(type: "integer", nullable: false),
                    venue_conflict = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    venue_buffer_minutes = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fixture_policies", x => x.id);
                    table.CheckConstraint("ck_fixture_policies_entrant_conflict", "entrant_conflict IN ('REFUSE', 'WARN')");
                    table.CheckConstraint("ck_fixture_policies_entrant_gap_minutes", "entrant_gap_minutes BETWEEN 0 AND 10080");
                    table.CheckConstraint("ck_fixture_policies_venue_buffer_minutes", "venue_buffer_minutes BETWEEN 0 AND 240");
                    table.CheckConstraint("ck_fixture_policies_venue_conflict", "venue_conflict IN ('REFUSE', 'WARN')");
                });

            migrationBuilder.CreateIndex(
                name: "ux_fixture_policies_tenant_id",
                schema: "operations",
                table: "fixture_policies",
                column: "tenant_id",
                unique: true);

            migrationBuilder.EnableTenantRls("operations", "fixture_policies");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fixture_policies",
                schema: "operations");
        }
    }
}
