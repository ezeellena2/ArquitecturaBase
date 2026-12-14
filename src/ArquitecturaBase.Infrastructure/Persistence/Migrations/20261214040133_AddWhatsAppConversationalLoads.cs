using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWhatsAppConversationalLoads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WhatsAppConversationalLoads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ContactId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LinkRevision = table.Column<long>(type: "bigint", nullable: false),
                    Culture = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReceiptIssuedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ValuesJson = table.Column<byte[]>(type: "bytea", nullable: true),
                    FilesJson = table.Column<byte[]>(type: "bytea", nullable: true),
                    LifetimeHours = table.Column<int>(type: "integer", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConfirmingTapId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmingTapWaMessageId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    RecordId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecordNumber = table.Column<long>(type: "bigint", nullable: true),
                    ReasonCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ReasonFieldId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReasonRow = table.Column<int>(type: "integer", nullable: true),
                    CancelledByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    FinishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppConversationalLoads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WhatsAppConversationalLoads_WhatsAppContacts_ContactId",
                        column: x => x.ContactId,
                        principalTable: "WhatsAppContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppConversationalLoads_Active",
                table: "WhatsAppConversationalLoads",
                column: "ContactId",
                unique: true,
                filter: "\"State\" IN ('InProgress', 'Paused', 'Confirming')");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppConversationalLoads_ContactId",
                table: "WhatsAppConversationalLoads",
                column: "ContactId");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppConversationalLoads_ExpiresAtUtc_Id",
                table: "WhatsAppConversationalLoads",
                columns: new[] { "ExpiresAtUtc", "Id" },
                filter: "\"State\" IN ('InProgress', 'Paused')");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppConversationalLoads_ReceiptId",
                table: "WhatsAppConversationalLoads",
                column: "ReceiptId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WhatsAppConversationalLoads");
        }
    }
}
