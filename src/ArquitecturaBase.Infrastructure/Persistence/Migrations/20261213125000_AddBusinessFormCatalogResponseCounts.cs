using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A5: the responses of each form that hold each catalog, kept by statement triggers on the reference index
    /// (FormCatalogResponseCountSql), so the uses of a catalog do not read the references its responses leave. Up counts what the
    /// index already holds under its lock; nothing else changes and the previous image keeps writing the index, now counted.
    /// </summary>
    public partial class AddBusinessFormCatalogResponseCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(FormCatalogResponseCountSql.Up.ReplaceLineEndings("\n"));
            migrationBuilder.Sql(FormCatalogResponseCountSql.Backfill.ReplaceLineEndings("\n"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(FormCatalogResponseCountSql.Down.ReplaceLineEndings("\n"));
        }
    }
}
