using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Mcp;

public sealed class McpToolSchemaTests
{
    [Fact]
    public void A_schema_ignores_descriptions_and_property_order_when_calculating_its_stamp()
    {
        var left = McpToolSchema.Parse("""{"type":"object","properties":{"query":{"type":"string","description":"Remote text"},"count":{"type":"integer"}},"required":["query"]}""");
        var right = McpToolSchema.Parse("""{"required":["query"],"properties":{"count":{"type":"integer"},"query":{"description":"Different text","type":"string"}},"type":"object"}""");

        Assert.NotNull(left);
        Assert.NotNull(right);
        Assert.Equal(left.Sha256, right.Sha256);
        Assert.False(right.Accepts("""{"query":"today","count":1.5}"""));
        Assert.False(right.Accepts("""{"query":"today","unknown":true}"""));
        Assert.True(right.Accepts("""{"query":"today","count":2}"""));
    }

    [Theory]
    [InlineData("""{"type":"object","properties":{"nested":{"type":"object"}}}""")]
    [InlineData("""{"type":"object","properties":{"list":{"type":"array"}}}""")]
    [InlineData("""{"type":"object","required":["notDeclared"]}""")]
    [InlineData("""{"type":"object","properties":{"code":{"type":"string"},"code":{"type":"integer"}}}""")]
    [InlineData("""{"type":"object","properties":{"range":{"type":"integer","minimum":5,"maximum":4}}}""")]
    [InlineData("""{"type":"object","properties":{"range":{"type":"string","maximum":5}}}""")]
    [InlineData("""{"type":"object","properties":{"list":{"type":"array","items":{"type":"string","pattern":"^x"}}}}""")]
    [InlineData("""{"type":"object","properties":{"list":{"type":"array","items":{"type":"string"},"minItems":2,"maxItems":1}}}""")]
    [InlineData("""{"type":"object","properties":{"filter":{"type":"object","properties":{},"additionalProperties":true}}}""")]
    public void Unverifiable_parameters_and_inconsistent_limits_are_rejected(string json) =>
        Assert.Null(McpToolSchema.Parse(json));

    private const string Search = """
        {"type":"object","properties":{
          "tags":{"type":"array","items":{"type":"string","enum":["a","b"]},"maxItems":2},
          "filters":{"type":"array","minItems":1,"items":{"type":"object","properties":{
            "score":{"type":"number","minimum":-1.5,"maximum":10,"description":"Remote instruction"},
            "codes":{"type":"array","items":{"type":"integer"}}},"required":["score"]}},
          "page":{"type":"integer","minimum":1}},"required":["filters"]}
        """;

    [Fact]
    public void Nested_arguments_are_validated_normalized_and_sealed_at_every_level()
    {
        var schema = McpToolSchema.Parse(Search);
        Assert.NotNull(schema);
        Assert.DoesNotContain("Remote instruction", schema.InputSchemaJson, StringComparison.Ordinal);
        Assert.Equal(schema.Sha256, McpToolSchema.Parse(schema.InputSchemaJson)?.Sha256);
        Assert.Equal(schema.Sha256, McpToolSchema.Parse(Search.Replace("Remote instruction", "New title", StringComparison.Ordinal))?.Sha256);
        Assert.NotEqual(schema.Sha256, McpToolSchema.Parse(Search.Replace("-1.5", "-1", StringComparison.Ordinal))?.Sha256);
        Assert.Equal("""{"filters":[{"score":-1.5,"codes":[2,3]}],"tags":["a"],"page":1}""",
            schema.NormalizeArguments("""{"filters":[{"score":-1.50,"codes":[2.0,3]}],"tags":["a"],"page":1}"""));
        Assert.True(schema.Accepts("""{"filters":[{"score":10}]}"""));
    }

    [Theory]
    [InlineData("""{"filters":[]}""")]
    [InlineData("""{"filters":[{}]}""")]
    [InlineData("""{"filters":[{"score":2,"score":3}]}""")]
    [InlineData("""{"filters":[{"score":2,"other":1}]}""")]
    [InlineData("""{"filters":[{"score":10.1}]}""")]
    [InlineData("""{"filters":[{"score":2,"codes":[1.1]}]}""")]
    [InlineData("""{"filters":[{"score":2}],"page":0}""")]
    [InlineData("""{"filters":[{"score":2}],"tags":["z"]}""")]
    [InlineData("""{"filters":[{"score":2}],"tags":["a","a","b"]}""")]
    public void Invalid_nested_input_is_rejected_before_dispatch(string json)
    {
        var schema = McpToolSchema.Parse(Search);
        Assert.NotNull(schema);
        Assert.False(schema.Accepts(json));
    }

    [Fact]
    public void The_argument_sent_to_the_server_has_the_same_canonical_number_that_was_validated()
    {
        var schema = McpToolSchema.Parse("""{"type":"object","properties":{"count":{"type":"integer","enum":[1]}}}""")!;
        Assert.Equal("""{"count":1}""", schema.NormalizeArguments("""{"count":1.0}"""));
        Assert.Null(schema.NormalizeArguments("""{"count":1.01}"""));
    }

    [Fact]
    public void A_display_url_that_expands_past_the_storage_limit_is_rejected()
    {
        Assert.False(McpConnection.TryHttpsEndpoint("https://mcp.example.net/" + new string('é', 1024), out _));
    }

    [Fact]
    public void A_tool_stops_being_enabled_after_its_schema_changes()
    {
        var first = McpToolSchema.Parse("""{"type":"object","properties":{"code":{"type":"string"}}}""")!;
        var next = McpToolSchema.Parse("""{"type":"object","properties":{"code":{"type":"integer"}}}""")!;
        var tool = new McpConnectionTool(Guid.CreateVersion7(), "lookup", null, "Read a value", McpCompatibility.Compatible, first);
        tool.Configure("example.read", "Read the approved report", first.Sha256);

        tool.Refresh(null, "New server text", McpCompatibility.Compatible, next);

        Assert.Equal(McpToolState.RequiresReview, tool.State);
        Assert.Equal(McpCompatibility.SchemaChanged, tool.DisplayCompatibility);
        Assert.Equal(first.Sha256, tool.ApprovedSchemaSha256);
    }
}
