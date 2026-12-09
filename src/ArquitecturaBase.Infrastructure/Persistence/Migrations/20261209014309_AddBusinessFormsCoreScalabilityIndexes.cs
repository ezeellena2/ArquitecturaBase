using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessFormsCoreScalabilityIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BusinessFormRecords_Current_DefinitionId_Number",
                table: "BusinessFormRecords");

            migrationBuilder.CreateIndex(
                name: "IX_FormDraftChanges_DefinitionId_ConfirmedRevision_Id",
                table: "FormDraftChanges",
                columns: new[] { "DefinitionId", "ConfirmedRevision", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormRecords_Current_DefinitionId_Number",
                table: "BusinessFormRecords",
                columns: new[] { "DefinitionId", "Number" },
                filter: "\"ReplacedByRecordId\" IS NULL")
                .Annotation("Npgsql:IndexInclude", new[] { "State" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormActionRuns_Open_NextCheckAtUtc",
                table: "BusinessFormActionRuns",
                columns: new[] { "State", "NextCheckAtUtc", "AcceptedAtUtc" },
                filter: "\"State\" IN ('Waiting', 'Running')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FormDraftChanges_DefinitionId_ConfirmedRevision_Id",
                table: "FormDraftChanges");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormRecords_Current_DefinitionId_Number",
                table: "BusinessFormRecords");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormActionRuns_Open_NextCheckAtUtc",
                table: "BusinessFormActionRuns");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormRecords_Current_DefinitionId_Number",
                table: "BusinessFormRecords",
                columns: new[] { "DefinitionId", "Number" },
                filter: "\"ReplacedByRecordId\" IS NULL");
        }
    }
}
