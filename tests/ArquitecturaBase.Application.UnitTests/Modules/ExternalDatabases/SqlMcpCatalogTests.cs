using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

namespace ArquitecturaBase.Application.UnitTests.Modules.ExternalDatabases;

public sealed class SqlMcpCatalogTests
{
    private static SqlMcpCatalog Catalog() => new()
    {
        Enabled = true, ConnectionId = Guid.CreateVersion7(), Schema = "dbo", Table = "People",
        Key = "Id", Label = "People", Description = "Count people by area", Filters = new() { ["Area"] = "RegionId" }
    };

    [Theory]
    [InlineData("""{"field":"Area"}""")]
    [InlineData("""{"value":0}""")]
    [InlineData("""{"field":"Area","value":"1"}""")]
    [InlineData("""{"field":"Area","value":1,"value":2}""")]
    [InlineData("""{"field":"Area","value":1.5}""")]
    [InlineData("""{"field":"Area","value":2147483648}""")]
    [InlineData("""{"field":"RegionId","value":2}""")]
    [InlineData("""{"filter":"Area eq 1"}""")]
    [InlineData("""{"connection":"other"}""")]
    [InlineData("[]")]
    [InlineData("invalid")]
    public void Unknown_or_partial_filters_never_become_totals(string arguments) =>
        Assert.Null(Catalog().Parse(arguments));

    [Fact]
    public void Total_and_zero_have_different_meanings()
    {
        var source = Catalog();
        Assert.True(source.IsValid());
        Assert.Null(source.Parse("{}")!.Value);
        var zero = source.Parse("""{"field":"Area","value":0}""");
        Assert.Equal(0, zero!.Value);
        Assert.Equal("Area", zero.Field);
        Assert.DoesNotContain("RegionId", source.InputSchema);
        var stamp = source.Stamp;
        source.Filters["Area"] = "AreaNew";
        Assert.NotEqual(stamp, source.Stamp);
        source.Filters["Area"] = "Area eq 3";
        Assert.False(source.IsValid());
    }
}
