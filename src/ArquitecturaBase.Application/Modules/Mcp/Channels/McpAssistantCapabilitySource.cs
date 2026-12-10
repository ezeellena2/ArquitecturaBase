using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Mcp.Channels;

internal sealed class McpAssistantCapabilitySource(IMcpReader reader, IMcpClient client, IMcpToolReviewService review,
    IPermissionReader permissions, IPermissionCatalog catalog, IOptions<McpSettings> settings, TimeProvider clock) : IAssistantCapabilitySource
{
    private static readonly AssistantCapabilityReference reference = new("mcp.tool", 1);
    private const string TrustMarker = "external-untrusted";
    private const int MaximumText = 1500;
    private const string Input = """{"type":"object","properties":{},"required":[],"additionalProperties":false}""";
    private const string Output = """{"type":"object","properties":{"trust":{"type":"string"},"evidenceId":{"type":"string"},"text":{"type":"string"}},"required":["trust","evidenceId","text"],"additionalProperties":false}""";
    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web) { MaxDepth = 6 };

    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
    [
        new(reference.Id, reference.Version, AssistantCapabilityKind.Read, "Approved external read", Input, Output,
            new([], []), new(12_000, 12_000, 1, 15))
        {
            OfferedInHome = true,
            ExternalToolFamily = true,
            ReadsSensitiveInternalData = false,
        },
    ];

    public async Task<IReadOnlyList<AssistantExternalToolOffer>> ListExternalToolsAsync(AssistantCapabilityReference capability,
        AssistantChannelContext context, CancellationToken cancellationToken)
    {
        if (capability != reference || !AtHome(context))
        {
            return [];
        }

        var limit = settings.Value.MaxEnabledTools;
        if (await reader.CountEnabledToolsAsync(cancellationToken) > limit)
        {
            return [];
        }

        var rows = await reader.ListEnabledToolsAsync(limit, cancellationToken);
        return [.. rows.Where(row => row is { RequiredPermissionCode: not null, AdminDescription: not null, ApprovedSchemaJson: not null, ApprovedSchemaSha256: not null })
            .Select(row => new AssistantExternalToolOffer(reference, Alias(row.Id), row.AdminDescription!,
                row.ApprovedSchemaJson!, row.RequiredPermissionCode!, Selection(row)))];
    }

    public async Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        if (!AtHome(request.Context) || request.Capability != reference || request.ExternalTool is not { } offer ||
            request.ExecutionState is not { } state || !TryToolId(offer.Name, out var toolId))
        {
            return McpErrors.ToolForbidden;
        }

        var observed = await reader.FindInvocationAsync(toolId, cancellationToken);
        if (observed is not { State: McpToolState.Enabled, Connection.IsEnabled: true, RequiredPermissionCode: { } permission } ||
            offer.RequiredPermission != permission || offer.Selection != Selection(observed) ||
            !await HasCurrentPermissionAsync(request.Context.ActorUserId, permission, cancellationToken))
        {
            return McpErrors.ToolForbidden;
        }

        if (await reader.CountEnabledToolsAsync(cancellationToken) > settings.Value.MaxEnabledTools)
        {
            return McpErrors.ToolLimitReached;
        }

        if (observed.ApprovedSchemaJson is null || McpToolSchema.Parse(observed.ApprovedSchemaJson) is not { } approved ||
            approved.Sha256 != observed.ApprovedSchemaSha256 || approved.NormalizeArguments(request.ArgumentsJson) is not { } arguments)
        {
            return McpErrors.InvalidArguments;
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(settings.Value.TimeoutSeconds), clock);
        using var timed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            var key = $"mcp.tool@1:{observed.Connection.Id:N}";
            var snapshot = state.Find<SessionSnapshot>(key);
            if (snapshot is null)
            {
                // Remember the failed attempt too. The model cannot turn an unavailable service into a polling loop.
                snapshot = SessionSnapshot.Failed(McpErrors.Unavailable);
                state.Set(key, snapshot);
                var opened = await client.OpenAsync(observed.Connection, timed.Token);
                if (opened.IsFailure)
                {
                    state.Set(key, SessionSnapshot.Failed(opened.Error));
                    return opened.Error;
                }

                var discovered = await opened.Value.ListToolsAsync(timed.Token);
                if (discovered.IsFailure)
                {
                    state.Set(key, SessionSnapshot.Failed(discovered.Error));
                    return discovered.Error;
                }

                snapshot = new SessionSnapshot(observed.Connection, opened.Value, discovered.Value, null);
                state.Set(key, snapshot);
            }

            if (snapshot.Error is { } failed)
            {
                return failed;
            }

            if (snapshot.Connection?.Revision != observed.Connection.Revision)
            {
                return McpErrors.ToolConflict;
            }

            var discoveredTool = snapshot.Tools.SingleOrDefault(tool => tool.Name == observed.Name);
            if (discoveredTool is not { Compatibility: McpCompatibility.Compatible } || discoveredTool.Schema?.Sha256 != approved.Sha256)
            {
                await review.RequireReviewAsync(observed, discoveredTool, cancellationToken);
                return McpErrors.ToolConflict;
            }

            var current = await reader.FindInvocationAsync(toolId, timed.Token);
            if (current is not { State: McpToolState.Enabled, Connection.IsEnabled: true } || Selection(current) != offer.Selection ||
                !await HasCurrentPermissionAsync(request.Context.ActorUserId, permission, timed.Token))
            {
                return McpErrors.ToolForbidden;
            }

            var output = await snapshot.Session!.ReadToolAsync(current.Name, arguments, timed.Token);
            if (output.IsFailure)
            {
                return output.Error;
            }

            var text = BoundedText(output.Value);
            var evidence = new SystemQueryEvidence(Guid.CreateVersion7(), reference.Id, reference.Version,
                clock.GetUtcNow().UtcDateTime, current.Revision, null, [permission],
                [new(null, [new(McpTexts.Get("ExternalEvidence"), text)])], IsComplete: false);
            return new AssistantCapabilityResponse("complete", new McpExternalPayload(TrustMarker, evidence.Id, text), [evidence], 1);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return McpErrors.Timeout;
        }
    }

    private async Task<bool> HasCurrentPermissionAsync(Guid actor, string permission, CancellationToken cancellationToken) =>
        catalog.Effective(await permissions.ListPermissionsForUserAsync(actor, cancellationToken)).Contains(permission);

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson)
    {
        if (capability != reference)
        {
            return McpErrors.InvalidArguments;
        }

        try
        {
            using var document = JsonDocument.Parse(outputJson, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 3 ||
                !root.TryGetProperty("trust", out _) || !root.TryGetProperty("evidenceId", out _) || !root.TryGetProperty("text", out _))
            {
                return McpErrors.InvalidArguments;
            }

            var payload = root.Deserialize<McpExternalPayload>(json);
            return payload is { Trust: TrustMarker, Text.Length: <= MaximumText } && payload.EvidenceId != Guid.Empty
                ? payload : McpErrors.InvalidArguments;
        }
        catch (JsonException) { return McpErrors.InvalidArguments; }
    }

    private static bool AtHome(AssistantChannelContext context) => context.ChannelId == "home" && context.SubjectUserId is null;

    private static string Alias(Guid id) => $"mcp_{id:N}";

    private static bool TryToolId(string alias, out Guid id)
    {
        id = Guid.Empty;
        return alias.StartsWith("mcp_", StringComparison.Ordinal) && Guid.TryParseExact(alias.AsSpan(4), "N", out id);
    }

    private static string Selection(McpToolInvocationRow tool) =>
        string.Create(CultureInfo.InvariantCulture, $"{tool.Id:N}:{tool.Revision}:{tool.Connection.Revision}:{tool.ApprovedSchemaSha256}");

    private static string BoundedText(string text)
    {
        if (text.Length <= MaximumText)
        {
            return text;
        }

        var length = char.IsHighSurrogate(text[MaximumText - 1]) ? MaximumText - 1 : MaximumText;
        return text[..length];
    }

    private sealed record SessionSnapshot(McpRemoteConnectionRow? Connection, IMcpSession? Session,
        IReadOnlyList<McpDiscoveredTool> Tools, Error? Error)
    {
        internal static SessionSnapshot Failed(Error error) => new(null, null, [], error);

        public override string ToString() => "SessionSnapshot { [REDACTED] }";
    }

    private sealed record McpExternalPayload(string Trust, Guid EvidenceId, string Text) : AssistantCapabilityPayload;
}
