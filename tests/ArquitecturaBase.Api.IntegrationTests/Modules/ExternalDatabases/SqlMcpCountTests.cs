using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class SqlMcpCountTests
{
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
