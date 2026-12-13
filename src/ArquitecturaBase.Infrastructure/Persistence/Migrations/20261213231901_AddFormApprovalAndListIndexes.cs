using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFormApprovalAndListIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_FormReceivedDocuments_ReviewedByUserId",
                table: "FormReceivedDocuments",
                column: "ReviewedByUserId",
                filter: "\"ReviewedByUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FormDefinitions_NotDeleted_DisplayNameEn_Id",
                table: "FormDefinitions",
                columns: new[] { "DisplayNameEn", "Id" },
                filter: "NOT \"IsDeleted\"");

            migrationBuilder.CreateIndex(
                name: "IX_FormDefinitions_NotDeleted_DisplayNameEs_Id",
                table: "FormDefinitions",
                columns: new[] { "DisplayNameEs", "Id" },
                filter: "NOT \"IsDeleted\"");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormRecords_CorrectedByUserId",
                table: "BusinessFormRecords",
                column: "CorrectedByUserId",
                filter: "\"CorrectedByUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogs_DisplayNameEn_Id",
                table: "BusinessFormCatalogs",
                columns: new[] { "DisplayNameEn", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogs_DisplayNameEs_Id",
                table: "BusinessFormCatalogs",
                columns: new[] { "DisplayNameEs", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogs_Kind",
                table: "BusinessFormCatalogs",
                column: "Kind");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FormReceivedDocuments_ReviewedByUserId",
                table: "FormReceivedDocuments");

            migrationBuilder.DropIndex(
                name: "IX_FormDefinitions_NotDeleted_DisplayNameEn_Id",
                table: "FormDefinitions");

            migrationBuilder.DropIndex(
                name: "IX_FormDefinitions_NotDeleted_DisplayNameEs_Id",
                table: "FormDefinitions");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormRecords_CorrectedByUserId",
                table: "BusinessFormRecords");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormCatalogs_DisplayNameEn_Id",
                table: "BusinessFormCatalogs");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormCatalogs_DisplayNameEs_Id",
                table: "BusinessFormCatalogs");

            migrationBuilder.DropIndex(
                name: "IX_BusinessFormCatalogs_Kind",
                table: "BusinessFormCatalogs");
        }
    }
}
