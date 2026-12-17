using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

public sealed class AssistantDatabaseOptions
{
    public AssistantDataset[] Datasets { get; set; } = [];
    public bool EnableEmployeeReports { get; set; }

    public bool IsValid() => Datasets.Length <= 12 && Datasets.All(item => item.IsValid()) &&
        Datasets.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Datasets.Length;
}

public sealed class AssistantDataset
{
    public Guid ConnectionId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Schema { get; set; } = "dbo";
    public string Table { get; set; } = "";
    public string Key { get; set; } = "";
    public string[] Fields { get; set; } = [];

    internal bool IsValid() => ConnectionId != Guid.Empty && Identifier(Name) && Description.Length <= 300 &&
        Identifier(Schema) && Identifier(Table) && Fields.Length is >= 1 and <= 32 && Fields.All(Identifier) &&
        Fields.Contains(Key, StringComparer.Ordinal) && Fields.Distinct(StringComparer.OrdinalIgnoreCase).Count() == Fields.Length;

    private static bool Identifier(string name) => name is { Length: > 0 and <= 128 } &&
        name.All(c => char.IsLetterOrDigit(c) || c == '_');
}

public sealed record AssistantFilter(string Field, string Op, string Value)
{
    public override string ToString() => "AssistantFilter { [REDACTED] }";
}

public sealed record AssistantQuery(AssistantDataset Dataset, bool Count, string[] Fields, AssistantFilter[] Filters, int Limit)
{
    private sealed record Input(string Entity, string Operation, string[] Fields, AssistantFilter[] Filters, int Limit);
    private static readonly JsonSerializerOptions json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 4,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static AssistantQuery? Parse(string arguments, AssistantDataset[] datasets)
    {
        try
        {
            var input = JsonSerializer.Deserialize<Input>(arguments, json);
            if (input is null || input.Operation is not ("count" or "list") || input.Limit is < 1 or > 20 ||
                input.Fields.Length > 10 || input.Filters.Length > 6 ||
                input.Fields.Distinct(StringComparer.Ordinal).Count() != input.Fields.Length) return null;
            var dataset = Array.Find(datasets, item => item.Name == input.Entity);
            if (dataset is null || input.Fields.Any(field => !dataset.Fields.Contains(field, StringComparer.Ordinal)) ||
                input.Filters.Any(filter => filter is null || !dataset.Fields.Contains(filter.Field, StringComparer.Ordinal)
                    || filter.Op is not ("eq" or "contains" or "gt" or "lt") || filter.Value.Length is 0 or > 120))
                return null;
            return new(dataset, input.Operation == "count", input.Fields.Length == 0 ? [..dataset.Fields.Take(5)] : input.Fields,
                input.Filters, input.Limit);
        }
        catch (JsonException) { return null; }
    }

    public override string ToString() => "AssistantQuery { [REDACTED] }";
}

public sealed record AssistantQueryResult(string[][] Rows, bool Truncated)
{
    public override string ToString() => "AssistantQueryResult { [REDACTED] }";
}
