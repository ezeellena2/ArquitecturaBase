using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHelpdeskConversation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "NewsAtUtc",
                table: "HelpdeskRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TicketStatus",
                table: "HelpdeskRequests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HelpdeskReplies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketKey = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AuthorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CommentId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastAttemptUncertain = table.Column<bool>(type: "boolean", nullable: false),
                    LeaseOwner = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpdeskReplies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HelpdeskReplies_HelpdeskRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "HelpdeskRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HelpdeskSupportComments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    JiraCommentId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Text = table.Column<string>(type: "character varying(32767)", maxLength: 32767, nullable: false),
                    WrittenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpdeskSupportComments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HelpdeskSupportComments_HelpdeskRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "HelpdeskRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HelpdeskSyncs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    QueriedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CheckedUpToUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastQueryFailed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HelpdeskSyncs", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "HelpdeskSyncs",
                columns: new[] { "Id", "CheckedUpToUtc", "LastQueryFailed", "QueriedAtUtc" },
                values: new object[] { new Guid("0193a0c0-0000-7000-8000-000000000001"), null, false, null });

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskReplies_RequestId_CreatedAtUtc",
                table: "HelpdeskReplies",
                columns: new[] { "RequestId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskReplies_State_NextAttemptAtUtc",
                table: "HelpdeskReplies",
                columns: new[] { "State", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskSupportComments_RequestId_JiraCommentId",
                table: "HelpdeskSupportComments",
                columns: new[] { "RequestId", "JiraCommentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HelpdeskReplies");

            migrationBuilder.DropTable(
                name: "HelpdeskSupportComments");

            migrationBuilder.DropTable(
                name: "HelpdeskSyncs");

            migrationBuilder.DropColumn(
                name: "NewsAtUtc",
                table: "HelpdeskRequests");

            migrationBuilder.DropColumn(
                name: "TicketStatus",
                table: "HelpdeskRequests");
        }
    }
}
