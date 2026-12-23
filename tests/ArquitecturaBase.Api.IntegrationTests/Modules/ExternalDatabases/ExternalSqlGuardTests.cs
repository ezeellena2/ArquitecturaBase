using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class ExternalSqlGuardTests
{
    [Theory]
    [InlineData("SELECT Code FROM dbo.Docks", true)]
    [InlineData("WITH d AS (SELECT Code FROM dbo.Docks WITH (NOLOCK) WHERE Code = @code) SELECT Code FROM d ORDER BY Code;", true)]
    [InlineData("SELECT Code INTO dbo.Copy FROM dbo.Docks", false)]
    [InlineData("SELECT 1; SELECT 2", false)]
    [InlineData("DELETE dbo.Docks", false)]
    [InlineData("UPDATE dbo.Docks SET Code = 'x'", false)]
    [InlineData("EXEC dbo.Close", false)]
    [InlineData("SELECT Code FROM", false)]
    [InlineData("", false)]
    public void The_query_of_a_module_is_one_read(string sql, bool expected) => Assert.Equal(expected, ExternalSqlGuard.IsOneRead(sql));

    private static readonly HashSet<string> described = new(StringComparer.Ordinal) { "dbo.Orders", "dbo.Items" };

    [Fact]
    public void Large_metadata_is_bounded_before_allowing_tables_in_a_query()
    {
        var state = new ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations.ExternalQueryState();
        var fields = Enumerable.Repeat(new string('ñ', 120), 251).ToList();
        var result = SqlClientExternalQuerySession.Descriptions(new(StringComparer.Ordinal)
            { ["dbo.Orders"] = fields, ["dbo.Items"] = ["Id int"] }, state);
        Assert.True(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(result).Length <= 14000);
        Assert.Contains("partial", result[0], StringComparison.Ordinal);
        Assert.DoesNotContain("dbo.Items", state.Described);
    }

    [Fact]
    public void Descriptions_can_reach_columns_past_the_first_page()
    {
        var state = new ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations.ExternalQueryState();
        var columns = Enumerable.Range(1, 800).Select(i => $"Column{i} nvarchar").ToList();
        Dictionary<string, List<string>> entries = new() { ["dbo.Orders"] = columns };
        var first = SqlClientExternalQuerySession.Descriptions(entries, state);
        Assert.Contains("Column251 ", first[0], StringComparison.Ordinal);
        var next = SqlClientExternalQuerySession.Descriptions(entries, state);
        Assert.Contains("Column800 ", next[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SELECT TOP 10 Id FROM dbo.Orders")]
    [InlineData("SELECT CASE WHEN Id > 1 THEN 'Activo' ELSE 'Inactivo' END AS Estado FROM dbo.Orders")]
    [InlineData("SELECT CONCAT(Id, ', ', Id) AS [Código / número] FROM dbo.Orders")]
    [InlineData("SELECT COUNT(*) AS [Total 2025 2026] FROM dbo.Orders")]
    [InlineData("SELECT SUM(Price) AS [Importe ($)] FROM dbo.Items")]
    [InlineData("SELECT COUNT(*) FROM [dbo].[Items]")]
    [InlineData("SELECT COUNT_BIG(1) AS [Total pedidos] FROM dbo.Orders")]
    [InlineData("SELECT SUM(CASE WHEN Price > 0 THEN 1 ELSE 0 END) FROM dbo.Items")]
    [InlineData("SELECT IIF(Price > 0, Price, 0) AS Total FROM dbo.Items")]
    [InlineData("SELECT COUNT(*) FROM (SELECT Id FROM dbo.Orders) t")]
    [InlineData("SELECT CAST(SUM(Price) AS decimal(18,2)) FROM dbo.Items WHERE Created >= DATEADD(day,-1,GETDATE())")]
    [InlineData("WITH totals AS (SELECT OrderId, SUM(Price) total FROM dbo.Items GROUP BY OrderId) SELECT o.Id,t.total FROM dbo.Orders o JOIN totals t ON o.Id=t.OrderId")]
    [InlineData("SELECT CONCAT(Id, 'https://example.org') AS [URL 2025/2026] FROM dbo.Orders")]
    [InlineData("SELECT FORMAT(Price, 'N2') AS [Importe $] FROM dbo.Items")]
    [InlineData("SELECT CASE WHEN Id IS NULL THEN 123 ELSE 456 END AS Categoria FROM dbo.Orders")]
    public void Allows_a_single_read_of_described_objects(string sql) =>
        Assert.True(ExternalSqlGuard.Allows(sql, described));

    [Fact]
    public void A_long_read_is_valid_regardless_of_its_text_length() =>
        Assert.True(ExternalSqlGuard.Allows("SELECT " + new string(' ', 6500) + "Id FROM dbo.Orders", described));

    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("SELECT * INTO copy FROM dbo.Orders")]
    [InlineData("DELETE FROM dbo.Orders")]
    [InlineData("SELECT * FROM dbo.Orders; DROP TABLE dbo.Orders")]
    [InlineData("SELECT * FROM dbo.Orders; EXEC sp_who")]
    [InlineData("SELECT * FROM other.dbo.Orders")]
    [InlineData("SELECT * FROM sys.tables")]
    [InlineData("SELECT * FROM dbo.Unlisted")]
    [InlineData("WITH totals AS (SELECT * FROM dbo.Unlisted) SELECT * FROM dbo.Orders JOIN totals ON 1 = 1")]
    [InlineData("WITH totals AS (SELECT * FROM unlisted), unlisted AS (SELECT * FROM dbo.Items) SELECT * FROM totals")]
    [InlineData("SELECT * FROM [dbo.Orders]")]
    [InlineData("SELECT * FROM dbo.Orders WITH (UPDLOCK)")]
    [InlineData("SELECT NEXT VALUE FOR dbo.seq FROM dbo.Orders")]
    [InlineData("SELECT * FROM dbo.Orders OPTION (MAXDOP 8)")]
    [InlineData("SELECT * FROM dbo.Orders FOR XML AUTO")]
    [InlineData("SELECT * FROM dbo.Orders, OPENROWSET(BULK 'file', SINGLE_CLOB) x")]
    [InlineData("SELECT * FROM dbo.Orders, dbo.Other() x")]
    [InlineData("SELECT dbo.Other(Id) FROM dbo.Orders")]
    [InlineData("SELECT * FROM dbo.Orders WHERE EXISTS (SELECT 1 FROM sys.objects)")]
    [InlineData("SELECT @@VERSION FROM dbo.Orders")]
    [InlineData("SELECT SYSTEM_USER FROM dbo.Orders")]
    [InlineData("SELECT * FROM dbo.Orders CROSS JOIN OPENQUERY([other], 'select 1') a")]
    [InlineData("SELECT * FROM dbo.Orders WHERE Id IN (SELECT Id FROM other.dbo.Orders)")]
    [InlineData("SELECT * FROM dbo.Orders\0; SELECT 1")]
    public void Rejects_writes_other_sources_and_unsafe_expressions(string sql) =>
        Assert.False(ExternalSqlGuard.Allows(sql, described));
}
