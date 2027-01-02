using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddScheduledJobPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ScheduledJobs",
                table: "SystemSettings",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.Sql("""
                UPDATE "SystemSettings"
                SET "ScheduledJobs" = jsonb_build_object('private-file-cleanup',
                    jsonb_build_object('mode', "CleanupMode", 'frequency', "CleanupFrequency"))
                WHERE "CleanupMode" <> 'Automatic' OR "CleanupFrequency" <> 'Hourly';
                """.ReplaceLineEndings("\n"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ScheduledJobs",
                table: "SystemSettings");
        }
    }
}
