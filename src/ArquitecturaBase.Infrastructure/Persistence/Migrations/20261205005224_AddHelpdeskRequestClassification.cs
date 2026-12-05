using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskRequestClassification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClassificationComponentId",
                table: "HelpdeskRequests",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClassificationComponentName",
                table: "HelpdeskRequests",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ClassificationOperationId",
                table: "HelpdeskRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClassificationOptions",
                table: "HelpdeskRequests",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClassificationPriorityId",
                table: "HelpdeskRequests",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClassificationPriorityName",
                table: "HelpdeskRequests",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClassificationReason",
                table: "HelpdeskRequests",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ClassificationRequestedAtUtc",
                table: "HelpdeskRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClassificationState",
                table: "HelpdeskRequests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Undecided");

            migrationBuilder.AddColumn<string>(
                name: "UnclassifiedReason",
                table: "HelpdeskRequests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClassificationComponentId",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationComponentName",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationOperationId",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationOptions",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationPriorityId",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationPriorityName",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationReason",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationRequestedAtUtc",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ClassificationState",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "UnclassifiedReason",
                table: "HelpdeskRequests");
        }
    }
}
