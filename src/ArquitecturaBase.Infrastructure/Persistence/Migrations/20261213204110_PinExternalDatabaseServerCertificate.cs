using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PinExternalDatabaseServerCertificate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ServerCertificateNotAfterUtc",
                table: "ExternalDatabaseConnections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServerCertificatePem",
                table: "ExternalDatabaseConnections",
                type: "character varying(32768)",
                maxLength: 32768,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServerCertificateSubject",
                table: "ExternalDatabaseConnections",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServerCertificateThumbprint",
                table: "ExternalDatabaseConnections",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            // AB-353: a connection that trusted any certificate behind the tunnel has none to pin. It goes back to validating
            // the certificate, untested, until someone uploads the one of its SQL Server. ExternalDatabaseServerCertificateMigrationTests.
            migrationBuilder.Sql(RevalidateTlsMode("TrustTunnelServerCertificate"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous version does not know the pinned mode: never let it trust any certificate instead.
            migrationBuilder.Sql(RevalidateTlsMode("PinnedServerCertificate"));

            migrationBuilder.DropColumn(
                name: "ServerCertificateNotAfterUtc",
                table: "ExternalDatabaseConnections");

            migrationBuilder.DropColumn(
                name: "ServerCertificatePem",
                table: "ExternalDatabaseConnections");

            migrationBuilder.DropColumn(
                name: "ServerCertificateSubject",
                table: "ExternalDatabaseConnections");

            migrationBuilder.DropColumn(
                name: "ServerCertificateThumbprint",
                table: "ExternalDatabaseConnections");
        }

        private static string RevalidateTlsMode(string tlsMode) => $"""
            UPDATE "ExternalDatabaseConnections"
            SET "TlsMode" = 'Mandatory', "LastTestStatus" = 'Untested', "LastTestedAtUtc" = NULL, "LastTestLatencyMs" = NULL,
                "LastTestErrorCode" = NULL, "Revision" = "Revision" + 1
            WHERE "TlsMode" = '{tlsMode}';
            """.ReplaceLineEndings("\n");
    }
}
