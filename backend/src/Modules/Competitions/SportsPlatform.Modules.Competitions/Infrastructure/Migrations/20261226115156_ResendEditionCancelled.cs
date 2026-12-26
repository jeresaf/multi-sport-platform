using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportsPlatform.Modules.Competitions.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ResendEditionCancelled : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Editions cancelled before Match Operations consumed the event (S10-T3b2) keep their fixtures: it is delivered
            // again, now to that consumer; nothing else consumes it. It is due already, and the outbox has no RLS.
            // Stop an older API before migrating: it would mark the events processed again without a consumer.
            migrationBuilder.Sql("""
                UPDATE competition.outbox_messages
                SET status = 'PENDING', attempts = 0, processed_at = NULL
                WHERE event_name = 'EditionCancelled' AND status = 'PROCESSED';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: a message delivered again is processed again.
        }
    }
}
