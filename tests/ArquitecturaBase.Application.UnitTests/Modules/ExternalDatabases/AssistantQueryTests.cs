using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

namespace ArquitecturaBase.Application.UnitTests.Modules.ExternalDatabases;

public sealed class AssistantQueryTests
{
    private static readonly AssistantDataset items = new()
    {
        Name = "items", Table = "Inventory", Key = "code",
        Fields = ["code", "name", "status", "area", "salesperson"],
        Description = "Available items have status A."
    };

    [Fact]
    public void Resolves_a_projection_and_filters_from_the_same_dataset()
    {
        var query = AssistantQuery.Parse("""
            {"entity":"items","operation":"list","fields":["name","area"],
             "filters":[{"field":"status","op":"eq","value":"A"},{"field":"name","op":"contains","value":"50%"}],"limit":3}
            """, [items]);
        Assert.NotNull(query);
        Assert.Equal(["name", "area"], query.Fields);
        Assert.Equal("50%", query.Filters[1].Value);
        Assert.Equal(3, query.Limit);
    }

    [Fact]
    public void Empty_projection_lists_the_first_five_fields_and_count_uses_the_same_filters()
    {
        const string input = """{"entity":"items","operation":"list","fields":[],"filters":[],"limit":5}""";
        Assert.Equal(items.Fields, AssistantQuery.Parse(input, [items])!.Fields);
        Assert.True(AssistantQuery.Parse(input.Replace("list", "count", StringComparison.Ordinal), [items])!.Count);
    }

    [Theory]
    [InlineData("""{"entity":"items","operation":"list","fields":["private"],"filters":[],"limit":5}""")]
    [InlineData("""{"entity":"other","operation":"list","fields":[],"filters":[],"limit":5}""")]
    [InlineData("""{"entity":"items","operation":"list","fields":[],"filters":[],"limit":5000}""")]
    [InlineData("""{"entity":"items","operation":"count","fields":[],"filters":[],"limit":1,"sql":"other"}""")]
    [InlineData("""{"entity":"items","operation":"list","fields":[],"filters":[{"field":"private","op":"eq","value":"x"}],"limit":2}""")]
    [InlineData("""{"entity":"items","operation":"list","fields":[],"filters":[null],"limit":2}""")]
    [InlineData("""{"entity":"items","operation":"list","fields":[],"filters":[],"limit":1,"limit":2}""")]
    public void Rejects_unknown_or_ambiguous_arguments(string input) => Assert.Null(AssistantQuery.Parse(input, [items]));
}
