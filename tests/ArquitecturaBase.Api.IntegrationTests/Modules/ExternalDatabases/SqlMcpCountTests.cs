using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class SqlMcpCountTests
{
    [Fact]
    public void Discovery_and_rows_preserve_the_projection_and_page_boundary()
    {
        var source = new SqlMcpCatalog
        {
            Enabled = true, ConnectionId = Guid.NewGuid(), Schema = "dbo", Entities = new() { ["People"] = "Id,Area" },
            Label = "Test", Description = "Published rows"
        };
        var describe = source.Query("describe_entities", "{}")!;
        var metadata = SqlMcpCounter.ReadPage("""{"status":"success","entities":[{"name":"People","fields":["Secret"]}]}""", source, describe);
        Assert.Equal("Id,Area", Assert.Single(metadata!.Rows)["People"]);
        var read = source.Query("read_records", """{"entity":"People","select":"Id","first":1}""")!;
        Assert.Null(SqlMcpCounter.ReadPage("""{"status":"success","entity":"People","result":{"value":[{"Secret":1}]}}""", source, read));
        Assert.Null(SqlMcpCounter.ReadPage("""{"status":"success","entity":"People","result":{"value":[{"Id":1},{"Id":2}]}}""", source, read));
        var first = SqlMcpCounter.ReadPage("""{"status":"success","entity":"People","result":{"value":[{"Id":1}],"after":"cursor"}}""", source, read);
        Assert.False(first!.Complete);
        Assert.Equal("1", Assert.Single(first.Rows)["Id"]);
        var grouped = source.Query("aggregate_records", """{"entity":"People","function":"count","groupby":["Area"]}""")!;
        Assert.Null(SqlMcpCounter.ReadPage("""{"status":"success","entity":"People","result":{"items":[{"count":5}],"hasNextPage":false}}""", source, grouped));
        var page = SqlMcpCounter.ReadPage("""{"status":"success","entity":"People","result":{"items":[{"Area":7,"count":5}],"hasNextPage":true}}""", source, grouped);
        Assert.False(page!.Complete);
        Assert.Equal("5", Assert.Single(page.Rows)["count"]);
    }

    [Theory]
    [InlineData("""{"entity":"Published","status":"success","result":[{"count":0}]}""", 0L)]
    [InlineData("""{"entity":"Published","status":"success","result":[{"count":20}]}""", 20L)]
    [InlineData("""{"entity":"Published","status":"error","result":[{"count":0}]}""", null)]
    [InlineData("""{"entity":"Published","status":"success","result":[{"count":0}],"next":"page"}""", null)]
    [InlineData("""{"entity":"Published","status":"success","result":[{"count":-1}]}""", null)]
    [InlineData("""{"entity":"Published","status":"success","result":[{"count":1},{"count":2}]}""", null)]
    [InlineData("""{"entity":"Published","status":"success","result":[{"count":"5"}]}""", null)]
    [InlineData("""{"entity":"Other","status":"success","result":[{"count":0}]}""", null)]
    public void Only_a_single_complete_count_is_evidence(string body, long? expected) =>
        Assert.Equal(expected, SqlMcpCounter.ReadCount(body));
}
