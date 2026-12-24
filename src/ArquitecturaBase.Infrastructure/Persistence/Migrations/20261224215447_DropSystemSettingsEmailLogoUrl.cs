using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Borra a mano la columna `EmailLogoUrl` (AB-270): salió del modelo el 2026-11-27, cuando el logo subido la reemplazó, y
    /// ninguna versión publicada desde entonces la lee.
    /// </summary>
    public partial class DropSystemSettingsEmailLogoUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmailLogoUrl",
                table: "SystemSettings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmailLogoUrl",
                table: "SystemSettings",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);
        }
    }
}
