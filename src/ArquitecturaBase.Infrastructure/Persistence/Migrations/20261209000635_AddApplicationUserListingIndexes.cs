using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApplicationUserListingIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_NotDeleted_CreatedAtUtc_Id",
                table: "AspNetUsers",
                columns: new[] { "CreatedAtUtc", "Id" },
                descending: new[] { true, false },
                filter: "NOT \"IsDeleted\"");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_NotDeleted_IsActive_CreatedAtUtc_Id",
                table: "AspNetUsers",
                columns: new[] { "IsActive", "CreatedAtUtc", "Id" },
                descending: new[] { false, true, false },
                filter: "NOT \"IsDeleted\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_NotDeleted_CreatedAtUtc_Id",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_NotDeleted_IsActive_CreatedAtUtc_Id",
                table: "AspNetUsers");
        }
    }
}
