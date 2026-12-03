using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskRequestClosureAndDeletedStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAtUtc",
                table: "HelpdeskRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequests_TicketStatus_ClosedAtUtc",
                table: "HelpdeskRequests",
                columns: new[] { "TicketStatus", "ClosedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_HelpdeskRequests_TicketStatus_ClosedAtUtc",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClosedAtUtc",
                table: "HelpdeskRequests");
        }
    }
}
