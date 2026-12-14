using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFormVersionChannelModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ChannelModes",
                table: "BusinessFormVersions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_BusinessFormVersions_ChannelModes",
                table: "BusinessFormVersions",
                sql: "\"ChannelModes\" IS NULL OR \"ChannelModes\" BETWEEN 1 AND 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_BusinessFormVersions_ChannelModes",
                table: "BusinessFormVersions");

            migrationBuilder.DropColumn(
                name: "ChannelModes",
                table: "BusinessFormVersions");
        }
    }
}
