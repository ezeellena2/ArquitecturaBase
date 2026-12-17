using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Mcp;

public sealed class McpToolSchemaTests
{
    [Theory]
    [InlineData("""{"type":"object","properties":{"entities":{"type":"array","items":{"type":"string"}}}}""")]
    [InlineData("""{"type":"object","properties":{"orderby":{"type":"array","items":{"type":"string"}}}}""")]
    [InlineData("""{"type":"object","properties":{"groupby":{"type":"array"},"having":{"type":"object"}}}""")]
    public void Sql_mcp_native_parameters_are_outside_the_flat_contract(string schema) =>
        Assert.Null(McpToolSchema.Parse(schema));

    [Fact]
    public void The_flat_count_contract_allows_integer_filters_without_accepting_raw_expressions()
    {
        var schema = McpToolSchema.Parse("""
            {
              "type":"object",
              "properties":{
                "entity":{"type":"string","enum":["Clientes"]},
                "operation":{"type":"string","enum":["count"]},
                "field":{"type":"string","enum":["Zona","Vendedor"]},
                "value":{"type":"integer"}
              },
              "required":["entity","operation"],
              "additionalProperties":false
            }
            """);

        Assert.NotNull(schema);
        Assert.True(schema.Accepts("""{"entity":"Clientes","operation":"count"}"""));
        Assert.True(schema.Accepts("""{"entity":"Clientes","operation":"count","field":"Zona","value":0}"""));
        Assert.False(schema.Accepts("""{"entity":"Clientes","operation":"count","filter":"Zona eq 3"}"""));
        Assert.False(schema.Accepts("""{"entity":"Clientes","operation":"count","field":"Privado","value":1}"""));
        Assert.False(schema.Accepts("""{"entity":"Clientes","operation":"count","field":"Zona","value":"1"}"""));
    }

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
    [InlineData("""{"type":"object","properties":{"range":{"type":"integer","maximum":5}}}""")]
    public void Only_closed_scalar_parameters_with_supported_constraints_are_accepted(string json) =>
        Assert.Null(McpToolSchema.Parse(json));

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
