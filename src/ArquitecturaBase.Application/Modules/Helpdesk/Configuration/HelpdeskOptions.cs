namespace ArquitecturaBase.Application.Modules.Helpdesk.Configuration;

/// <summary>
/// La conexión de Soporte, por despliegue (<c>Helpdesk</c>): no hay pantalla ni nada en la base. La dirección de Jira la
/// prende; sin ella el módulo queda apagado. La valida <see cref="HelpdeskOptionsValidator"/> al arrancar.
/// </summary>
public sealed record HelpdeskOptions
{
    public const string SectionName = "Helpdesk";

    public HelpdeskJiraOptions Jira { get; init; } = new();

    /// <summary>La etiqueta de la instalación en cada ticket: <c>cliente-&lt;nombre corto&gt;</c>.</summary>
    public string? CustomerLabel { get; init; }

    /// <summary>El tope de abuso por persona y por hora (<c>Helpdesk:RequestsPerHour</c>), compartido entre la app y los canales.</summary>
    public int RequestsPerHour { get; init; } = 10;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(Jira.BaseUrl);
}

/// <summary>El sitio de Jira Cloud del soporte y la cuenta con la que se crean los tickets (<c>Helpdesk:Jira</c>).</summary>
public sealed record HelpdeskJiraOptions
{
    /// <summary>La dirección del sitio (<c>https://&lt;sitio&gt;.atlassian.net</c>): prende el módulo.</summary>
    public string? BaseUrl { get; init; }

    /// <summary>La clave del proyecto de soporte.</summary>
    public string? ProjectKey { get; init; }

    /// <summary>El id del tipo «Error», donde va un problema.</summary>
    public string? ProblemIssueTypeId { get; init; }

    /// <summary>El id del tipo «Tarea», donde va una mejora.</summary>
    public string? ImprovementIssueTypeId { get; init; }

    /// <summary>El correo de la cuenta del soporte, nunca la de una persona.</summary>
    public string? AccountEmail { get; init; }

    /// <summary>El token de esa cuenta: secreto, no sale del servidor.</summary>
    public string? ApiToken { get; init; }

    public override string ToString() =>
        $"HelpdeskJiraOptions {{ BaseUrl = {BaseUrl}, ProjectKey = {ProjectKey}, ProblemIssueTypeId = {ProblemIssueTypeId}, "
        + $"ImprovementIssueTypeId = {ImprovementIssueTypeId}, ApiToken = [REDACTED] }}";
}
