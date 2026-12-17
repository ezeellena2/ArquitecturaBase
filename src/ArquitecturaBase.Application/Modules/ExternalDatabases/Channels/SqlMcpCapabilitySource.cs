using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;

internal sealed class SqlMcpCapabilitySource(IOptionsMonitor<SqlMcpCatalog> options, IExternalDatabaseReader reader,
    ISqlMcpCounter counter, IPermissionReader permissions, IPermissionCatalog catalog, TimeProvider clock) : IAssistantCapabilitySource
{
    private const string Permission = ExternalDatabasesPermissions.Count;
    private const string Alias = "sql_count";
    private static readonly AssistantCapabilityReference reference = new("external.count", 1);
    private const string Input = """{"type":"object","properties":{},"required":[],"additionalProperties":false}""";
    private const string Output = """{"type":"object","properties":{"trust":{"type":"string"},"evidenceId":{"type":"string"},"text":{"type":"string"}},"required":["trust","evidenceId","text"],"additionalProperties":false}""";
    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web) { MaxDepth = 4, AllowDuplicateProperties = false };

    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
    [
        new(reference.Id, reference.Version, AssistantCapabilityKind.Read, "Approved count", Input, Output,
            new([], []), new(512, 4096, 1, 25))
        {
            OfferedInHome = true,
            HomeOfferEnabled = options.CurrentValue.Enabled,
            ExternalToolFamily = true,
            ReadsSensitiveInternalData = false,
        }
    ];

    public async Task<IReadOnlyList<AssistantExternalToolOffer>> ListExternalToolsAsync(AssistantCapabilityReference capability,
        AssistantChannelContext context, CancellationToken cancellationToken)
    {
        var source = options.CurrentValue;
        if (capability != reference || context is not { ChannelId: "home", SubjectUserId: null } ||
            !source.Enabled || !source.IsValid()) return [];
        var row = await reader.FindAsync(source.ConnectionId, cancellationToken);
        if (!Readable(row)) return [];
        return [new(reference, Alias, source.Description, source.InputSchema, Permission, Selection(source, row!.Revision))
            { RequiresExclusiveCall = true }];
    }

    private bool Readable(ExternalDatabaseConnectionResponse? row) =>
        row is { IsEnabled: true, LastTestStatus: ExternalDatabaseTestStatus.Succeeded, LastTestedAtUtc: { } tested,
            TlsMode: ExternalDatabaseTlsMode.PinnedServerCertificate, ServerCertificate: not null } &&
        clock.GetUtcNow().UtcDateTime < tested + ExternalDatabaseConnection.ReadOnlyVerificationLifetime;

    private static string Selection(SqlMcpCatalog source, long revision) =>
        string.Create(CultureInfo.InvariantCulture, $"count-v1:{source.Stamp}:{revision}");

    public async Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        var source = options.CurrentValue;
        if (!source.Enabled || request.Context is not { ChannelId: "home", SubjectUserId: null } ||
            request.Capability != reference || request.ExternalTool is not { Name: Alias, RequiredPermission: Permission,
                RequiresExclusiveCall: true } offer || offer.Capability != reference || offer.InputSchemaJson != source.InputSchema ||
            source.Parse(request.ArgumentsJson) is not { } count) return ExternalDatabaseErrors.Unavailable;

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25), clock);
        using var timed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var ct = timed.Token;
        async Task<bool> AllowedAsync(long revision)
        {
            var current = options.CurrentValue;
            if (!current.Enabled || current.Stamp != source.Stamp || Selection(current, revision) != offer.Selection) return false;
            var row = await reader.FindAsync(current.ConnectionId, ct);
            return Readable(row) && row!.Revision == revision &&
                catalog.Effective(await permissions.ListPermissionsForUserAsync(request.Context.ActorUserId, ct)).Contains(Permission);
        }
        try
        {
            var snapshot = await reader.FindTestRowAsync(source.ConnectionId, ct);
            if (snapshot is null || !await AllowedAsync(snapshot.Revision)) return ExternalDatabaseErrors.Unavailable;
            var total = await counter.CountAsync(snapshot, source, count, ct);
            if (total is not >= 0 || !await AllowedAsync(snapshot.Revision)) return ExternalDatabaseErrors.Unavailable;
            var filter = count.Field is null ? ExternalDatabasesText.Get("CountAll")
                : $"{count.Field} = {count.Value!.Value.ToString(CultureInfo.InvariantCulture)}";
            var text = DisplayNumbers.Format(CultureInfo.CurrentUICulture.Name, ExternalDatabasesText.Get("CountResult"),
                source.Label, filter, total.Value);
            var evidence = new SystemQueryEvidence(Guid.CreateVersion7(), reference.Id, reference.Version,
                clock.GetUtcNow().UtcDateTime, snapshot.Revision, null, [Permission],
                [new(null, [new(source.Label, text)])], IsComplete: false);
            return new AssistantCapabilityResponse("complete", new CountPayload("external-untrusted", evidence.Id, text), [evidence], 1);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return ExternalDatabaseErrors.Unavailable;
        }
    }

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson)
    {
        try
        {
            if (capability == reference && JsonSerializer.Deserialize<CountPayload>(outputJson, json) is
                { Trust: "external-untrusted", Text.Length: > 0 and <= 512 } result && result.EvidenceId != Guid.Empty) return result;
        }
        catch (JsonException) { }
        return ExternalDatabaseErrors.Unavailable;
    }

    private sealed record CountPayload(string Trust, Guid EvidenceId, string Text) : AssistantCapabilityPayload;
}
