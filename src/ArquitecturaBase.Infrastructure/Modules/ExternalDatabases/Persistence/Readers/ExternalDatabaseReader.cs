using System.Linq.Expressions;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Persistence.Readers;

internal sealed class ExternalDatabaseReader(ApplicationDbContext database) : IExternalDatabaseReader
{
    private static readonly Expression<Func<ExternalDatabaseConnection, ExternalDatabaseConnectionResponse>> projection =
        connection => new ExternalDatabaseConnectionResponse(connection.Id, connection.Code, connection.Name,
            connection.Target.Host, connection.Target.Port, connection.Target.DatabaseName, connection.Target.SqlUserName,
            connection.Target.TlsMode, connection.Target.HostNameInCertificate,
            connection.ServerCertificate == null ? null : new ExternalDatabaseServerCertificateResponse(
                connection.ServerCertificate.Subject, connection.ServerCertificate.Thumbprint, connection.ServerCertificate.NotAfterUtc),
            connection.Target.CommandTimeoutSeconds,
            connection.IsEnabled, connection.LastTestedAtUtc, connection.LastTestStatus, connection.LastTestLatencyMs,
            connection.LastTestErrorCode, connection.Revision);

    private static readonly Dictionary<string, Expression<Func<ExternalDatabaseConnection, object?>>> sortFields = new()
    {
        ["code"] = connection => connection.Code,
        ["name"] = connection => connection.Name,
        ["destination"] = connection => new { connection.Target.Host, connection.Target.Port },
        ["databaseName"] = connection => connection.Target.DatabaseName,
        ["isEnabled"] = connection => connection.IsEnabled,
        ["lastTestStatus"] = connection => connection.LastTestStatus,
        ["lastTestedAtUtc"] = connection => connection.LastTestedAtUtc,
    };

    public Task<ExternalDatabaseConnectionResponse?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        database.Set<ExternalDatabaseConnection>().AsNoTracking().Where(connection => connection.Id == id)
            .Select(projection).SingleOrDefaultAsync(cancellationToken);

    public Task<ExternalDatabaseConnectionResponse?> FindByCodeAsync(string code, CancellationToken cancellationToken) =>
        database.Set<ExternalDatabaseConnection>().AsNoTracking().Where(connection => connection.Code == code)
            .Select(projection).SingleOrDefaultAsync(cancellationToken);

    public Task<ExternalDatabaseTestRow?> FindTestRowAsync(Guid id, CancellationToken cancellationToken) =>
        database.Set<ExternalDatabaseConnection>().AsNoTracking().Where(connection => connection.Id == id)
            .Select(connection => new ExternalDatabaseTestRow(connection.Id, connection.Target, connection.ServerCertificate,
                connection.Password, connection.Revision))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<PagedResult<ExternalDatabaseConnectionResponse>> ListAsync(ListExternalDatabasesRequest request,
        CancellationToken cancellationToken)
    {
        var query = database.Set<ExternalDatabaseConnection>().AsNoTracking();
        query = request.Status switch
        {
            "active" => query.Where(connection => connection.IsEnabled),
            "paused" => query.Where(connection => !connection.IsEnabled),
            "failed" => query.Where(connection => connection.LastTestStatus == ExternalDatabaseTestStatus.Failed),
            _ => query,
        };

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            var pattern = "%" + search.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(connection => EF.Functions.ILike(connection.Name, pattern, "\\") ||
                EF.Functions.ILike(connection.Code, pattern, "\\") ||
                EF.Functions.ILike(connection.Target.Host, pattern, "\\") ||
                EF.Functions.ILike(connection.Target.DatabaseName, pattern, "\\"));
        }

        return query.ApplySort(SortDescriptor.Parse(request.Sort), sortFields, new SortDescriptor("name", Descending: false),
                connection => connection.Id)
            .Select(projection).ToPagedResultAsync(request, cancellationToken);
    }
}
