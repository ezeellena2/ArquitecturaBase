using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFormDraftChannelModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ChannelModes",
                table: "FormDefinitions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_FormDefinitions_ChannelModes",
                table: "FormDefinitions",
                sql: "\"ChannelModes\" IS NULL OR \"ChannelModes\" BETWEEN 2 AND 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FormDefinitions_ChannelModes",
                table: "FormDefinitions");

            migrationBuilder.DropColumn(
                name: "ChannelModes",
                table: "FormDefinitions");
        }
    }
}
