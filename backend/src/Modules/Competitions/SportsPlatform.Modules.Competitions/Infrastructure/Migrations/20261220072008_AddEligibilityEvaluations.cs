using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEligibilityEvaluations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_roster_entries_tenant_id_id",
                schema: "competition",
                table: "roster_entries",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "eligibility_evaluations",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    roster_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reasons = table.Column<string[]>(type: "character varying(30)[]", nullable: false),
                    consent_requirement = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rules_version = table.Column<int>(type: "integer", nullable: true),
                    evaluated_on = table.Column<DateOnly>(type: "date", nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_eligibility_evaluations", x => x.id);
                    table.CheckConstraint("ck_eligibility_evaluations_consent_requirement", "consent_requirement IN ('OFF', 'RECOMMENDED', 'REQUIRED')");
                    table.CheckConstraint("ck_eligibility_evaluations_reasons", "reasons <@ ARRAY['MEMBERSHIP_MISSING', 'MEMBERSHIP_SUSPENDED', 'AGE_OUT_OF_RANGE', 'AGE_UNKNOWN', 'CONSENT_MISSING']::character varying(30)[] AND (result = 'ELIGIBLE') = (cardinality(reasons) = 0)");
                    table.CheckConstraint("ck_eligibility_evaluations_result", "result IN ('ELIGIBLE', 'CONDITIONAL', 'INELIGIBLE')");
                    table.ForeignKey(
                        name: "fk_eligibility_evaluations_roster_entries",
                        columns: x => new { x.tenant_id, x.roster_entry_id },
                        principalSchema: "competition",
                        principalTable: "roster_entries",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_eligibility_evaluations_tenant_id_roster_entry_id_sequence",
                schema: "competition",
                table: "eligibility_evaluations",
                columns: new[] { "tenant_id", "roster_entry_id", "sequence" });

            migrationBuilder.EnableTenantRls("competition", "eligibility_evaluations");
            migrationBuilder.AppendOnly("competition", "eligibility_evaluations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "eligibility_evaluations",
                schema: "competition");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_roster_entries_tenant_id_id",
                schema: "competition",
                table: "roster_entries");
        }
    }
}
