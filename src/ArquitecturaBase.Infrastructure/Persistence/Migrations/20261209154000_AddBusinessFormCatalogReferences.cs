using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessFormCatalogReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BusinessFormCatalogReferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CatalogId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetKind = table.Column<short>(type: "smallint", nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubTargetId = table.Column<Guid>(type: "uuid", nullable: true),
                    CatalogFieldId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferenceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    CountsAsActiveUsage = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessFormCatalogReferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BusinessFormCatalogReferences_BusinessFormCatalogs_CatalogId",
                        column: x => x.CatalogId,
                        principalTable: "BusinessFormCatalogs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogReferences_CatalogId_CatalogFieldId",
                table: "BusinessFormCatalogReferences",
                columns: new[] { "CatalogId", "CatalogFieldId" },
                filter: "\"CatalogFieldId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogReferences_CatalogId_CountsAsActiveUsage",
                table: "BusinessFormCatalogReferences",
                columns: new[] { "CatalogId", "CountsAsActiveUsage" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogReferences_CatalogId_ReferenceId",
                table: "BusinessFormCatalogReferences",
                columns: new[] { "CatalogId", "ReferenceId" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogReferences_ReferenceId",
                table: "BusinessFormCatalogReferences",
                column: "ReferenceId",
                filter: "\"TargetKind\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessFormCatalogReferences_TargetKind_TargetId",
                table: "BusinessFormCatalogReferences",
                columns: new[] { "TargetKind", "TargetId" });

            migrationBuilder.CreateIndex(
                name: "UX_BusinessFormCatalogReferences_Dedup",
                table: "BusinessFormCatalogReferences",
                columns: new[] { "CatalogId", "TargetKind", "TargetId", "ReferenceId", "SubjectId" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.Sql(FormCatalogReferenceSql.Up.ReplaceLineEndings("\n"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(FormCatalogReferenceSql.Down.ReplaceLineEndings("\n"));

            migrationBuilder.DropTable(
                name: "BusinessFormCatalogReferences");
        }
    }
}
