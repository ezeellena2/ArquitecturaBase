using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskRequestVideo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "VideoFileId",
                table: "HelpdeskRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequests_VideoFileId",
                table: "HelpdeskRequests",
                column: "VideoFileId");

            migrationBuilder.AddForeignKey(
                name: "FK_HelpdeskRequests_StoredFiles_VideoFileId",
                table: "HelpdeskRequests",
                column: "VideoFileId",
                principalTable: "StoredFiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HelpdeskRequests_StoredFiles_VideoFileId",
                table: "HelpdeskRequests");

            migrationBuilder.DropIndex(
                name: "IX_HelpdeskRequests_VideoFileId",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "VideoFileId",
                table: "HelpdeskRequests");
        }
    }
}
