using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHomeDailyQuota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AssistantRevision",
                table: "AiConnections",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HomeDailyQuota",
                table: "AiConnections",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HomeDailyQuota",
                table: "AiConnectionChanges",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssistantRevision",
                table: "AiConnections");

            migrationBuilder.DropColumn(
                name: "HomeDailyQuota",
                table: "AiConnections");

            migrationBuilder.DropColumn(
                name: "HomeDailyQuota",
                table: "AiConnectionChanges");
        }
    }
}
