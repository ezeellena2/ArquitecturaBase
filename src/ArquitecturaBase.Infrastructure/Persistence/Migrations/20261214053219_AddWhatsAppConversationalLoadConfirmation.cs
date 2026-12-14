using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWhatsAppConversationalLoadConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ConfirmFailureCount",
                table: "WhatsAppConversationalLoads",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ConfirmFirstFailureAtUtc",
                table: "WhatsAppConversationalLoads",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ConfirmingFilesJson",
                table: "WhatsAppConversationalLoads",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ReceiptSpent",
                table: "WhatsAppConversationalLoads",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConfirmFailureCount",
                table: "WhatsAppConversationalLoads");

            migrationBuilder.DropColumn(
                name: "ConfirmFirstFailureAtUtc",
                table: "WhatsAppConversationalLoads");

            migrationBuilder.DropColumn(
                name: "ConfirmingFilesJson",
                table: "WhatsAppConversationalLoads");

            migrationBuilder.DropColumn(
                name: "ReceiptSpent",
                table: "WhatsAppConversationalLoads");
        }
    }
}
