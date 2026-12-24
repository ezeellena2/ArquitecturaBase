using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// El primero de dos despliegues (AB-49): el modelo suelta los enlaces de ingreso, retirados el 2026-11-16, y la tabla
    /// `LoginLinks` queda, porque la versión anterior todavía la lee y la vacía mientras conviven. La migración del despliegue
    /// siguiente la borra a mano: EF ya no la conoce.
    /// </summary>
    public partial class DetachLoginLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
