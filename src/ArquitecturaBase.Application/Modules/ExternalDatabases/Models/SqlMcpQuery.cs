using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

public sealed record SqlMcpQuery(string Tool, string? Entity, string Arguments)
{
    public override string ToString() => "SqlMcpQuery { [REDACTED] }";
}

public sealed record SqlMcpPage(IReadOnlyList<IReadOnlyDictionary<string, string>> Rows, bool Complete)
{
    public override string ToString() => "SqlMcpPage { [REDACTED] }";
}

public sealed partial class SqlMcpCatalog
{
    public Dictionary<string, string> Entities { get; init; } = new(StringComparer.Ordinal);

    public string Summary => string.Join("; ", Entities.Select(item => $"{item.Key}({item.Value})"));

    public string ToolSchema(string tool)
    {
        var entity = new { type = "string", @enum = Entities.Keys };
        var filter = new { type = "string", description = "OData: eq ne gt ge lt le and or not. Single quotes for strings." };
        var first = new { type = "integer", minimum = 1, maximum = 10 };
        var list = new { type = "array", items = new { type = "string" } };
        object properties = tool switch
        {
            "describe_entities" => new { entities = new { type = "array", items = entity }, nameOnly = new { type = "boolean" } },
            "read_records" => new { entity, filter, first, select = new { type = "string", description = "Comma-separated fields" },
                orderby = new { type = "array", items = new { type = "string" }, description = "Field and optional asc or desc" } },
            _ => new { entity, filter, first = new { first.type, first.minimum, first.maximum, description = "Only with groupby" },
                function = new { type = "string", @enum = new[] { "count", "sum", "avg", "min", "max" } },
                field = new { type = "string", description = "Field name. * only for count." }, distinct = new { type = "boolean" },
                groupby = list, orderby = new { type = "string", @enum = new[] { "asc", "desc" }, description = "Only with groupby" } }
        };
        string[] required = tool switch { "describe_entities" => [], "read_records" => ["entity"], _ => ["entity", "function"] };
        return JsonSerializer.Serialize(new { type = "object", properties, required, additionalProperties = false });
    }

    public string[] Fields(string entity) => Entities[entity].Split(',', StringSplitOptions.TrimEntries);

    private bool ValidEntities() => Entities.Count <= 64 &&
        Entities.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == Entities.Count &&
        Entities.All(entry => Identifier(entry.Key) && Fields(entry.Key) is { Length: <= 64 } fields &&
            fields.All(Identifier) && fields.Distinct(StringComparer.OrdinalIgnoreCase).Count() == fields.Length);

    public SqlMcpQuery? Query(string tool, string args)
    {
        if (!Enabled || !IsValid() || Entities.Count == 0 || args.Length > 2048) return null;
        try
        {
            using var doc = JsonDocument.Parse(args, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 4 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var data = JsonNode.Parse(args)!.AsObject();
            if (data.Any(pair => pair.Value is null)) return null;
            // A provider may spell these OData options with '$'. Never discard a conflicting filter or projection.
            if (data.Remove("$select", out var select) && !data.TryAdd("select", select)) return null;
            if (data.Remove("$filter", out var predicate) && !data.TryAdd("filter", predicate)) return null;
            if (tool == "describe_entities")
            {
                if (data.Any(pair => pair.Key is not ("entities" or "nameOnly")) ||
                    data["nameOnly"] is { } flag && flag.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False) ||
                    data["entities"] is { } names && names.AsArray().Any(n => n is null || !Entities.ContainsKey(n.GetValue<string>()))) return null;
                return new(tool, null, data.ToJsonString());
            }
            var entity = data["entity"]?.GetValue<string>();
            if (entity is null || !Entities.ContainsKey(entity)) return null;
            var fields = Fields(entity);
            bool Known(string? name) => name is not null && fields.Contains(name, StringComparer.Ordinal);
            if (data["filter"] is { } filter && !ValidFilter(filter.GetValue<string>(), fields)) return null;
            if (tool == "read_records")
            {
                if (data.Any(pair => pair.Key is not ("entity" or "select" or "filter" or "orderby" or "first")) ||
                    data["select"] is { } selected && !selected.GetValue<string>().Split(',', StringSplitOptions.TrimEntries).All(Known) ||
                    data["orderby"] is { } order && !order.AsArray().All(node =>
                        node?.GetValue<string>().Split(' ') is [var field] && Known(field) ||
                        node?.GetValue<string>().Split(' ') is [var column, "asc" or "desc"] && Known(column))) return null;
                data["first"] ??= 10;
            }
            else if (tool == "aggregate_records")
            {
                if (data.Any(pair => pair.Key is not ("entity" or "function" or "field" or "distinct" or "filter" or "groupby" or "first" or "orderby")))
                    return null;
                var function = data["function"]?.GetValue<string>();
                var field = data["field"]?.GetValue<string>() ?? "*";
                if (function is not ("count" or "sum" or "avg" or "min" or "max") ||
                    data["distinct"] is { } distinct && distinct.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False) ||
                    (field == "*" ? function != "count" || data["distinct"]?.GetValue<bool>() == true : !Known(field))) return null;
                if (data["groupby"]?.AsArray() is { Count: > 0 } groups)
                {
                    if (!groups.All(n => Known(n?.GetValue<string>())) ||
                        data["orderby"]?.GetValue<string>() is not (null or "asc" or "desc")) return null;
                    data["first"] ??= 10;
                }
                else if (data.ContainsKey("first") || data.ContainsKey("orderby")) return null;
            }
            else return null;
            if (data["first"]?.GetValue<int>() is < 1 or > 10) return null;
            return new(tool, entity, data.ToJsonString());
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            return null;
        }
    }

    // Only check the published vocabulary. DAB owns parsing, types, query generation and execution.
    private static bool ValidFilter(string expression, string[] fields)
    {
        if (expression.Length is 0 or > 600) return false;
        var end = 0;
        foreach (Match match in FilterToken().Matches(expression))
        {
            if (match.Index != end) return false;
            end += match.Length;
            if (char.IsAsciiLetter(match.Value[0]) && match.Value is not
                ("and" or "or" or "not" or "eq" or "ne" or "lt" or "le" or "gt" or "ge" or "null" or "true" or "false")
                && !fields.Contains(match.Value, StringComparer.Ordinal)) return false;
        }
        return end == expression.Length && !string.IsNullOrWhiteSpace(expression);
    }

    [GeneratedRegex(@"'(?:''|[^'\r\n])*'|[A-Za-z][A-Za-z0-9_]*|[0-9]{4}-[0-9]{2}-[0-9]{2}(?:T[0-9:.]+Z?)?|[-+]?[0-9]+(?:\.[0-9]+)?|[ ()]+", RegexOptions.NonBacktracking)]
    private static partial Regex FilterToken();
}
