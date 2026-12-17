using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class ExternalSqlGuardTests
{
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

    [Theory]
    [InlineData("SELECT TOP 10 Id FROM dbo.Orders")]
    [InlineData("SELECT COUNT(*) FROM [dbo].[Items]")]
    [InlineData("SELECT COUNT_BIG(1) AS [Total pedidos] FROM dbo.Orders")]
    [InlineData("SELECT SUM(CASE WHEN Price > 0 THEN 1 ELSE 0 END) FROM dbo.Items")]
    [InlineData("SELECT IIF(Price > 0, Price, 0) AS Total FROM dbo.Items")]
    [InlineData("SELECT COUNT(*) FROM (SELECT Id FROM dbo.Orders) t")]
    [InlineData("SELECT CAST(SUM(Price) AS decimal(18,2)) FROM dbo.Items WHERE Created >= DATEADD(day,-1,GETDATE())")]
    [InlineData("WITH totals AS (SELECT OrderId, SUM(Price) total FROM dbo.Items GROUP BY OrderId) SELECT o.Id,t.total FROM dbo.Orders o JOIN totals t ON o.Id=t.OrderId")]
    public void Allows_a_single_read_of_described_objects(string sql) =>
        Assert.True(ExternalSqlGuard.Allows(sql, described));

    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("SELECT TOP 1 5500000 AS Total FROM dbo.Orders")]
    [InlineData("SELECT CASE WHEN Id IS NULL THEN 5500000 ELSE 5500000 END AS Total FROM dbo.Orders")]
    [InlineData("SELECT IIF(COUNT(*) > 0, 1144445555, 1144445555) AS Tel FROM dbo.Orders")]
    [InlineData("SELECT CASE Id WHEN 5 THEN 5500000 ELSE 0 END AS Total FROM dbo.Orders")]
    [InlineData("SELECT TOP 1 'https://example.org' AS Contacto FROM dbo.Orders")]
    [InlineData("SELECT CONCAT(Id, 'https://example.org') FROM dbo.Orders")]
    [InlineData("SELECT Id AS [https://example.org] FROM dbo.Orders")]
    [InlineData("SELECT COUNT(*) AS [Llamá al 1144445555] FROM dbo.Orders")]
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
