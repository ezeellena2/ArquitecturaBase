using System.Reflection;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed class FormCatalogUsageQueryTests
{
    [Fact]
    public void Catalog_usage_reads_distinct_definitions_from_active_reference_rows()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=localhost;Database=not-opened;Username=test;Password=test").Options);
        var reader = new FormCatalogReader(db);
        var catalogId = Guid.NewGuid();
        var method = typeof(FormCatalogReader).GetMethod("ActiveDefinitions", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);
        var query = Assert.IsAssignableFrom<IQueryable<Guid>>(method.Invoke(reader, [catalogId]));

        var sql = query.ToQueryString();
        var statement = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];

        Assert.Contains("SELECT DISTINCT COALESCE(", statement, StringComparison.Ordinal);
        Assert.Contains("\"SubTargetId\"", statement, StringComparison.Ordinal);
        Assert.Contains("\"TargetId\"", statement, StringComparison.Ordinal);
        Assert.Contains("FROM \"BusinessFormCatalogReferences\"", statement, StringComparison.Ordinal);
        Assert.Contains("\"CatalogId\" = @", statement, StringComparison.Ordinal);
        Assert.Contains("\"CountsAsActiveUsage\"", statement, StringComparison.Ordinal);
        Assert.DoesNotContain("SchemaJson", statement, StringComparison.Ordinal);
        Assert.DoesNotContain("DeactivatedAtUtc", statement, StringComparison.Ordinal);
        Assert.Contains(catalogId.ToString("D"), sql, StringComparison.Ordinal);
    }
}
