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
            // A request created from a channel (its origin and the proposal that created it) cannot be represented in the previous
            // schema: going back would turn it into a request of the app, without a trace of the chat.
            migrationBuilder.Sql("""
                LOCK TABLE "HelpdeskRequests" IN ACCESS EXCLUSIVE MODE;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "HelpdeskRequests" WHERE "Origin" <> 'App' OR "ProposalId" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Support requests created from a channel cannot be represented by the previous schema.';
                    END IF;
                END;
                $$;
                """.ReplaceLineEndings("\n"));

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
