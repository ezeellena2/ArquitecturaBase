using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskChannelRequestOrigin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Origin",
                table: "HelpdeskRequests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "App");

            migrationBuilder.AddColumn<Guid>(
                name: "ProposalId",
                table: "HelpdeskRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequests_ProposalId",
                table: "HelpdeskRequests",
                column: "ProposalId",
                unique: true,
                filter: "\"ProposalId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_HelpdeskRequests_ProposalId",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "Origin",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ProposalId",
                table: "HelpdeskRequests");
        }
    }
}
