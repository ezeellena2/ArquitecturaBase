using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskSimilarAndFollowers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "HelpdeskRequests",
                type: "character varying(4121)",
                maxLength: 4121,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AppVersion",
                table: "HelpdeskReplies",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthorEmail",
                table: "HelpdeskReplies",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AuthorUserId",
                table: "HelpdeskReplies",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "HelpdeskReplies",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Reply");

            migrationBuilder.AddColumn<string>(
                name: "LastTraceId",
                table: "HelpdeskReplies",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScreenName",
                table: "HelpdeskReplies",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScreenPath",
                table: "HelpdeskReplies",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HelpdeskRequestFollowers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    NewsAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpdeskRequestFollowers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HelpdeskRequestFollowers_HelpdeskRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "HelpdeskRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Rellena el texto normalizado de búsqueda en los pedidos previos y el autor en las respuestas previas.
            migrationBuilder.Sql(
                "UPDATE \"HelpdeskRequests\" SET \"SearchText\" = left(btrim(regexp_replace(lower(translate(\"Title\" || ' ' || \"Description\", 'áéíóúüñÁÉÍÓÚÜÑ', 'aeiouunAEIOUUN')), '\\s+', ' ', 'g')), 4121);");
            migrationBuilder.Sql(
                "UPDATE \"HelpdeskReplies\" AS r SET \"AuthorUserId\" = q.\"RequesterUserId\" FROM \"HelpdeskRequests\" AS q WHERE q.\"Id\" = r.\"RequestId\" AND r.\"AuthorUserId\" = '00000000-0000-0000-0000-000000000000';");

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequests_SearchText",
                table: "HelpdeskRequests",
                column: "SearchText")
                .Annotation("Npgsql:IndexMethod", "GIN")
                .Annotation("Npgsql:TsVectorConfig", "simple");

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequestFollowers_RequestId_UserId",
                table: "HelpdeskRequestFollowers",
                columns: new[] { "RequestId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequestFollowers_UserId_RequestId",
                table: "HelpdeskRequestFollowers",
                columns: new[] { "UserId", "RequestId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HelpdeskRequestFollowers");

            migrationBuilder.DropIndex(
                name: "IX_HelpdeskRequests_SearchText",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "AppVersion",
                table: "HelpdeskReplies");

            migrationBuilder.DropColumn(
                name: "AuthorEmail",
                table: "HelpdeskReplies");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "HelpdeskReplies");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "HelpdeskReplies");

            migrationBuilder.DropColumn(
                name: "LastTraceId",
                table: "HelpdeskReplies");

            migrationBuilder.DropColumn(
                name: "ScreenName",
                table: "HelpdeskReplies");

            migrationBuilder.DropColumn(
                name: "ScreenPath",
                table: "HelpdeskReplies");
        }
    }
}
