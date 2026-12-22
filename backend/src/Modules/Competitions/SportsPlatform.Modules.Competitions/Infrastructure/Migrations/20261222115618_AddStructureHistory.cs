using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SportsPlatform.BuildingBlocks.Persistence;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStructureHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "structure_status_changes",
                schema: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    edition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    draw_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    to_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    actor_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_structure_status_changes", x => x.id);
                    table.CheckConstraint("ck_structure_status_changes_actor_kind", "actor_kind IN ('USER', 'SYSTEM', 'ANONYMOUS')");
                    table.CheckConstraint("ck_structure_status_changes_from_status", "from_status IN ('NONE', 'DRAFT', 'PUBLISHED')");
                    table.CheckConstraint("ck_structure_status_changes_reason", "(from_status = 'PUBLISHED' AND to_status = 'DRAFT') = (reason IS NOT NULL) AND (reason IS NULL OR char_length(btrim(reason)) BETWEEN 1 AND 500)");
                    table.CheckConstraint("ck_structure_status_changes_to_status", "to_status IN ('NONE', 'DRAFT', 'PUBLISHED')");
                    table.ForeignKey(
                        name: "fk_structure_status_changes_draws",
                        columns: x => new { x.tenant_id, x.draw_id },
                        principalSchema: "competition",
                        principalTable: "draws",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_structure_status_changes_editions_tenant_id_edition_id",
                        columns: x => new { x.tenant_id, x.edition_id },
                        principalSchema: "competition",
                        principalTable: "editions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_structure_status_changes_tenant_id_draw_id",
                schema: "competition",
                table: "structure_status_changes",
                columns: new[] { "tenant_id", "draw_id" });

            migrationBuilder.CreateIndex(
                name: "ix_structure_status_changes_tenant_id_edition_id_sequence",
                schema: "competition",
                table: "structure_status_changes",
                columns: new[] { "tenant_id", "edition_id", "sequence" });

            // One row for every draw made before S09-T5b (each made the structure DRAFT): from NONE for an edition's first
            // draw, from DRAFT for a later one, by whoever drew it, in the order drawn. Forced RLS hides the draws from the
            // migrator, their owner: the helper lifts FORCE on them for the copy, and the new table gets RLS only after it.
            // No structure was published before S09-T5b, so there is no publish or reopen to copy.
            migrationBuilder.UpdateTenantRowsAsOwner("competition", "draws", """
                INSERT INTO competition.structure_status_changes
                    (id, tenant_id, edition_id, draw_id, from_status, to_status, reason, actor_kind, actor_id, occurred_at,
                     created_at, created_by)
                SELECT gen_random_uuid(), d.tenant_id, d.edition_id, d.id,
                       CASE WHEN lag(d.id) OVER (PARTITION BY d.tenant_id, d.edition_id ORDER BY d.sequence) IS NULL
                            THEN 'NONE' ELSE 'DRAFT' END,
                       'DRAFT', NULL,
                       CASE WHEN d.drawn_by = '00000000-0000-7000-8000-000000000001' THEN 'SYSTEM' ELSE 'USER' END,
                       d.drawn_by, d.drawn_at, d.created_at, d.created_by
                FROM competition.draws d
                ORDER BY d.sequence;
                """);

            migrationBuilder.EnableTenantRls("competition", "structure_status_changes");
            migrationBuilder.AppendOnly("competition", "structure_status_changes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "structure_status_changes",
                schema: "competition");
        }
    }
}
