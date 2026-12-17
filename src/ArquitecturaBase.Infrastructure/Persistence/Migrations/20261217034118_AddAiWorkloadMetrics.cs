using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiWorkloadMetrics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AiAssistantTurns_PeriodUsage",
                table: "AiAssistantTurns");

            migrationBuilder.AddColumn<long>(
                name: "CacheWriteTokens",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CachedInputTokens",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ConsultationRequests",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "KnownInputTokens",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "KnownOutputTokens",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "KnownTokenProviderCalls",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "KnownTokenRequests",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ProviderCalls",
                table: "AiUsageMonths",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CacheWriteTokens",
                table: "AiAssistantTurns",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CachedInputTokens",
                table: "AiAssistantTurns",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsTechnical",
                table: "AiAssistantTurns",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiAssistantTurns_PeriodUsage",
                table: "AiAssistantTurns",
                columns: new[] { "SubmittedAtUtc", "Provider", "Model" },
                filter: "\"ProviderSteps\" > 0")
                .Annotation("Npgsql:IndexInclude", new[] { "ProviderSteps", "UsageUnknown", "InputTokens", "OutputTokens", "CachedInputTokens", "CacheWriteTokens", "AudioSeconds", "IsTechnical" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AiAssistantTurns_PeriodUsage",
                table: "AiAssistantTurns");

            migrationBuilder.DropColumn(
                name: "CacheWriteTokens",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "CachedInputTokens",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "ConsultationRequests",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "KnownInputTokens",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "KnownOutputTokens",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "KnownTokenProviderCalls",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "KnownTokenRequests",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "ProviderCalls",
                table: "AiUsageMonths");

            migrationBuilder.DropColumn(
                name: "CacheWriteTokens",
                table: "AiAssistantTurns");

            migrationBuilder.DropColumn(
                name: "CachedInputTokens",
                table: "AiAssistantTurns");

            migrationBuilder.DropColumn(
                name: "IsTechnical",
                table: "AiAssistantTurns");

            migrationBuilder.CreateIndex(
                name: "IX_AiAssistantTurns_PeriodUsage",
                table: "AiAssistantTurns",
                columns: new[] { "SubmittedAtUtc", "Provider", "Model" },
                filter: "\"ProviderSteps\" > 0")
                .Annotation("Npgsql:IndexInclude", new[] { "UsageUnknown", "InputTokens", "OutputTokens", "AudioSeconds" });
        }
    }
}
