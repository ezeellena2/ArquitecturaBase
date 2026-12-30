using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;

/// <summary>
/// El motor de IA de la instalación sin modelo ni red, para la clasificación del envío (fase 5): dice si está disponible, acepta
/// cada operación por su id (pedirla otra vez con el mismo id es la misma operación, como reconoce el motor un pedido repetido),
/// la deja en curso hasta que el test la termina con una propuesta de <c>helpdesk.classify@1</c> (<see cref="Complete"/>) o
/// fallida (<see cref="Fail"/>), no encuentra la que no se le pidió en ese canal y anota lo que se cancela. Como el motor, pasado el
/// vencimiento del contenido de una operación (en el reloj de la factory) ya no da lo que propuso. Puede caerse en el próximo pedido
/// (<see cref="ThrowOnNextSubmit"/>). Varios hosts comparten la misma instancia.
/// </summary>
internal sealed class SimulatedAssistant(TimeProvider clock) : IAssistantOperations
{
    private readonly Lock gate = new();
    private readonly List<AssistantOperationRequest> submissions = [];
    private readonly Dictionary<Guid, AssistantOperationResponse> finished = [];
    private readonly List<Guid> canceled = [];

    /// <summary>Lo que dice la disponibilidad: <c>available</c>, o por ejemplo <c>notConfigured</c>.</summary>
    public string Availability { get; set; } = "available";

    /// <summary>El próximo pedido lanza sin aceptarse, como un motor que se cae a mitad; los siguientes se aceptan.</summary>
    public bool ThrowOnNextSubmit { get; set; }

    /// <summary>Las operaciones que se le pidieron por el pedido de soporte <paramref name="requestId"/>, en orden, repetidas incluidas.</summary>
    public IReadOnlyList<AssistantOperationRequest> SubmissionsFor(Guid requestId)
    {
        lock (gate) return [.. submissions.Where(submission => submission.Context.ChannelConversationId == requestId)];
    }

    public IReadOnlyList<Guid> Canceled
    {
        get
        {
            lock (gate) return [.. canceled];
        }
    }

    public Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new AssistantAvailabilityResponse(Availability));

    public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (gate)
        {
            if (ThrowOnNextSubmit)
            {
                ThrowOnNextSubmit = false;
                throw new InvalidOperationException("The simulated assistant fell before taking the operation.");
            }

            submissions.Add(request);
        }

        return Task.FromResult(Result.Success(new AssistantOperationAcceptedResponse(request.RequestId, "pending")));
    }

    public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken)
    {
        lock (gate) canceled.Add(requestId);
        return Task.FromResult(Result.Success());
    }

    public Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (gate)
        {
            if (submissions.Find(submission => submission.RequestId == requestId && submission.Context.ChannelId == context.ChannelId) is not { } submitted)
            {
                return Task.FromResult(Result.Failure<AssistantOperationResponse>(Error.NotFound("Ai.Assistant.NotFound", "The assistant resource was not found.")));
            }

            // As the engine: once its content expired, what it proposed is no longer given.
            var operation = finished.GetValueOrDefault(requestId) ?? new AssistantOperationResponse(requestId, "running", null, null, null);
            var expired = clock.GetUtcNow().UtcDateTime >= submitted.ContentExpiresAtUtc;
            return Task.FromResult(Result.Success(expired ? operation with { Proposal = null, Proposals = [] } : operation));
        }
    }

    /// <summary>Termina la operación con la propuesta de <c>helpdesk.classify@1</c>: el componente y la prioridad, cada uno o ninguno, y el motivo.</summary>
    public void Complete(Guid requestId, HelpdeskClassificationChoice? component, HelpdeskClassificationChoice? priority, string reason)
    {
        var proposal = new AssistantObservedProposal(Guid.CreateVersion7(), Guid.CreateVersion7(), HelpdeskClassificationAssistantCapabilitySource.Reference,
            new HelpdeskClassificationProposalPayload(component, priority, reason), AssistantCapabilityRole.None);
        lock (gate) finished[requestId] = new AssistantOperationResponse(requestId, "completed", proposal, null, null) { Proposals = [proposal] };
    }

    /// <summary>Termina la operación fallida, sin propuesta.</summary>
    public void Fail(Guid requestId)
    {
        lock (gate) finished[requestId] = new AssistantOperationResponse(requestId, "failed", null, null, "provider_failed");
    }
}
