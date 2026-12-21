using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEligibilityOverrides : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_eligibility_evaluations_tenant_id_id",
                schema: "competition",
                table: "eligibility_evaluations",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "eligibility_overrides",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    roster_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evaluation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evaluation_sequence = table.Column<long>(type: "bigint", nullable: false),
                    overridden_result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    overridden_reasons = table.Column<string[]>(type: "character varying(30)[]", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: true),
                    overridden_by = table.Column<Guid>(type: "uuid", nullable: false),
                    overridden_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_eligibility_overrides", x => x.id);
                    table.CheckConstraint("ck_eligibility_overrides_overridden_reasons", "overridden_reasons <@ ARRAY['MEMBERSHIP_MISSING', 'MEMBERSHIP_SUSPENDED', 'AGE_OUT_OF_RANGE', 'AGE_UNKNOWN', 'CONSENT_MISSING']::character varying(30)[] AND cardinality(overridden_reasons) > 0");
                    table.CheckConstraint("ck_eligibility_overrides_overridden_result", "overridden_result IN ('CONDITIONAL', 'INELIGIBLE')");
                    table.CheckConstraint("ck_eligibility_overrides_reason", "char_length(btrim(reason)) BETWEEN 1 AND 500");
                    table.ForeignKey(
                        name: "fk_eligibility_overrides_eligibility_evaluations",
                        columns: x => new { x.tenant_id, x.evaluation_id },
                        principalSchema: "competition",
                        principalTable: "eligibility_evaluations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eligibility_overrides_roster_entries",
                        columns: x => new { x.tenant_id, x.roster_entry_id },
                        principalSchema: "competition",
                        principalTable: "roster_entries",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_eligibility_overrides_tenant_id_evaluation_id",
                schema: "competition",
                table: "eligibility_overrides",
                columns: new[] { "tenant_id", "evaluation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_eligibility_overrides_tenant_id_roster_entry_id_sequence",
                schema: "competition",
                table: "eligibility_overrides",
                columns: new[] { "tenant_id", "roster_entry_id", "sequence" });

            migrationBuilder.EnableTenantRls("competition", "eligibility_overrides");
            migrationBuilder.AppendOnly("competition", "eligibility_overrides");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "eligibility_overrides",
                schema: "competition");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_eligibility_evaluations_tenant_id_id",
                schema: "competition",
                table: "eligibility_evaluations");
        }
    }
}
