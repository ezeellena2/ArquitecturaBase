using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

// The real executor has completed its last authorization check. Hold its result until the change commits.
internal sealed class PersonalReadBarrier(IAssistantCapabilityExecutor inner, PersonalReadProvider provider) : IAssistantCapabilityExecutor
{
    public async Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        var result = await inner.ExecuteAsync(request, cancellationToken);
        if (request.Capability == AssistantReadProposal.Reference && result.IsSuccess)
            await provider.AfterReadAsync(request.Context, result.Value);
        return result;
    }
}

internal sealed class PersonalReadProvider(string scenario) : HttpMessageHandler
{
    public const string Marker = "SYNTHETIC_352_ROW";
    public bool Clarifying => scenario is "codes" or "correct" or "ask";
    public string Answer => Clarifying ? "¿Consulto north o south?" : "Etiqueta " + Marker;
    public List<string> Bodies { get; } = [];
    public Func<AssistantChannelContext, AssistantCapabilityResponse, Task> AfterReadAsync { get; set; } = null!;
    public Func<Task>? BeforeCorrectionAsync { get; set; }
    public Func<Task>? BeforeAnswerAsync { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
        if (Clarifying)
        {
            if (Bodies.Count == 1) return Query("clarify", "", [], "");
            if (Bodies.Count == 2 && BeforeCorrectionAsync is { } change)
            {
                await change();
                return Reply("business_answer", """{"text":"Hay 42. ¿Consulto north?"}""");
            }
        }
        else
        {
            switch (Bodies.Count)
            {
                case 1: return Query("search", "north", ["Items"], "");
                case 2: return Query("describe", "north", ["dbo.Items"], "");
                case 3: return Query("query", "north", [], scenario == "retry" ? "SELECT Missing FROM dbo.Items" : "SELECT Tag FROM dbo.Items");
                case 4 when scenario is "refine" or "retry": return Query("query", "north", [], "SELECT TOP 1 Tag FROM dbo.Items");
            }
        }
        if (BeforeAnswerAsync is { } beforeAnswer) await beforeAnswer();
        return Reply("business_answer", JsonSerializer.Serialize(new { text = Answer }));
    }

    private HttpResponseMessage Query(string action, string source, string[] names, string sql) =>
        Reply("business_query", JsonSerializer.Serialize(new { action, source, names, sql }));

    private HttpResponseMessage Reply(string name, string arguments) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            status = "completed", output = new[] { new { type = "function_call", call_id = name + Bodies.Count, name, arguments, status = "completed" } },
            usage = new { input_tokens = 10, output_tokens = 2 }
        })
    };
}
