using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsPlatform.Modules.TeamOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlayerMembershipEndReasonAddedInError : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_player_memberships_end_reason",
                schema: "teamops",
                table: "player_memberships");

            migrationBuilder.AddCheckConstraint(
                name: "ck_player_memberships_end_reason",
                schema: "teamops",
                table: "player_memberships",
                sql: "end_reason IN ('RELEASED', 'TRANSFERRED_OUT', 'CONTRACT_EXPIRED', 'RETIRED', 'LOAN_RETURNED', 'OTHER', 'ADDED_IN_ERROR')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_player_memberships_end_reason",
                schema: "teamops",
                table: "player_memberships");

            migrationBuilder.AddCheckConstraint(
                name: "ck_player_memberships_end_reason",
                schema: "teamops",
                table: "player_memberships",
                sql: "end_reason IN ('RELEASED', 'TRANSFERRED_OUT', 'CONTRACT_EXPIRED', 'RETIRED', 'LOAN_RETURNED', 'OTHER')");
        }
    }
}
