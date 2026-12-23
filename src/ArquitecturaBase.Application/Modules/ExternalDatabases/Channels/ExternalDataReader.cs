using System.Data;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;

internal sealed class ExternalDataReader(IExternalDatabaseReader connections, IExternalDatabaseVerificationService verification,
    IExternalDataSession session, TimeProvider clock) : IExternalDataReader
{
    public async Task<Result<IReadOnlyList<T>>> ListAsync<T>(string connection, ExternalDataQuery query, Func<IDataRecord, T> map,
        CancellationToken cancellationToken)
    {
        var verified = await FindVerifiedAsync(connection, cancellationToken);
        return verified.IsFailure ? verified.Error : await session.ListAsync(verified.Value, query, map, cancellationToken);
    }

    private async Task<Result<ExternalDatabaseTestRow>> FindVerifiedAsync(string code, CancellationToken cancellationToken)
    {
        var row = await connections.FindByCodeAsync(code, cancellationToken);
        if (row is not null && !IsReadable(row) && CanBeTestedAgain(row))
        {
            // Another read may have renewed it first. Its own check, if it fails, stops it even if the other one passed.
            var tested = await verification.TestAsync(row.Id, cancellationToken, row.Revision);
            if (tested.IsFailure && tested.Error != ExternalDatabaseErrors.RevisionConflict) return ExternalDataErrors.Unavailable;
            row = tested.IsSuccess ? tested.Value : await connections.FindByCodeAsync(code, cancellationToken);
        }

        if (row is null || !IsReadable(row)) return WasDown(row) ? ExternalDataErrors.Unavailable : ExternalDataErrors.NotReady;
        return await connections.FindTestRowAsync(row.Id, cancellationToken) is { } snapshot && snapshot.Revision == row.Revision
            ? snapshot
            : ExternalDataErrors.Unavailable;
    }

    private bool IsReadable(ExternalDatabaseConnectionResponse row) =>
        ExternalDatabaseConnection.IsReadable(row.IsEnabled, row.LastTestStatus, row.LastTestedAtUtc, clock.GetUtcNow().UtcDateTime);

    /// <summary>
    /// The proof lasts a day, so whoever reads renews it, also after the server was down. A connection that was rejected waits for an
    /// administrator: trying a wrong password again and again could lock the account of SQL Server.
    /// </summary>
    private static bool CanBeTestedAgain(ExternalDatabaseConnectionResponse row) =>
        row.IsEnabled && (row.LastTestStatus == ExternalDatabaseTestStatus.Succeeded || WasDown(row));

    private static bool WasDown(ExternalDatabaseConnectionResponse? row) =>
        row is { IsEnabled: true, LastTestStatus: ExternalDatabaseTestStatus.Failed } && row.LastTestErrorCode == ExternalDatabaseErrors.Unavailable.Code;
}
