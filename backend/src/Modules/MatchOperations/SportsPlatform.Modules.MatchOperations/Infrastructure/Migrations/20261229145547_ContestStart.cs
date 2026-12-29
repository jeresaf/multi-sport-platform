using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsPlatform.Modules.MatchOperations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestStart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "coverage",
                schema: "operations",
                table: "contests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ended_at",
                schema: "operations",
                table: "contests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "rules_version",
                schema: "operations",
                table: "contests",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "started_at",
                schema: "operations",
                table: "contests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                schema: "operations",
                table: "contest_status_changes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_coverage",
                schema: "operations",
                table: "contests",
                sql: "coverage IN ('RESULT_ONLY', 'BASIC', 'STANDARD', 'DETAILED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_ended",
                schema: "operations",
                table: "contests",
                sql: "ended_at IS NULL OR (started_at IS NOT NULL AND ended_at >= started_at)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_rules_version",
                schema: "operations",
                table: "contests",
                sql: "rules_version >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contests_started",
                schema: "operations",
                table: "contests",
                sql: "num_nulls(started_at, rules_version, coverage) IN (0, 3) AND (started_at IS NULL OR status NOT IN ('NOT_STARTED', 'DELAYED', 'POSTPONED', 'CANCELLED')) AND (started_at IS NOT NULL OR status NOT IN ('LIVE', 'INTERRUPTED', 'SUSPENDED'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_contest_status_changes_reason",
                schema: "operations",
                table: "contest_status_changes",
                sql: "reason IS NOT NULL OR (to_status = 'LIVE' AND from_status <> 'ENDED') OR (from_status = 'LIVE' AND to_status = 'ENDED')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_coverage",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_ended",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_rules_version",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contests_started",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropCheckConstraint(
                name: "ck_contest_status_changes_reason",
                schema: "operations",
                table: "contest_status_changes");

            migrationBuilder.DropColumn(
                name: "coverage",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropColumn(
                name: "ended_at",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropColumn(
                name: "rules_version",
                schema: "operations",
                table: "contests");

            migrationBuilder.DropColumn(
                name: "started_at",
                schema: "operations",
                table: "contests");

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                schema: "operations",
                table: "contest_status_changes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);
        }
    }
}
