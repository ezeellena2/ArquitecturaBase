using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class McpConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "McpConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    AuthMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    HeaderName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ProtectedSecret = table.Column<string>(type: "text", nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LastDiscoveredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastDiscoveryStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LastDiscoveryErrorCode = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpConnections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "McpConnectionTools",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ServerDescription = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Compatibility = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    State = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    SchemaJson = table.Column<string>(type: "text", nullable: true),
                    SchemaSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ApprovedSchemaJson = table.Column<string>(type: "text", nullable: true),
                    ApprovedSchemaSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RequiredPermissionCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AdminDescription = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpConnectionTools", x => x.Id);
                    table.ForeignKey(
                        name: "FK_McpConnectionTools_McpConnections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "McpConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_McpConnectionTools_ConnectionId_Name",
                table: "McpConnectionTools",
                columns: new[] { "ConnectionId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_McpConnectionTools_State",
                table: "McpConnectionTools",
                column: "State");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "McpConnectionTools");

            migrationBuilder.DropTable(
                name: "McpConnections");
        }
    }
}
