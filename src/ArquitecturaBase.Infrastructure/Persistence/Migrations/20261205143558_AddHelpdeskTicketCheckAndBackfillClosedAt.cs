using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskTicketCheckAndBackfillClosedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TicketCheckedAtUtc",
                table: "HelpdeskRequests",
                type: "timestamp with time zone",
                nullable: true);

            // Data (AB-257): the requests closed before AddHelpdeskRequestClosureAndDeletedStatus have no closing date, and the query to
            // Jira never touches a ticket that does not change again, so the daily pass would never delete them. They get the best date
            // they have: their last change, which is not before the closing, or else their creation.
            migrationBuilder.Sql("""
                UPDATE "HelpdeskRequests"
                SET "ClosedAtUtc" = COALESCE("ModifiedAtUtc", "CreatedAtUtc")
                WHERE "ClosedAtUtc" IS NULL AND "TicketStatus" IN ('Done', 'Deleted');
                """.ReplaceLineEndings("\n"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The filled closing dates stay: the previous schema has the column, and a date is valid there.
            migrationBuilder.DropColumn(
                name: "TicketCheckedAtUtc",
                table: "HelpdeskRequests");
        }
    }
}
