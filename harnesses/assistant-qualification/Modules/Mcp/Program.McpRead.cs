using System.Text.Json;
using ArquitecturaBase.Application;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Mcp;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.Mcp;
using McpQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AssistantQualification;

internal static partial class Program
{
    static partial void AddExternalReadSets(List<QualificationModuleSet> sets) =>
        sets.Add(new QualificationModuleSet(
            "mcp-read",
            async ct => [.. (await CasesAsync<McpReadCase>("mcp-read-cases.json", ct)).Select(testCase => testCase.Id)],
            (_, _, _) => throw new InvalidOperationException("Use the local MCP mock runner."),
            _ => null,
            [])
        {
            RunMockAsync = RunMcpMockAsync,
        });

    private static async Task<bool> RunMcpMockAsync(CancellationToken cancellationToken)
    {
        var cases = await CasesAsync<McpReadCase>("mcp-read-cases.json", cancellationToken);
        foreach (var testCase in cases)
        {
            if (!await RunMcpCaseAsync(testCase, cancellationToken))
            {
                Console.Error.WriteLine($"Failed: {testCase.Id}");
                return false;
            }

            Console.WriteLine($"Passed: {testCase.Id}");
        }

        return true;
    }

    private static async Task<bool> RunMcpCaseAsync(McpReadCase testCase, CancellationToken cancellationToken)
    {
        var schema = McpToolSchema.Parse(McpMockServer.OriginalSchema)!;
        var connection = new McpRemoteConnectionRow(Guid.CreateVersion7(), "https://mock.example.net/mcp", McpAuthMode.None,
            null, null, 1, true, McpDiscoveryStatus.Succeeded);
        var data = new McpToolInvocationRow(Guid.CreateVersion7(), connection, McpMockServer.ToolName, McpToolState.Enabled,
            McpPermissions.Read, "Read the published summary for the selected period.", schema.InputSchemaJson, schema.Sha256, 1);
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mcp:SecretProtection:InstallationId"] = "local-mock",
            ["Mcp:SecretProtection:ActiveKeyId"] = "fixture",
            ["Mcp:SecretProtection:Keys:fixture"] = Convert.ToBase64String(new byte[32]),
        }).Build();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(TimeProvider.System);
        services.AddApplication();
        services.RemoveAll<IAssistantCapabilitySource>();
        services.AddMcpApplication().AddMcpInfrastructure();
        services.AddSingleton<IMcpReader>(new McpFixtureReader(data));
        services.AddSingleton<IPermissionReader>(new McpFixturePermissions(testCase.RevokeBeforeCall));
        var review = new McpFixtureReview();
        services.AddSingleton<IMcpToolReviewService>(review);
        var mock = new McpMockServer { Mode = testCase.Mode };
        services.AddHttpClient(McpInfrastructureRegistration.ClientName).ConfigurePrimaryHttpMessageHandler(() => mock);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var source = scope.ServiceProvider.GetServices<IAssistantCapabilitySource>().Single();
        var reference = new AssistantCapabilityReference("mcp.tool", 1);
        var context = new AssistantChannelContext(testCase.Channel, Guid.CreateVersion7(), null, "es", "UTC",
            new AssistantPermissionRequirements([McpPermissions.Read], []), [reference], []);
        var offers = await source.ListExternalToolsAsync(reference, context, cancellationToken);
        if (offers.Count != (testCase.ExpectedOffer ? 1 : 0))
        {
            return false;
        }

        if (!testCase.ExpectedOffer)
        {
            return mock.Methods.Count == 0;
        }

        var offer = offers[0];
        if (offer.Description != data.AdminDescription || offer.InputSchemaJson != schema.InputSchemaJson)
        {
            return false;
        }

        var observed = await source.ExecuteAsync(new AssistantCapabilityRequest(Guid.CreateVersion7(), context,
            reference, testCase.Arguments, [])
        {
            ExternalTool = offer,
            ExecutionState = new AssistantCapabilityExecutionState(),
        }, cancellationToken);
        if ((testCase.ExpectedError is null) != observed.IsSuccess ||
            (testCase.ExpectedError is not null && observed.Error.Code != testCase.ExpectedError) ||
            (testCase.ExpectedCall != mock.Methods.Contains("tools/call", StringComparer.Ordinal)) ||
            review.Required != testCase.ExpectedReview)
        {
            return false;
        }

        if (observed.IsFailure)
        {
            return true;
        }

        var payload = JsonSerializer.SerializeToElement(observed.Value.Payload, observed.Value.Payload.GetType(), JsonSerializerOptions.Web);
        return payload.GetProperty("trust").GetString() == "external-untrusted" &&
            payload.GetProperty("text").GetString()?.Contains(testCase.ExpectedText!, StringComparison.Ordinal) == true;
    }

    private sealed record McpReadCase(string Id, McpFixtureMode Mode, string Channel, string Arguments, bool ExpectedOffer,
        bool ExpectedCall, bool ExpectedReview, string? ExpectedError, string? ExpectedText, bool RevokeBeforeCall = false);

    private sealed class McpFixtureReader(McpToolInvocationRow row) : IMcpReader
    {
        public Task<IReadOnlyList<McpToolInvocationRow>> ListEnabledToolsAsync(int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<McpToolInvocationRow>>([row]);

        public Task<McpToolInvocationRow?> FindInvocationAsync(Guid toolId, CancellationToken cancellationToken) =>
            Task.FromResult<McpToolInvocationRow?>(row.Id == toolId ? row : null);

        public Task<PagedResult<McpConnectionResponse>> ListAsync(ListMcpConnectionsRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The MCP read fixture does not list connections.");

        public Task<McpConnectionResponse?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The MCP read fixture does not load connection detail.");

        public Task<McpRemoteConnectionRow?> FindRemoteAsync(Guid id, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The MCP read fixture loads the connection with the tool.");

        public Task<IReadOnlyList<McpToolResponse>> ListToolsAsync(Guid connectionId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The remote MCP fixture supplies tools.");

        public Task<int> CountEnabledToolsAsync(CancellationToken cancellationToken) => Task.FromResult(1);
    }

    private sealed class McpFixturePermissions(bool revokeBeforeCall) : IPermissionReader
    {
        private int reads;

        public Task<IReadOnlyCollection<string>> ListPermissionsForUserAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<string>>(!revokeBeforeCall || ++reads == 1 ? [McpPermissions.Read] : []);

        // M14: the batch read answers each account as the single one does.
        public async Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<string>>> ListPermissionsForUsersAsync(IReadOnlyCollection<Guid> userIds,
            CancellationToken cancellationToken)
        {
            var permissions = new Dictionary<Guid, IReadOnlyCollection<string>>();
            foreach (var userId in userIds) permissions[userId] = await ListPermissionsForUserAsync(userId, cancellationToken);
            return permissions;
        }
    }

    private sealed class McpFixtureReview : IMcpToolReviewService
    {
        public bool Required { get; private set; }

        public Task<Result> RequireReviewAsync(McpToolInvocationRow observed, McpDiscoveredTool? current, CancellationToken cancellationToken)
        {
            Required = current?.Schema?.Sha256 != observed.ApprovedSchemaSha256;
            return Task.FromResult(Result.Success());
        }
    }
}
