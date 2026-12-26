using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PublicFixtureDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_contest_schedule_versions_tenant_id_local_date",
                schema: "operations",
                table: "contest_schedule_versions",
                columns: new[] { "tenant_id", "local_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_contest_schedule_versions_tenant_id_local_date",
                schema: "operations",
                table: "contest_schedule_versions");
        }
    }
}
