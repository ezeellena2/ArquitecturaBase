using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Connection;

internal sealed class ArcaConnectionService(IArcaConnectionRepository repository, IArcaConnectionReader reader,
    IArcaCredentialService credentials, ArcaConnectionPolicy policy, ArcaConnectionTicketCacheRevoker ticketCache, IUnitOfWork unitOfWork,
    TimeProvider timeProvider, ILogger<ArcaConnectionService> logger) : IArcaConnectionService
{
    public Task<Result<ArcaConnectionResponse>> GetAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<ArcaConnectionResponse>>(logger, "GetArcaConnection", async () => await ResponseAsync(cancellationToken));

    public Task<Result<ArcaConnectionResponse>> StartCertificateRequestAsync(string cuit, ArcaEnvironment environment, string alias,
        IReadOnlyCollection<string> services, long expectedRevision, ArcaAccessMode mode, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "StartArcaCertificateRequest", async () =>
        {
            if (!ArcaCertificate.IsValidAlias(alias)) return ArcaConnectionErrors.AliasInvalid;
            if (Codes(services) is not { } chosen) return ArcaConnectionErrors.ServiceNotInstalled;
            List<ArcaTicketKeyRow> discarded = [];
            return await SaveAsync(token => StartCoreAsync(cuit, environment, alias, chosen, expectedRevision, mode, discarded, token),
                cancellationToken, discarded);
        });

    public Task<Result<ArcaConnectionResponse>> ReplaceAsync(string cuit, ArcaEnvironment environment, string alias, IReadOnlyCollection<string> services,
        long expectedRevision, ArcaAccessMode mode, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "ReplaceArcaConnection", async () =>
        {
            if (!ArcaCertificate.IsValidAlias(alias)) return ArcaConnectionErrors.AliasInvalid;
            if (Codes(services) is not { } chosen) return ArcaConnectionErrors.ServiceNotInstalled;
            List<ArcaTicketKeyRow> discarded = [];
            // H30: the old connection goes with everything it had, and the new one starts with its request, in one save.
            return await SaveAsync(token => ChangeCoreAsync(expectedRevision, async (connection, ct) =>
            {
                var started = Start(cuit, environment, chosen, mode);
                if (started.IsFailure) return started.Error;
                discarded.AddRange(await ticketCache.ListAsync(connection.Id, certificateId: null, ct));
                repository.Remove(connection);
                repository.Add(started.Value);
                return Request(started.Value, alias);
            }, token), cancellationToken, discarded);
        });

    public Task<Result<ArcaConnectionResponse>> ChooseServicesAsync(IReadOnlyCollection<string> services, long expectedRevision,
        CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "ChooseArcaServices", async () =>
        {
            if (Codes(services) is not { } chosen) return ArcaConnectionErrors.ServiceNotInstalled;
            List<ArcaTicketKeyRow> discarded = [];
            return await SaveAsync(token => ChangeCoreAsync(expectedRevision,
                (connection, ct) => ChooseServicesCoreAsync(connection, chosen, discarded, ct), token), cancellationToken, discarded);
        });

    public Task<Result<ArcaConnectionResponse>> ChangeCertificateNoticeAsync(int days, long expectedRevision, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "ChangeArcaCertificateNotice", async () =>
        {
            if (!ArcaConnection.IsValidCertificateNotice(days)) return ArcaConnectionErrors.CertificateNoticeInvalid;
            return await SaveAsync(token => ChangeCoreAsync(expectedRevision,
                (connection, _) => Task.FromResult(connection.ChangeCertificateNotice(days)), token), cancellationToken);
        });

    public Task<Result<ArcaPendingRequestResponse>> GetPendingRequestAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<ArcaPendingRequestResponse>>(logger, "GetArcaPendingRequest", async () =>
            await reader.FindPendingRequestAsync(cancellationToken) is { } pending
                ? new ArcaPendingRequestResponse(pending.Alias, pending.RequestPem)
                : ArcaConnectionErrors.NoPendingRequest);

    public Task<Result<ArcaConnectionResponse>> CancelRenewalAsync(long expectedRevision, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "CancelArcaRenewal", () =>
        {
            List<ArcaTicketKeyRow> discarded = [];
            return SaveAsync(token => ChangeCoreAsync(expectedRevision, async (connection, ct) =>
            {
                if (await repository.GetCertificateAsync(connection.Id, ArcaCertificateRole.Pending, ct) is not { } pending)
                    return ArcaConnectionErrors.NoPendingRequest;
                await RetireAsync(pending, discarded, ct);
                connection.RequestCancelled();
                return Result.Success();
            }, token), cancellationToken, discarded);
        });

    public Task<Result<ArcaConnectionResponse>> UploadCertificateAsync(string certificatePem, long expectedRevision, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "UploadArcaCertificate", () =>
        {
            List<ArcaTicketKeyRow> discarded = [];
            return SaveAsync(token => ChangeCoreAsync(expectedRevision,
                (connection, ct) => UploadCoreAsync(connection, certificatePem, discarded, ct), token), cancellationToken, discarded);
        });

    private async Task<Result> StartCoreAsync(string cuit, ArcaEnvironment environment, string alias, IReadOnlyCollection<ArcaServiceCode> chosen,
        long expectedRevision, ArcaAccessMode mode, List<ArcaTicketKeyRow> discarded, CancellationToken cancellationToken)
    {
        await repository.LockConnectionAsync(cancellationToken);
        var connection = await repository.GetConnectionAsync(cancellationToken);
        if ((connection?.Revision ?? 0) != expectedRevision) return ArcaConnectionErrors.RevisionConflict;

        if (connection is null)
        {
            var started = Start(cuit, environment, chosen, mode);
            if (started.IsFailure) return started.Error;
            connection = started.Value;
            repository.Add(connection);
        }
        else
        {
            // Una conexión que ya existe pide otro certificado para sí misma: la CUIT, el ambiente y los servicios son los suyos.
            if (await repository.GetCertificateAsync(connection.Id, ArcaCertificateRole.Pending, cancellationToken) is { } previous)
                await RetireAsync(previous, discarded, cancellationToken);
            connection.CertificateRequested();
        }

        return Request(connection, alias);
    }

    private async Task<Result> UploadCoreAsync(ArcaConnection connection, string certificatePem, List<ArcaTicketKeyRow> discarded,
        CancellationToken cancellationToken)
    {
        if (await repository.GetCertificateAsync(connection.Id, ArcaCertificateRole.Pending, cancellationToken) is not { } pending)
            return ArcaConnectionErrors.NoPendingRequest;
        var inspected = credentials.Inspect(connection.Id, pending.Id, pending.ProtectedPrivateKey, certificatePem, connection.SignerCuit,
            connection.Environment, timeProvider.GetUtcNow().UtcDateTime);
        if (inspected.IsFailure) return inspected.Error;

        if (pending.IsLoaded && pending.Thumbprint != inspected.Value.Thumbprint)
            discarded.AddRange(await ticketCache.ListAsync(connection.Id, pending.Id, cancellationToken));
        pending.Load(inspected.Value.CertificatePem, inspected.Value.NotBeforeUtc, inspected.Value.NotAfterUtc, inspected.Value.Thumbprint);
        // En el alta queda activo; en una renovación espera la prueba, que lo promueve si sale en verde.
        if (await repository.GetCertificateAsync(connection.Id, ArcaCertificateRole.Active, cancellationToken) is null) pending.Promote();
        connection.CertificateLoaded();
        return Result.Success();
    }

    private async Task<Result> ChooseServicesCoreAsync(ArcaConnection connection, IReadOnlyCollection<ArcaServiceCode> chosen,
        List<ArcaTicketKeyRow> discarded, CancellationToken cancellationToken)
    {
        var affected = connection.EnabledServices.ToHashSet(StringComparer.Ordinal);
        var changed = policy.ChooseServices(connection, chosen);
        if (changed.IsFailure) return changed;
        affected.SymmetricExceptWith(connection.EnabledServices);
        if (affected.Count != 0)
        {
            var tickets = await ticketCache.ListAsync(connection.Id, certificateId: null, cancellationToken);
            discarded.AddRange(tickets.Where(ticket => affected.Contains(ticket.ServiceCode)));
        }
        return changed;
    }

    private async Task RetireAsync(ArcaCertificate certificate, List<ArcaTicketKeyRow> discarded, CancellationToken cancellationToken)
    {
        discarded.AddRange(await ticketCache.ListAsync(certificate.ConnectionId, certificate.Id, cancellationToken));
        repository.Remove(certificate);
    }

    // The key and the certificate request of the connection, pending until its certificate is uploaded.
    private Result Request(ArcaConnection connection, string alias)
    {
        var certificateId = Guid.CreateVersion7();
        var request = credentials.CreateRequest(connection.Id, certificateId, connection.SignerCuit, alias);
        var certificate = ArcaCertificate.Request(certificateId, connection.Id, alias, request.RequestPem, request.ProtectedPrivateKey);
        if (certificate.IsFailure) return certificate.Error;
        repository.Add(certificate.Value);
        return Result.Success();
    }

    private Result<ArcaConnection> Start(string cuit, ArcaEnvironment environment, IReadOnlyCollection<ArcaServiceCode> chosen, ArcaAccessMode mode)
    {
        // H15: the revision starts at the instant of the alta, so a screen of a connection that someone disconnected never matches
        // the one started after it, even at the same step: every write compares the connection it read.
        return policy.Start(cuit, environment, chosen, mode, timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
    }

    private async Task<Result> ChangeCoreAsync(long expectedRevision, Func<ArcaConnection, CancellationToken, Task<Result>> change,
        CancellationToken cancellationToken)
    {
        await repository.LockConnectionAsync(cancellationToken);
        if (await repository.GetConnectionAsync(cancellationToken) is not { } connection) return ArcaConnectionErrors.NotConnected;
        if (connection.Revision != expectedRevision) return ArcaConnectionErrors.RevisionConflict;
        return await change(connection, cancellationToken);
    }

    private async Task<Result<ArcaConnectionResponse>> SaveAsync(Func<CancellationToken, Task<Result>> work, CancellationToken cancellationToken,
        IReadOnlyCollection<ArcaTicketKeyRow>? discarded = null)
    {
        var saved = await unitOfWork.ExecuteInTransactionAsync(work, CommitPolicy.OnSuccess, cancellationToken);
        if (saved.IsFailure) return saved.Error;
        if (discarded is { Count: > 0 }) await ticketCache.InvalidateAsync(discarded);
        return await ResponseAsync(cancellationToken);
    }

    private async Task<ArcaConnectionResponse> ResponseAsync(CancellationToken cancellationToken) =>
        policy.Describe(await reader.FindAsync(cancellationToken), timeProvider.GetUtcNow().UtcDateTime);

    /// <summary>Los códigos pedidos; null si alguno no es un código de servicio válido.</summary>
    private static ArcaServiceCode[]? Codes(IReadOnlyCollection<string> services)
    {
        var codes = services.Select(ArcaServiceCode.Create).ToArray();
        return codes.All(code => code is not null) ? [.. codes.Select(code => code!.Value)] : null;
    }
}
