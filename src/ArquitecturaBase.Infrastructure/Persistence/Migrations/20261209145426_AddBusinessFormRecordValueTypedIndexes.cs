using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessFormRecordValueTypedIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormRecordValues_Boolean",
                table: "BusinessFormRecordValues",
                columns: new[] { "DefinitionId", "FieldId", "BooleanValue" },
                filter: "\"BooleanValue\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormRecordValues_Choice",
                table: "BusinessFormRecordValues",
                columns: new[] { "DefinitionId", "FieldId", "ChoiceId" },
                filter: "\"ChoiceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormRecordValues_Date",
                table: "BusinessFormRecordValues",
                columns: new[] { "DefinitionId", "FieldId", "DateValue" },
                filter: "\"DateValue\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormRecordValues_Decimal",
                table: "BusinessFormRecordValues",
                columns: new[] { "DefinitionId", "FieldId", "DecimalValue" },
                filter: "\"DecimalValue\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BusinessFormRecordValues_Boolean",
                table: "BusinessFormRecordValues");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormRecordValues_Choice",
                table: "BusinessFormRecordValues");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormRecordValues_Date",
                table: "BusinessFormRecordValues");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormRecordValues_Decimal",
                table: "BusinessFormRecordValues");
        }
    }
}
