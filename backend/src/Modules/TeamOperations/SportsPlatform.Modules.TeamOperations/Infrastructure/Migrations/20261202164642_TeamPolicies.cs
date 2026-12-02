using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;

#nullable disable

namespace SportsPlatform.Modules.TeamOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TeamPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "team_policies",
                schema: "teamops",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_concurrency = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    shirt_number_clash = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_team_policies", x => x.id);
                    table.CheckConstraint("ck_team_policies_membership_concurrency", "membership_concurrency IN ('ONE_PER_VARIANT', 'ANY')");
                    table.CheckConstraint("ck_team_policies_shirt_number_clash", "shirt_number_clash IN ('REFUSE', 'WARN')");
                });

            migrationBuilder.CreateIndex(
                name: "ux_team_policies_tenant_id",
                schema: "teamops",
                table: "team_policies",
                column: "tenant_id",
                unique: true);

            migrationBuilder.EnableTenantRls("teamops", "team_policies");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "team_policies",
                schema: "teamops");
        }
    }
}
