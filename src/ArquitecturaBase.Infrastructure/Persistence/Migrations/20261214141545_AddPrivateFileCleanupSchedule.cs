using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPrivateFileCleanupSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CleanupFrequency",
                table: "SystemSettings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Hourly");

            migrationBuilder.AddColumn<string>(
                name: "CleanupMode",
                table: "SystemSettings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Automatic");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CleanupFrequency",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "CleanupMode",
                table: "SystemSettings");
        }
    }
}
