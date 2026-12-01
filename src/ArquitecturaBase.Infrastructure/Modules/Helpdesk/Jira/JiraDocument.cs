using System.Text.Json.Nodes;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;

/// <summary>
/// La descripción del ticket en Atlassian Document Format: arriba el encabezado (quién pidió, la pantalla, la versión y
/// el último error), una línea y después el texto de la persona, con sus saltos de línea. Lo lee el soporte, en español.
/// ADF no acepta nodos de texto vacíos: una línea en blanco queda como un salto.
/// </summary>
internal static class JiraDocument
{
    public static JsonObject Of(HelpdeskTicketDraft draft)
    {
        var header = draft.Header;
        var lines = new List<(string Label, string Value)>
        {
            ("Pidió", $"{header.RequesterName} ({header.RequesterEmail})"),
            ("Pantalla", $"{header.ScreenName} ({header.ScreenPath})"),
            ("Versión", header.AppVersion),
        };
        if (!string.IsNullOrWhiteSpace(header.LastTraceId))
        {
            lines.Add(("Último error", header.LastTraceId));
        }

        var headerContent = new JsonArray();
        foreach (var (label, value) in lines)
        {
            if (headerContent.Count > 0) headerContent.Add(HardBreak());
            headerContent.Add(Text($"{label}: ", bold: true));
            if (value.Length > 0) headerContent.Add(Text(value, bold: false));
        }

        var textContent = new JsonArray();
        var textLines = draft.Description.Split('\n');
        for (var index = 0; index < textLines.Length; index++)
        {
            if (index > 0) textContent.Add(HardBreak());
            var line = textLines[index].TrimEnd('\r');
            if (line.Length > 0) textContent.Add(Text(line, bold: false));
        }

        return new JsonObject
        {
            ["type"] = "doc",
            ["version"] = 1,
            ["content"] = new JsonArray(Paragraph(headerContent), new JsonObject { ["type"] = "rule" }, Paragraph(textContent)),
        };
    }

    private static JsonObject Paragraph(JsonArray content) => new() { ["type"] = "paragraph", ["content"] = content };

    private static JsonObject HardBreak() => new() { ["type"] = "hardBreak" };

    private static JsonObject Text(string text, bool bold)
    {
        var node = new JsonObject { ["type"] = "text", ["text"] = text };
        if (bold) node["marks"] = new JsonArray(new JsonObject { ["type"] = "strong" });
        return node;
    }
}
