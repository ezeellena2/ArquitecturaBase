using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportChatAndUsageIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PendingRequestId",
                table: "HelpdeskSyncs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RequestedAtUtc",
                table: "HelpdeskSyncs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SyncRevision",
                table: "HelpdeskSyncs",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppOutgoingMessages_ContactId_WaMessageId",
                table: "WhatsAppOutgoingMessages",
                columns: new[] { "ContactId", "WaMessageId" },
                filter: "\"WaMessageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppContacts_LastInboundAtUtc_Id",
                table: "WhatsAppContacts",
                columns: new[] { "LastInboundAtUtc", "Id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppAssistantRequests_ContactId_DecidedAtUtc_Id",
                table: "WhatsAppAssistantRequests",
                columns: new[] { "ContactId", "DecidedAtUtc", "Id" },
                filter: "\"OutcomeJson\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequests_CreatedAtUtc_Id",
                table: "HelpdeskRequests",
                columns: new[] { "CreatedAtUtc", "Id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_HelpdeskRequests_Origin_CreatedAtUtc",
                table: "HelpdeskRequests",
                columns: new[] { "Origin", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_FormReceivedDocuments_ExtractionRequestedAtUtc_Id",
                table: "FormReceivedDocuments",
                columns: new[] { "ExtractionRequestedAtUtc", "Id" },
                filter: "\"ExtractionRequestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FormReceivedDocuments_SenderUserId_ReceivedAtUtc",
                table: "FormReceivedDocuments",
                columns: new[] { "SenderUserId", "ReceivedAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_FormReceivedDocuments_State_ReceivedAtUtc_Id",
                table: "FormReceivedDocuments",
                columns: new[] { "State", "ReceivedAtUtc", "Id" },
                descending: new[] { false, true, false },
                filter: "\"State\" IN ('Proposed', 'Unclassified')")
                .Annotation("Npgsql:IndexInclude", new[] { "NotSendable", "ReplyExpiresAtUtc", "DefinitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_FormDocumentProposals_DocumentIds",
                table: "FormDocumentProposals",
                column: "DocumentIds")
                .Annotation("Npgsql:IndexMethod", "GIN");

            migrationBuilder.CreateIndex(
                name: "IX_ArcaVouchers_Authorized_Sequence_IssuedOn",
                table: "ArcaVouchers",
                columns: new[] { "Environment", "Cuit", "PointOfSale", "VoucherType", "IssuedOn" },
                descending: new[] { false, false, false, false, true },
                filter: "\"State\" = 'Authorized'");

            migrationBuilder.CreateIndex(
                name: "IX_ArcaVouchers_Pending_Sequence_Created",
                table: "ArcaVouchers",
                columns: new[] { "Environment", "Cuit", "PointOfSale", "VoucherType", "CreatedAtUtc", "Id" },
                filter: "\"State\" IN ('Queued', 'Uncertain')");

            migrationBuilder.CreateIndex(
                name: "IX_AiAssistantTurns_OwnerRetainedContent",
                table: "AiAssistantTurns",
                columns: new[] { "OwnerUserId", "ContentExpiresAtUtc", "Id" },
                filter: "\"ProtectedQuestion\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AiAssistantTurns_PeriodUsage",
                table: "AiAssistantTurns",
                columns: new[] { "SubmittedAtUtc", "Provider", "Model" },
                filter: "\"ProviderSteps\" > 0")
                .Annotation("Npgsql:IndexInclude", new[] { "UsageUnknown", "InputTokens", "OutputTokens", "AudioSeconds" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WhatsAppOutgoingMessages_ContactId_WaMessageId",
                table: "WhatsAppOutgoingMessages");

            migrationBuilder.DropIndex(
                name: "IX_WhatsAppContacts_LastInboundAtUtc_Id",
                table: "WhatsAppContacts");

            migrationBuilder.DropIndex(
                name: "IX_WhatsAppAssistantRequests_ContactId_DecidedAtUtc_Id",
                table: "WhatsAppAssistantRequests");

            migrationBuilder.DropIndex(
                name: "IX_HelpdeskRequests_CreatedAtUtc_Id",
                table: "HelpdeskRequests");

            migrationBuilder.DropIndex(
                name: "IX_HelpdeskRequests_Origin_CreatedAtUtc",
                table: "HelpdeskRequests");

            migrationBuilder.DropIndex(
                name: "IX_FormReceivedDocuments_ExtractionRequestedAtUtc_Id",
                table: "FormReceivedDocuments");

            migrationBuilder.DropIndex(
                name: "IX_FormReceivedDocuments_SenderUserId_ReceivedAtUtc",
                table: "FormReceivedDocuments");

            migrationBuilder.DropIndex(
                name: "IX_FormReceivedDocuments_State_ReceivedAtUtc_Id",
                table: "FormReceivedDocuments");

            migrationBuilder.DropIndex(
                name: "IX_FormDocumentProposals_DocumentIds",
                table: "FormDocumentProposals");

            migrationBuilder.DropIndex(
                name: "IX_ArcaVouchers_Authorized_Sequence_IssuedOn",
                table: "ArcaVouchers");

            migrationBuilder.DropIndex(
                name: "IX_ArcaVouchers_Pending_Sequence_Created",
                table: "ArcaVouchers");

            migrationBuilder.DropIndex(
                name: "IX_AiAssistantTurns_OwnerRetainedContent",
                table: "AiAssistantTurns");

            migrationBuilder.DropIndex(
                name: "IX_AiAssistantTurns_PeriodUsage",
                table: "AiAssistantTurns");

            migrationBuilder.DropColumn(
                name: "PendingRequestId",
                table: "HelpdeskSyncs");

            migrationBuilder.DropColumn(
                name: "RequestedAtUtc",
                table: "HelpdeskSyncs");

            migrationBuilder.DropColumn(
                name: "SyncRevision",
                table: "HelpdeskSyncs");
        }
    }
}
