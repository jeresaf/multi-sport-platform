using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestOfficials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contest_officials",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    grade = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    licence_valid_until = table.Column<DateOnly>(type: "date", nullable: true),
                    assigned_by_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    assigned_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    removed_by_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    removed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contest_officials", x => x.id);
                    table.CheckConstraint("ck_contest_officials_assigned_by_kind", "assigned_by_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_contest_officials_removal", "num_nulls(removed_by_kind, removed_by_id, removed_at, removal_reason) = CASE status WHEN 'REMOVED' THEN 0 ELSE 4 END");
                    table.CheckConstraint("ck_contest_officials_removed_by_kind", "removed_by_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_contest_officials_status", "status IN ('ASSIGNED', 'REMOVED')");
                    table.ForeignKey(
                        name: "fk_contest_officials_contests",
                        columns: x => new { x.tenant_id, x.contest_id },
                        principalSchema: "operations",
                        principalTable: "contests",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contest_officials_tenant_id_contest_id",
                schema: "operations",
                table: "contest_officials",
                columns: new[] { "tenant_id", "contest_id" });

            migrationBuilder.CreateIndex(
                name: "ux_contest_officials_open",
                schema: "operations",
                table: "contest_officials",
                columns: new[] { "tenant_id", "person_id", "contest_id" },
                unique: true,
                filter: "status = 'ASSIGNED'");

            migrationBuilder.EnableTenantRls("operations", "contest_officials");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contest_officials",
                schema: "operations");
        }
    }
}
