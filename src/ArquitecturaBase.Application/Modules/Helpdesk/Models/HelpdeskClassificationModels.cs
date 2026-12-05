using ArquitecturaBase.Application.Models.Assistant;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// La propuesta de <c>helpdesk.classify@1</c> (fase 5): el componente y la prioridad, cada uno o ninguno, con el id y el nombre que
/// tienen entre las opciones guardadas con el pedido (<see cref="HelpdeskClassificationChoice"/>, lo mismo que lleva el ticket), y el
/// motivo recortado, de hasta 200 caracteres, con la misma regla con que el pedido lo guarda. El dueño la vuelve a validar al guardarla
/// (<c>HelpdeskRequest.Classify</c>).
/// </summary>
public sealed record HelpdeskClassificationProposalPayload(
    HelpdeskClassificationChoice? Component,
    HelpdeskClassificationChoice? Priority,
    string Reason) : AssistantCapabilityPayload;

/// <summary>Lo que vuelve al modelo cuando la propuesta no vale: los argumentos que tiene que corregir (<c>componentId</c>, <c>priorityId</c> o <c>reason</c>).</summary>
public sealed record HelpdeskClassificationRejectionPayload(IReadOnlyList<string> Paths) : AssistantCapabilityPayload;
