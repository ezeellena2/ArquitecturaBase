using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiProviderEndpointAndChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Endpoint",
                table: "AiConnections",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Endpoint",
                table: "AiConnectionChanges",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AiConnectionChecks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Model = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Endpoint = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ConnectionRevision = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ConnectionStep = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ToolCallStep = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ToolResultStep = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    FailureCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    InputTokens = table.Column<long>(type: "bigint", nullable: true),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: true),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiConnectionChecks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiConnectionChecks_OperatorId_RequestId",
                table: "AiConnectionChecks",
                columns: new[] { "OperatorId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiConnectionChecks_StartedAtUtc",
                table: "AiConnectionChecks",
                column: "StartedAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiConnectionChecks");

            migrationBuilder.DropColumn(
                name: "Endpoint",
                table: "AiConnections");

            migrationBuilder.DropColumn(
                name: "Endpoint",
                table: "AiConnectionChanges");
        }
    }
}
