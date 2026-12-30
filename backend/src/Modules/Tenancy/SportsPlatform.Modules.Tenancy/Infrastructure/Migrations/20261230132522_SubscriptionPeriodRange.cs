using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsPlatform.Modules.Tenancy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SubscriptionPeriodRange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "ck_subscription_periods_range",
                schema: "tenancy",
                table: "subscription_periods",
                sql: "starts_on >= DATE '2000-01-01' AND ends_on <= DATE '2100-12-31'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_subscription_periods_range",
                schema: "tenancy",
                table: "subscription_periods");
        }
    }
}
