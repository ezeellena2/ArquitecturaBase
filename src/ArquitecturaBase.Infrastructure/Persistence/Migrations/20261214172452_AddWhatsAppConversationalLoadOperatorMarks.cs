using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWhatsAppConversationalLoadOperatorMarks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CarriesLoadValues",
                table: "WhatsAppOutgoingMessages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CarriesLoadValues",
                table: "WhatsAppMessages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LoadTapOutcome",
                table: "WhatsAppMessages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LoadTapReceiptId",
                table: "WhatsAppMessages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LoadTapSummaryAtUtc",
                table: "WhatsAppMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewJson",
                table: "WhatsAppConversationalLoads",
                type: "character varying(16384)",
                maxLength: 16384,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CarriesLoadValues",
                table: "WhatsAppOutgoingMessages");

            migrationBuilder.DropColumn(
                name: "CarriesLoadValues",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "LoadTapOutcome",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "LoadTapReceiptId",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "LoadTapSummaryAtUtc",
                table: "WhatsAppMessages");

            migrationBuilder.DropColumn(
                name: "ReviewJson",
                table: "WhatsAppConversationalLoads");
        }
    }
}
