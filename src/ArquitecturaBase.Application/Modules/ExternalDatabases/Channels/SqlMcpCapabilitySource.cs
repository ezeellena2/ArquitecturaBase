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
    ISqlMcpCounter counter, ISqlMcpReader database, IPermissionReader permissions, IPermissionCatalog catalog, TimeProvider clock) : IAssistantPersonalReadSource
{
    private const string Permission = ExternalDatabasesPermissions.Count;
    private const string QueryPermission = ExternalDatabasesPermissions.Query;
    private static readonly AssistantCapabilityReference exploration = new("external.query", 1);
    private const string Alias = "sql_count";
    private static readonly AssistantCapabilityReference reference = new("external.count", 1);
    private static readonly AssistantCapabilityReference personal = AssistantReadProposal.Reference;
    private const string ProposalInput = """{"type":"object","properties":{"tool":{"type":"string","enum":["read_records","aggregate_records"]},"arguments":{"type":"string","description":"JSON object as a string. entity, optional OData filter. For aggregate_records add function (count/sum/min/max/avg), field (* for count), optional groupby array. For read_records use select (comma-separated fields). For distinct counts use field and distinct:true without groupby. For groups use groupby array and orderby as asc or desc. Use first 1-10 for rows or groups only."}},"required":["tool","arguments"],"additionalProperties":false}""";
    private const string ProposalOutput = """{"type":"object","properties":{"selection":{"type":"string"},"tool":{"type":"string"},"arguments":{"type":"string"}},"required":["selection","tool","arguments"],"additionalProperties":false}""";
    private const string Input = """{"type":"object","properties":{},"required":[],"additionalProperties":false}""";
    private const string Output = """{"type":"object","properties":{"trust":{"type":"string"},"evidenceId":{"type":"string"},"text":{"type":"string"}},"required":["trust","evidenceId","text"],"additionalProperties":false}""";
    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web) { MaxDepth = 4, AllowDuplicateProperties = false };

    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
    [
        new(reference.Id, reference.Version, AssistantCapabilityKind.Read, "Approved count", Input, Output,
            new([], []), new(512, 4096, 1, 25))
        {
            OfferedInHome = true,
            HomeOfferEnabled = options.CurrentValue is { Enabled: true, Entities.Count: 0 },
            ExternalToolFamily = true,
            ReadsSensitiveInternalData = false,
        },
        new(exploration.Id, exploration.Version, AssistantCapabilityKind.Read, "Published database", Input, Output,
            new([], []), new(2048, 16384, 64, 25))
        {
            OfferedInHome = true,
            HomeOfferEnabled = options.CurrentValue is { Enabled: true, Entities.Count: > 0 },
            ExternalToolFamily = true,
            ReadsSensitiveInternalData = false,
        },
        new(personal.Id, personal.Version, AssistantCapabilityKind.Proposal,
            "Use this tool to read live published data for the authorized employee, one call at a time. " +
            "Use filter and select without a dollar prefix. For aggregate_records, orderby is only asc or desc. " +
            "Read again if needed and finish with assistant_answer citing the evidence. " +
            options.CurrentValue.Description + " Published tables and fields: " + options.CurrentValue.Summary,
            ProposalInput, ProposalOutput, new([QueryPermission], [QueryPermission]), new(4096, 16384, 10, 25))
            { Attachment = AssistantCapabilityAttachment.NoDocument }
    ];

    public bool PersonalReadsEnabled => options.CurrentValue is { Enabled: true, Entities.Count: > 0, PersonalReadsEnabled: true } source && source.IsValid();

    private bool PersonalContext(AssistantChannelContext context) => PersonalReadsEnabled &&
        context is { InteractionMode: AssistantInteractionMode.Assistant, ChannelConversationId: null } &&
        context.ActorUserId != Guid.Empty && context.ActorUserId == context.SubjectUserId && context.AllowedCapabilities.Contains(personal);

    private static SqlMcpQuery? PersonalQuery(SqlMcpCatalog source, string? tool, string? arguments) =>
        tool is "aggregate_records" or "read_records" && arguments is not null ? source.Query(tool, arguments) : null;

    private async Task<Result<AssistantCapabilityResponse>> ProposeAsync(AssistantCapabilityRequest request, CancellationToken ct)
    {
        var source = options.CurrentValue;
        if (!PersonalContext(request.Context) || request.Attachment is not null || request.Document is not null ||
            request.ExternalTool is not null || request.ArgumentsJson.Length > 4096) return ExternalDatabaseErrors.Unavailable;
        SqlMcpQuery? query;
        try
        {
            using var doc = JsonDocument.Parse(request.ArgumentsJson, new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 2 ||
                !root.TryGetProperty("tool", out var tool) || tool.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("arguments", out var args) || args.ValueKind != JsonValueKind.String)
                return ExternalDatabaseErrors.Unavailable;
            query = PersonalQuery(source, tool.GetString(), args.GetString());
        }
        catch (JsonException) { return ExternalDatabaseErrors.Unavailable; }
        if (query is null || !await HasPermissionAsync(request.Context.ActorUserId, ct, QueryPermission)) return ExternalDatabaseErrors.Unavailable;
        var row = await reader.FindAsync(source.ConnectionId, ct);
        if (!Readable(row)) return ExternalDatabaseErrors.ReadOnlyNotVerified;
        var selection = Selection(source, row!.Revision);
        // A follow-up within this turn may use a previous result only with the same approved projection.
        if (request.ExecutionState?.Find<string>(personal.Id) is { } prior && prior != selection)
            return ExternalDatabaseErrors.Unavailable;
        request.ExecutionState?.Set(personal.Id, selection);
        var result = await ReadAsync(request.Context, source, null, selection, ct, query);
        if (result.IsFailure) return result.Error;
        var response = result.Value;
        return response with
        {
            Payload = new AssistantReadProposal(selection, query.Tool, query.Arguments),
            Evidences = [.. response.Evidences.Select(e => e with { SourceId = personal.Id, SourceVersion = personal.Version })]
        };
    }

    public async Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken)
    {
        var source = options.CurrentValue;
        if (!PersonalContext(context) || PersonalQuery(source, proposal.Tool, proposal.Arguments) is null) return false;
        var row = await reader.FindAsync(source.ConnectionId, cancellationToken);
        return Readable(row) && Selection(source, row!.Revision) == proposal.Selection &&
            await HasPermissionAsync(context.ActorUserId, cancellationToken, QueryPermission);
    }

    private async Task<bool> HasPermissionAsync(Guid userId, CancellationToken ct, string permission = Permission) =>
        catalog.Effective(await permissions.ListPermissionsForUserAsync(userId, ct)).Contains(permission);

    public async Task<IReadOnlyList<AssistantExternalToolOffer>> ListExternalToolsAsync(AssistantCapabilityReference capability,
        AssistantChannelContext context, CancellationToken cancellationToken)
    {
        var source = options.CurrentValue;
        if (capability != (source.Entities.Count > 0 ? exploration : reference) || context is not { ChannelId: "home", SubjectUserId: null } ||
            !source.Enabled || !source.IsValid()) return [];
        var row = await reader.FindAsync(source.ConnectionId, cancellationToken);
        if (!Readable(row)) return [];
        if (capability == exploration)
        {
            AssistantExternalToolOffer Tool(string name, string action) =>
                new(exploration, name, $"{source.Description} {action} Published fields: {source.Summary}. Issue one call at a time.", source.ToolSchema(name),
                    QueryPermission, Selection(source, row!.Revision)) { RequiresExclusiveCall = true, AllowsSameSourceReads = true };
            return [
                Tool("describe_entities", "List the approved tables and fields when needed. This returns metadata only."),
                Tool("aggregate_records", "Compute counts, sums, averages or groups on published records."),
                Tool("read_records", "Read a page of published rows or look up a code to use in a subsequent query.")
            ];
        }
        return [new(reference, Alias, source.Description, source.InputSchema, Permission, Selection(source, row!.Revision))
            { RequiresExclusiveCall = true }];
    }

    private bool Readable(ExternalDatabaseConnectionResponse? row) =>
        row is { IsEnabled: true, LastTestStatus: ExternalDatabaseTestStatus.Succeeded, LastTestedAtUtc: { } tested,
            TlsMode: ExternalDatabaseTlsMode.PinnedServerCertificate, ServerCertificate: not null } &&
        clock.GetUtcNow().UtcDateTime < tested + ExternalDatabaseConnection.ReadOnlyVerificationLifetime;

    private static string Selection(SqlMcpCatalog source, long revision) =>
        string.Create(CultureInfo.InvariantCulture, $"published-v1:{source.Stamp}:{revision}");

    public async Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        if (request.Capability == personal) return await ProposeAsync(request, cancellationToken);
        var source = options.CurrentValue;
        if (request.Capability == exploration)
        {
            if (request.Context is not { ChannelId: "home", SubjectUserId: null } || request.Attachment is not null || request.Document is not null ||
                request.ExternalTool is not { RequiredPermission: QueryPermission, RequiresExclusiveCall: true, AllowsSameSourceReads: true } tool ||
                tool.Capability != exploration || tool.InputSchemaJson != source.ToolSchema(tool.Name) ||
                source.Query(tool.Name, request.ArgumentsJson) is not { } query) return ExternalDatabaseErrors.Unavailable;
            return await ReadAsync(request.Context, source, null, tool.Selection, cancellationToken, query);
        }
        if (!source.Enabled || request.Context is not { ChannelId: "home", SubjectUserId: null } ||
            request.Capability != reference || request.ExternalTool is not { Name: Alias, RequiredPermission: Permission,
                RequiresExclusiveCall: true } offer || offer.Capability != reference || offer.InputSchemaJson != source.InputSchema ||
            source.Parse(request.ArgumentsJson) is not { } count) return ExternalDatabaseErrors.Unavailable;

        return await ReadAsync(request.Context, source, count, offer.Selection, cancellationToken);
    }

    private async Task<Result<AssistantCapabilityResponse>> ReadAsync(AssistantChannelContext context, SqlMcpCatalog source,
        SqlMcpCountRequest? count, string selection, CancellationToken cancellationToken, SqlMcpQuery? query = null)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25), clock);
        using var timed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var ct = timed.Token;
        async Task<bool> AllowedAsync(long revision)
        {
            var current = options.CurrentValue;
            if (!current.Enabled || current.Stamp != source.Stamp || Selection(current, revision) != selection ||
                context.SubjectUserId is not null && !PersonalContext(context)) return false;
            var row = await reader.FindAsync(current.ConnectionId, ct);
            return Readable(row) && row!.Revision == revision && await HasPermissionAsync(context.ActorUserId, ct, query is null ? Permission : QueryPermission);
        }
        try
        {
            var snapshot = await reader.FindTestRowAsync(source.ConnectionId, ct);
            if (snapshot is null || !await AllowedAsync(snapshot.Revision)) return ExternalDatabaseErrors.Unavailable;
            if (query is not null)
            {
                // The publication is already sealed. No data query or multi-table DAB startup for metadata.
                var page = query.Tool == "describe_entities" ? Describe(source, query)
                    : await database.ReadAsync(snapshot, source, query, ct);
                if (page is null || !await AllowedAsync(snapshot.Revision)) return ExternalDatabaseErrors.Unavailable;
                return PageResponse(context, source, query, page, snapshot.Revision);
            }
            if (count is null) return ExternalDatabaseErrors.Unavailable;
            var total = await counter.CountAsync(snapshot, source, count, ct);
            if (total is not >= 0 || !await AllowedAsync(snapshot.Revision)) return ExternalDatabaseErrors.Unavailable;
            var culture = CultureInfo.GetCultureInfo(context.Culture);
            var filter = count.Field is null ? ExternalDatabasesText.Get("CountAll", culture)
                : $"{count.Field} = {count.Value!.Value.ToString(CultureInfo.InvariantCulture)}";
            var text = DisplayNumbers.Format(culture.Name, ExternalDatabasesText.Get("CountResult", culture),
                source.Label, filter, total.Value);
            var evidence = new SystemQueryEvidence(Guid.CreateVersion7(), reference.Id, reference.Version,
                clock.GetUtcNow().UtcDateTime, snapshot.Revision, null, [Permission],
                [new(null, [new(source.Label, text)])], IsComplete: true);
            return new AssistantCapabilityResponse("complete", new PublishedPayload("external-untrusted", evidence.Id, text), [evidence], 1);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return ExternalDatabaseErrors.Unavailable;
        }
    }

    private static SqlMcpPage Describe(SqlMcpCatalog source, SqlMcpQuery query)
    {
        using var doc = JsonDocument.Parse(query.Arguments);
        var root = doc.RootElement;
        var namesOnly = root.TryGetProperty("nameOnly", out var flag) && flag.GetBoolean();
        var requested = !namesOnly && root.TryGetProperty("entities", out var names)
            ? names.EnumerateArray().Select(name => name.GetString()).ToHashSet(StringComparer.Ordinal) : null;
        var rows = new List<IReadOnlyDictionary<string, string>>();
        foreach (var (name, fields) in source.Entities)
            if (requested is not { Count: > 0 } || requested.Contains(name))
                rows.Add(new Dictionary<string, string> { [name] = namesOnly ? "READ" : fields });
        return new(rows, true);
    }

    private Result<AssistantCapabilityResponse> PageResponse(AssistantChannelContext context, SqlMcpCatalog source,
        SqlMcpQuery query, SqlMcpPage page, long revision)
    {
        var culture = CultureInfo.GetCultureInfo(context.Culture);
        var label = query.Entity is null ? source.Label : $"{source.Label} · {query.Entity}";
        using var arguments = JsonDocument.Parse(query.Arguments);
        if (arguments.RootElement.TryGetProperty("filter", out var filter)) label += $" ({filter.GetString()})";
        string Display(KeyValuePair<string, string> cell)
        {
            if (cell.Key == "count" && long.TryParse(cell.Value, CultureInfo.InvariantCulture, out var total))
                return DisplayNumbers.Format(culture.Name, ExternalDatabasesText.Get("CountValue", culture), total);
            if (query.Tool == "aggregate_records" && cell.Key.Contains('_') &&
                cell.Key.Split('_')[0] is "sum" or "avg" or "min" or "max" &&
                decimal.TryParse(cell.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
                return $"{cell.Key} = {DisplayNumbers.Number(amount, culture.Name)}";
            return $"{cell.Key} = {cell.Value}";
        }
        var lines = page.Rows.Select(row => string.Join(", ", row.Select(Display))).ToList();
        if (lines.Count == 0) lines.Add(ExternalDatabasesText.Get("EmptyPage", culture));
        if (!page.Complete) lines.Add(ExternalDatabasesText.Get("PartialPage", culture));
        var text = label + "\n" + string.Join("\n", lines);
        if (text.Length > 6000) return ExternalDatabaseErrors.Unavailable;
        var evidence = new SystemQueryEvidence(Guid.CreateVersion7(), exploration.Id, exploration.Version,
            clock.GetUtcNow().UtcDateTime, revision, null, [QueryPermission],
            lines.Select(line => new SystemQueryRow(null, [new(label, line)])).ToArray(), page.Complete);
        return new AssistantCapabilityResponse(page.Complete ? "complete" : "partial",
            new PublishedPayload("external-untrusted", evidence.Id, text), [evidence], page.Rows.Count);
    }

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson)
    {
        try
        {
            if (capability == personal && JsonSerializer.Deserialize<AssistantReadProposal>(outputJson, json) is
                { Selection.Length: > 0 and <= 128 } proposal &&
                PersonalQuery(options.CurrentValue, proposal.Tool, proposal.Arguments) is not null) return proposal;
            if ((capability == reference || capability == exploration) && JsonSerializer.Deserialize<PublishedPayload>(outputJson, json) is
                { Trust: "external-untrusted", Text.Length: > 0 and <= 6000 } result && result.EvidenceId != Guid.Empty) return result;
        }
        catch (JsonException) { }
        return ExternalDatabaseErrors.Unavailable;
    }

    private sealed record PublishedPayload(string Trust, Guid EvidenceId, string Text) : AssistantCapabilityPayload;
}
