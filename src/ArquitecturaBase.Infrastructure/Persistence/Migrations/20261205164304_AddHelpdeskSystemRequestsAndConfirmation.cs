using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskSystemRequestsAndConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "RequesterUserId",
                table: "HelpdeskRequests",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<DateTime>(
                name: "ConfirmedAtUtc",
                table: "HelpdeskRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureFingerprint",
                table: "HelpdeskRequests",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FailureOccurrences",
                table: "HelpdeskRequests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<Guid>(
                name: "AuthorUserId",
                table: "HelpdeskReplies",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequests_FailureFingerprint",
                table: "HelpdeskRequests",
                column: "FailureFingerprint",
                unique: true,
                filter: "\"FailureFingerprint\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A system request (no requester, its failure) and the answers to «¿Se arregló?» or a failure that came back (their
            // kinds, a reply without author) cannot be represented in the previous schema, which could not even read them.
            migrationBuilder.Sql("""
                LOCK TABLE "HelpdeskRequests", "HelpdeskReplies" IN ACCESS EXCLUSIVE MODE;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "HelpdeskRequests"
                               WHERE "Origin" = 'System' OR "RequesterUserId" IS NULL OR "FailureFingerprint" IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM "HelpdeskReplies"
                                   WHERE "Kind" IN ('Fixed', 'StillHappening', 'Recurred') OR "AuthorUserId" IS NULL) THEN
                        RAISE EXCEPTION 'System support requests and answers to whether a request was fixed cannot be represented by the previous schema.';
                    END IF;
                END;
                $$;
                """.ReplaceLineEndings("\n"));

            migrationBuilder.DropIndex(
                name: "IX_HelpdeskRequests_FailureFingerprint",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "ConfirmedAtUtc",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "FailureFingerprint",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "FailureOccurrences",
                table: "HelpdeskRequests");

            migrationBuilder.AlterColumn<Guid>(
                name: "RequesterUserId",
                table: "HelpdeskRequests",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "AuthorUserId",
                table: "HelpdeskReplies",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
