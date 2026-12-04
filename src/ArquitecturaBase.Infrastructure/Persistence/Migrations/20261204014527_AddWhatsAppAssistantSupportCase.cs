using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWhatsAppAssistantSupportCase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SupportCaseActive",
                table: "WhatsAppAssistantAgents",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A disabled support case or an own case using SupportRequest (kind 6) cannot be represented in the previous schema.
            migrationBuilder.Sql("""
                LOCK TABLE "WhatsAppAssistantAgents" IN ACCESS EXCLUSIVE MODE;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "WhatsAppAssistantAgents" WHERE NOT "SupportCaseActive" OR "Cases" @> '[{"action":{"kind":6}}]'::jsonb) THEN
                        RAISE EXCEPTION 'WhatsApp assistant agents with the support case disabled or a support request action cannot be represented by the previous schema.';
                    END IF;
                END;
                $$;
                """.ReplaceLineEndings("\n"));

            migrationBuilder.DropColumn(
                name: "SupportCaseActive",
                table: "WhatsAppAssistantAgents");
        }
    }
}
