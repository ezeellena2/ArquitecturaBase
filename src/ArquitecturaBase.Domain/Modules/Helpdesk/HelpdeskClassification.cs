namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>
/// En qué va la clasificación del pedido con la IA de la instalación (fase 5, JT50 a JT52): sin decidir, pedida al motor,
/// clasificada (el componente y la prioridad que eligió entre las opciones guardadas) o sin clasificar, con su motivo. Se
/// decide antes de crear el ticket y no cambia después.
/// </summary>
public enum HelpdeskClassificationState
{
    Undecided,
    Requested,
    Classified,
    Unclassified,
}

/// <summary>Por qué el ticket sale sin componente ni prioridad: lo dice la línea «Clasificación» del encabezado.</summary>
public enum HelpdeskUnclassifiedReason
{
    /// <summary>La instalación no tiene la IA disponible: no se pide.</summary>
    NoAssistant,

    /// <summary>El proyecto de Jira no tiene componentes ni prioridades: no hay entre qué elegir.</summary>
    NoOptions,

    /// <summary>El motor no aceptó el pedido, o terminó sin una propuesta válida.</summary>
    AssistantFailed,

    /// <summary>La IA no contestó en el minuto que espera el ticket.</summary>
    TimedOut,

    /// <summary>Jira no aceptó el componente o la prioridad al crear el ticket.</summary>
    JiraRejected,

    /// <summary>
    /// Jira rechazó con certeza la lectura de los componentes y las prioridades (otro 4xx o una respuesta que no se lee): no se
    /// pide, y el ticket no espera un reintento que daría lo mismo.
    /// </summary>
    OptionsUnavailable,

    /// <summary>Las opciones de Jira solas no entran en el texto que lee la IA: se guardaron, pero no se le pide nada.</summary>
    OptionsTooLong,

    /// <summary>
    /// Un pedido «Sistema» (fase 6) no tiene una persona en cuyo nombre pedirle la clasificación al motor (el Actor, con sus permisos
    /// y sus cupos): sale sin clasificar desde que se crea.
    /// </summary>
    NoRequester,
}

/// <summary>Un componente o una prioridad del proyecto de Jira, como lo lee la IA: su id, su nombre y su descripción.</summary>
public sealed record HelpdeskClassificationOption(string Id, string Name, string Description);

/// <summary>
/// Las opciones que se le dieron a la IA, leídas de Jira al pedir la clasificación y guardadas con el pedido: lo que elige
/// se valida contra ellas.
/// </summary>
public sealed record HelpdeskClassificationOptions(
    IReadOnlyList<HelpdeskClassificationOption> Components,
    IReadOnlyList<HelpdeskClassificationOption> Priorities);
