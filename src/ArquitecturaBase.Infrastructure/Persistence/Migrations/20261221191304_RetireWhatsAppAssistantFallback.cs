using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RetireWhatsAppAssistantFallback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // «Cualquier otra cosa» left the agent on 2026-12-21. The previous image still reads and writes this column while the
            // bundle runs, so the drop that EF generated goes in the next deployment (docs/guides/migracion.md, «Convivencia de
            // versiones»): DropColumn("Fallback", "WhatsAppAssistantAgents") in Up and, in Down, AddColumn<string> jsonb, not null.
            // Until then the new image does not write it, so a first save needs a default: «No responder», as the previous image
            // serialized it (WhatsAppAssistantActionKind.NoReply is 5).
            migrationBuilder.AlterColumn<string>(
                name: "Fallback",
                table: "WhatsAppAssistantAgents",
                type: "jsonb",
                nullable: false,
                defaultValue: "{\"kind\":5}",
                oldClrType: typeof(string),
                oldType: "jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Fallback",
                table: "WhatsAppAssistantAgents",
                type: "jsonb",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldDefaultValue: "{\"kind\":5}");
        }
    }
}
