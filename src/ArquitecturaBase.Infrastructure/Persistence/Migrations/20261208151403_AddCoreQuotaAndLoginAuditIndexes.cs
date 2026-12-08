using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCoreQuotaAndLoginAuditIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_Channel_SentAtUtc",
                table: "UserInvitations",
                columns: new[] { "Channel", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_SentAtUtc",
                table: "UserInvitations",
                column: "SentAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_UserInvitations_SentBy_Channel_SentAtUtc",
                table: "UserInvitations",
                columns: new[] { "SentBy", "Channel", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LoginAudits_UserId_OccurredAtUtc_Succeeded",
                table: "LoginAudits",
                columns: new[] { "UserId", "OccurredAtUtc" },
                descending: new[] { false, true },
                filter: "\"Succeeded\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserInvitations_Channel_SentAtUtc",
                table: "UserInvitations");

            migrationBuilder.DropIndex(
                name: "IX_UserInvitations_SentAtUtc",
                table: "UserInvitations");

            migrationBuilder.DropIndex(
                name: "IX_UserInvitations_SentBy_Channel_SentAtUtc",
                table: "UserInvitations");

            migrationBuilder.DropIndex(
                name: "IX_LoginAudits_UserId_OccurredAtUtc_Succeeded",
                table: "LoginAudits");
        }
    }
}
