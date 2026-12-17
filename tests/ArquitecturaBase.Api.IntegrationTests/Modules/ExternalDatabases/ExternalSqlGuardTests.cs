using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class ExternalSqlGuardTests
{
    private static readonly HashSet<string> described = new(StringComparer.Ordinal) { "dbo.Orders", "dbo.Items" };

    [Theory]
    [InlineData("SELECT TOP 10 Id FROM dbo.Orders")]
    [InlineData("SELECT COUNT(*) FROM [dbo].[Items]")]
    [InlineData("SELECT COUNT(*) FROM (SELECT Id FROM dbo.Orders) t")]
    [InlineData("SELECT CAST(SUM(Price) AS decimal(18,2)) FROM dbo.Items WHERE Created >= DATEADD(day,-1,GETDATE())")]
    [InlineData("WITH totals AS (SELECT OrderId, SUM(Price) total FROM dbo.Items GROUP BY OrderId) SELECT o.Id,t.total FROM dbo.Orders o JOIN totals t ON o.Id=t.OrderId")]
    public void Allows_a_single_read_of_described_objects(string sql) =>
        Assert.True(ExternalSqlGuard.Allows(sql, described));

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
