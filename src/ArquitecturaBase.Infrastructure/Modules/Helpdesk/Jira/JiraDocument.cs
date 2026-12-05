using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;

/// <summary>
/// Los documentos de Jira en Atlassian Document Format. La descripción del ticket lleva arriba el encabezado (quién pidió,
/// la pantalla o «Pidió por WhatsApp», la versión, el último error y la clasificación con IA; en un pedido «Sistema», «Pidió: Sistema» y
/// sin pantalla), una línea y después el texto de la persona; el comentario de una respuesta,
/// quién respondió y su marca, una línea y el texto. Lo lee el soporte, en español. ADF no acepta nodos de texto vacíos:
/// una línea en blanco queda como un salto. <see cref="TextOf"/> hace el camino inverso: el texto de un comentario.
/// </summary>
internal static class JiraDocument
{
    public static JsonObject Of(HelpdeskTicketDraft draft)
    {
        var header = draft.Header;
        // A «Sistema» request has nobody who asked and no screen: the place of the failure is in its description.
        List<(string Label, string Value)> lines = header.Origin switch
        {
            HelpdeskRequestOrigin.System => [("Pidió", "Sistema")],
            HelpdeskRequestOrigin.WhatsApp => [("Pidió", $"{header.RequesterName} ({header.RequesterEmail})"), ("Pidió por WhatsApp", "")],
            _ => [("Pidió", $"{header.RequesterName} ({header.RequesterEmail})"), ("Pantalla", $"{header.ScreenName} ({header.ScreenPath})")],
        };
        lines.Add(("Versión", header.AppVersion));
        if (!string.IsNullOrWhiteSpace(header.LastTraceId))
        {
            lines.Add(("Último error", header.LastTraceId));
        }

        if (draft.Classification is { } classification)
        {
            lines.Add(("Clasificación", ClassificationLine(classification)));
        }

        return Document(Header(lines), Lines(draft.Description));
    }

    /// <summary>
    /// La línea «Clasificación» (fase 5): «De la IA: ‹componente› · ‹prioridad›. ‹motivo›», con «sin componente» o «sin
    /// prioridad» si no eligió uno, o «Sin clasificar: ‹por qué›». Sin ella, un ticket sin clasificar tendría la prioridad por
    /// omisión y no se distinguiría de uno clasificado. El motivo va en una sola línea, como el resto del encabezado.
    /// </summary>
    private static string ClassificationLine(HelpdeskTicketClassification classification) => classification switch
    {
        HelpdeskTicketClassification.Classified classified =>
            $"De la IA: {classified.Component?.Name ?? "sin componente"} · {classified.Priority?.Name ?? "sin prioridad"}. "
            + classified.Reason.Trim().ReplaceLineEndings(" "),
        HelpdeskTicketClassification.Unclassified { Reason: var reason } => "Sin clasificar: " + reason switch
        {
            HelpdeskUnclassifiedReason.NoAssistant => "la IA de la app no está disponible.",
            HelpdeskUnclassifiedReason.NoOptions => "el proyecto no tiene componentes ni prioridades.",
            HelpdeskUnclassifiedReason.AssistantFailed => "la IA no pudo clasificarlo.",
            HelpdeskUnclassifiedReason.TimedOut => "la IA no contestó en el minuto de espera.",
            HelpdeskUnclassifiedReason.JiraRejected => "Jira no aceptó el componente o la prioridad que eligió la IA.",
            HelpdeskUnclassifiedReason.OptionsUnavailable => "no se pudieron leer los componentes y las prioridades de Jira.",
            HelpdeskUnclassifiedReason.OptionsTooLong => "las opciones de Jira no entran en lo que lee la IA.",
            HelpdeskUnclassifiedReason.NoRequester => "es un pedido «Sistema», y la IA sólo clasifica los de una persona.",
            _ => throw new ArgumentOutOfRangeException(nameof(classification), reason, "Unknown unclassified reason."),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(classification), classification, "Unknown classification."),
    };

    /// <summary>
    /// El comentario con la respuesta o la adhesión de una persona: en una respuesta común lleva quién respondió y la marca; en una
    /// adhesión (<see cref="HelpdeskReplyKind.MeToo"/>), «Se sumó», «Pantalla», «Versión», «Último error» si hay y «Marca» arriba,
    /// y debajo de la línea «A mí también me pasa.» y el texto, si hay.
    /// </summary>
    public static JsonObject OfComment(HelpdeskCommentDraft draft)
    {
        if (draft.Kind == HelpdeskReplyKind.MeToo)
        {
            var lines = new List<(string Label, string Value)>
            {
                ("Se sumó", $"{draft.AuthorName} ({draft.AuthorEmail})"),
                ("Pantalla", $"{draft.ScreenName} ({draft.ScreenPath})"),
                ("Versión", draft.AppVersion ?? ""),
            };
            if (!string.IsNullOrWhiteSpace(draft.LastTraceId))
            {
                lines.Add(("Último error", draft.LastTraceId));
            }

            lines.Add(("Marca", draft.Marker));
            var bodyText = string.IsNullOrEmpty(draft.Text)
                ? "A mí también me pasa."
                : $"A mí también me pasa.\n{draft.Text}";
            return Document(Header(lines), Lines(bodyText));
        }

        // «¿Se arregló?» (fase 6): who confirmed or reopened it, or the app when a failure came back; the text says which.
        var author = draft.Kind switch
        {
            HelpdeskReplyKind.Fixed => ("Confirmó", draft.AuthorName),
            HelpdeskReplyKind.StillHappening => ("Reabrió", draft.AuthorName),
            HelpdeskReplyKind.Recurred => ("Reabrió", "Sistema"),
            _ => ("Respondió", draft.AuthorName),
        };
        return Document(Header([author, ("Marca", draft.Marker)]), Lines(draft.Text));
    }

    /// <summary>
    /// El texto de un documento: cada párrafo, título o bloque en su línea, los saltos como saltos, y de las menciones, los
    /// emojis y los enlaces, lo que se lee. Sin espacios al final de cada línea ni más de una línea en blanco seguida.
    /// </summary>
    public static string TextOf(JsonElement document)
    {
        var text = new StringBuilder();
        Append(document, text);
        var joined = string.Join('\n', text.ToString().Split('\n').Select(line => line.TrimEnd()));
        while (joined.Contains("\n\n\n", StringComparison.Ordinal)) joined = joined.Replace("\n\n\n", "\n\n", StringComparison.Ordinal);
        return joined.Trim();
    }

    private static JsonObject Document(JsonArray header, JsonArray text) => new()
    {
        ["type"] = "doc",
        ["version"] = 1,
        ["content"] = new JsonArray(Paragraph(header), new JsonObject { ["type"] = "rule" }, Paragraph(text)),
    };

    private static JsonArray Header(IReadOnlyList<(string Label, string Value)> lines)
    {
        var content = new JsonArray();
        foreach (var (label, value) in lines)
        {
            if (content.Count > 0) content.Add(HardBreak());
            if (value.Length > 0)
            {
                content.Add(Text($"{label}: ", bold: true));
                content.Add(Text(value, bold: false));
            }
            else
            {
                content.Add(Text(label, bold: true));
            }
        }

        return content;
    }

    private static JsonArray Lines(string text)
    {
        var content = new JsonArray();
        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0) content.Add(HardBreak());
            var line = lines[index].TrimEnd('\r');
            if (line.Length > 0) content.Add(Text(line, bold: false));
        }

        return content;
    }

    private static void Append(JsonElement node, StringBuilder text)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        var type = StringOf(node, "type");
        switch (type)
        {
            case "text":
                text.Append(StringOf(node, "text"));
                return;
            case "hardBreak":
                text.Append('\n');
                return;
            case "mention" or "emoji" or "status":
                text.Append(Attribute(node, "text") ?? Attribute(node, "shortName"));
                return;
            case "inlineCard" or "blockCard":
                text.Append(Attribute(node, "url"));
                return;
        }

        if (node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in content.EnumerateArray()) Append(child, text);
        }

        if (type is "paragraph" or "heading" or "codeBlock" or "rule") text.Append('\n');
    }

    private static string? Attribute(JsonElement node, string name) =>
        node.TryGetProperty("attrs", out var attrs) && attrs.ValueKind == JsonValueKind.Object ? StringOf(attrs, name) : null;

    private static string? StringOf(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonObject Paragraph(JsonArray content) => new() { ["type"] = "paragraph", ["content"] = content };

    private static JsonObject HardBreak() => new() { ["type"] = "hardBreak" };

    private static JsonObject Text(string text, bool bold)
    {
        var node = new JsonObject { ["type"] = "text", ["text"] = text };
        if (bold) node["marks"] = new JsonArray(new JsonObject { ["type"] = "strong" });
        return node;
    }
}
