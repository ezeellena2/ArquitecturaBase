using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>
/// Un comentario del soporte que le llega a quien pidió (ADR 0036, enmienda): en Jira empieza con <see cref="CustomerMarker"/>
/// y acá se guarda sin la marca, con su id de Jira y cuándo se escribió. Lo agrega, lo cambia o lo borra la consulta a Jira
/// (<see cref="HelpdeskRequest.SyncTicket"/>); nunca se guarda uno sin la marca.
/// </summary>
public sealed class HelpdeskSupportComment : Entity
{
    /// <summary>Con lo que empieza en Jira un comentario para la persona.</summary>
    public const string CustomerMarker = "#cliente";

    public const int MaxJiraCommentIdLength = 32;

    /// <summary>Lo más largo que Jira deja escribir en un comentario.</summary>
    public const int MaxTextLength = 32767;

    private HelpdeskSupportComment() { }

    public Guid RequestId { get; private set; }
    public string JiraCommentId { get; private set; } = "";
    public string Text { get; private set; } = "";
    public DateTime WrittenAtUtc { get; private set; }

    /// <summary>
    /// El texto que ve la persona si el comentario es para ella: empieza con <c>#cliente</c> (sin distinguir mayúsculas,
    /// después de los espacios y no seguido de una letra o un número) y se muestra sin la marca, sin los dos puntos que la
    /// siguen y sin espacios en los bordes. Null si no es para la persona o si no dice nada más.
    /// </summary>
    public static string? TextForCustomer(string? commentText)
    {
        var text = (commentText ?? "").TrimStart();
        if (!text.StartsWith(CustomerMarker, StringComparison.OrdinalIgnoreCase)) return null;

        var rest = text.AsSpan(CustomerMarker.Length);
        if (rest.Length > 0 && char.IsLetterOrDigit(rest[0])) return null;

        var shown = rest.TrimStart().TrimStart(':').Trim().ToString();
        return shown.Length == 0 ? null : shown;
    }

    internal static HelpdeskSupportComment Create(Guid requestId, HelpdeskSupportCommentContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(content.JiraCommentId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(content.JiraCommentId.Length, MaxJiraCommentIdLength, nameof(content));
        return new() { RequestId = requestId, JiraCommentId = content.JiraCommentId, Text = Storable(content.Text), WrittenAtUtc = content.WrittenAtUtc };
    }

    /// <summary>Cambia el texto si se editó en Jira; devuelve si cambió.</summary>
    internal bool Edit(string text)
    {
        var storable = Storable(text);
        if (string.Equals(Text, storable, StringComparison.Ordinal)) return false;

        Text = storable;
        return true;
    }

    public override string ToString() => $"HelpdeskSupportComment {{ Id = {Id}, JiraCommentId = {JiraCommentId}, Text = [REDACTED] }}";

    // Viene de afuera: sin lo que Postgres no guarda y cortado a lo que Jira deja, así un comentario raro no traba la consulta.
    private static string Storable(string? text) => StorableText.Truncate(StorableText.Sanitize(text ?? ""), MaxTextLength);
}

/// <summary>Un comentario del soporte para la persona como está en Jira: su id, el texto sin <c>#cliente</c> y cuándo se escribió.</summary>
public sealed record HelpdeskSupportCommentContent(string JiraCommentId, string Text, DateTime WrittenAtUtc)
{
    public override string ToString() => $"HelpdeskSupportCommentContent {{ JiraCommentId = {JiraCommentId}, Text = [REDACTED] }}";
}
