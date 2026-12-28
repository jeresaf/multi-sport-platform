using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LiveContestStatuses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_status",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contest_status_changes_statuses",
                schema: "operations",
                table: "contest_status_changes");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_status",
                schema: "operations",
                table: "contests",
                sql: "status IN ('NOT_STARTED', 'DELAYED', 'POSTPONED', 'CANCELLED', 'LIVE', 'INTERRUPTED', 'SUSPENDED', 'ABANDONED', 'ENDED', 'CLOSED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contest_status_changes_statuses",
                schema: "operations",
                table: "contest_status_changes",
                sql: "from_status IN ('NOT_STARTED', 'DELAYED', 'POSTPONED', 'CANCELLED', 'LIVE', 'INTERRUPTED', 'SUSPENDED', 'ABANDONED', 'ENDED', 'CLOSED') AND to_status IN ('NOT_STARTED', 'DELAYED', 'POSTPONED', 'CANCELLED', 'LIVE', 'INTERRUPTED', 'SUSPENDED', 'ABANDONED', 'ENDED', 'CLOSED') AND from_status <> to_status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_status",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contest_status_changes_statuses",
                schema: "operations",
                table: "contest_status_changes");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_status",
                schema: "operations",
                table: "contests",
                sql: "status IN ('NOT_STARTED', 'POSTPONED', 'CANCELLED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contest_status_changes_statuses",
                schema: "operations",
                table: "contest_status_changes",
                sql: "from_status IN ('NOT_STARTED', 'POSTPONED', 'CANCELLED') AND to_status IN ('NOT_STARTED', 'POSTPONED', 'CANCELLED') AND from_status <> to_status");
        }
    }
}
