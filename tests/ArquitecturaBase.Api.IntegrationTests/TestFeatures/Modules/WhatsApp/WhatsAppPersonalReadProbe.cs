using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

// A neutral owner requiring a permission the scenario's linked account already has.
internal sealed class WhatsAppPersonalReadProbe : IAssistantPersonalReadSource
{
    private const string Schema = """{"type":"object","properties":{},"required":[],"additionalProperties":false}""";
    public int SourceLookups { get; private set; }
    public int Executions { get; private set; }
    public string ReadState { get; init; } = "complete";
    public Func<Task>? AfterHistoryAsync { get; set; }
    public Func<Task>? AfterReadAsync { get; set; }
    public AssistantReadProposal Receipt { get; } = new(Guid.NewGuid(), 7, []);

    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
    [
        new(AssistantReadProposal.Reference.Id, AssistantReadProposal.Reference.Version, AssistantCapabilityKind.Proposal, "Count", Schema, Schema,
            new(["formrecords.create"], ["formrecords.create"]), new(512, 1024, 1, 5))
            { Conversation = [new(AssistantConversationTurn.Person, 200)] }
    ];

    public Task<IReadOnlyList<string>> ListSourceCodesAsync(CancellationToken cancellationToken)
    {
        SourceLookups++;
        return Task.FromResult<IReadOnlyList<string>>(["test"]);
    }

    public Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken) =>
        Task.FromResult(context.AllowedCapabilities.Contains(AssistantReadProposal.Reference)
            && proposal.ConnectionId == Receipt.ConnectionId && proposal.Revision == Receipt.Revision);

    public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        Executions++;
        if (ReadState == "metadata") return Task.FromResult(Result.Success(new AssistantCapabilityResponse(ReadState, Receipt, [], 0)));
        var complete = ReadState == "complete";
        var evidence = new SystemQueryEvidence(Guid.NewGuid(), request.Capability.Id, request.Capability.Version,
            DateTime.UnixEpoch, Receipt.Revision, null, ["formrecords.create"], complete ? [new(null, [new("Total", "42")])] : [], complete);
        return Task.FromResult(Result.Success(new AssistantCapabilityResponse(ReadState, Receipt, [evidence], evidence.Rows.Count)));
    }

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
        JsonSerializer.Deserialize<AssistantReadProposal>(outputJson, JsonSerializerOptions.Web)!;
}

// Commit the change while the last preload or a personal read is returning to the engine.
internal sealed class WhatsAppQueryExecutor(IAssistantCapabilityExecutor inner, WhatsAppPersonalReadProbe owner) : IAssistantCapabilityExecutor
{
    public async Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        var response = await inner.ExecuteAsync(request, cancellationToken);
        if (request.Capability.Id == "whatsapp.agent-history" && owner.AfterHistoryAsync is { } history) await history();
        if (request.Capability == AssistantReadProposal.Reference && owner.AfterReadAsync is { } read) await read();
        return response;
    }
}

internal sealed class WhatsAppQueryProvider(string answer) : HttpMessageHandler
{
    public bool GreetFirst { get; init; }
    public Func<Task>? BeforeFirstCallReturnsAsync { get; set; }
    public List<string[]> Offers { get; } = [];
    public List<string> Instructions { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var root = body.RootElement;
        Instructions.Add(root.GetProperty("instructions").GetString()!);
        Offers.Add(root.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()!).ToArray());
        if (Offers.Count == 1)
        {
            if (BeforeFirstCallReturnsAsync is { } change) await change();
            if (!GreetFirst && Offers[0].Contains(AssistantReadProposal.Reference.Id)) return Reply(AssistantReadProposal.Reference.Id, "{}");
            return Reply("whatsapp_reply", """{"caseSource":"fallback","caseId":null,"kind":"greeting","handoffReason":null,"reason":"Saludo."}""");
        }
        if (Offers[^1].Contains("business_answer")) return Reply("business_answer", JsonSerializer.Serialize(new { text = answer }));
        if (Offers[^1] is [var only] && only == AssistantReadProposal.Reference.Id) return Reply(only, "{}");
        var last = root.GetProperty("input").EnumerateArray().Last(item =>
            item.TryGetProperty("type", out var type) && type.GetString() == "function_call_output");
        using var output = JsonDocument.Parse(last.GetProperty("output").GetString()!);
        return Reply("assistant_proposal", JsonSerializer.Serialize(new { proposalIds = new[] { output.RootElement.GetProperty("proposalId").GetGuid() } }));
    }

    private static HttpResponseMessage Reply(string name, string arguments) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            status = "completed", output = new[] { new { type = "function_call", call_id = name, name, arguments, status = "completed" } },
            usage = new { input_tokens = 10, output_tokens = 2 }
        })
    };
}
