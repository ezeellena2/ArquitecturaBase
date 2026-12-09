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

/// <summary>
/// La prueba llama a ARCA con la prueba de cada familia, fuera de toda transacción, y guarda después en una transacción
/// corta, sólo si el certificado probado sigue siendo el que corresponde. Una renovación en rojo no cambia nada: el
/// certificado activo sigue andando.
/// </summary>
internal sealed class ArcaConnectionTestService(ArcaConnectionTestRecorder recorder, IArcaConnectionReader reader,
    ArcaServiceCatalogPolicy catalog, IArcaAccessTicketProvider tickets, ArcaConnectionPolicy policy, IUnitOfWork unitOfWork,
    TimeProvider timeProvider, ILogger<ArcaConnectionTestService> logger) : IArcaConnectionTestService
{
    public Task<Result<ArcaTestResponse>> TestAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<ArcaTestResponse>>(logger, "TestArcaConnection", async () =>
        {
            if (await reader.FindAsync(cancellationToken) is not { } connection) return ArcaConnectionErrors.NotConnected;
            var renewal = await reader.FindSigningCertificateAsync(ArcaCertificateRole.Pending, cancellationToken);
            if ((renewal ?? await reader.FindSigningCertificateAsync(ArcaCertificateRole.Active, cancellationToken)) is not { } tested)
                return ArcaConnectionErrors.CertificateNotLoaded;
            // B4: an expired certificate is not tested against ARCA: the connection follows it and the answer says so.
            var expired = renewal is null && tested.NotAfterUtc <= timeProvider.GetUtcNow().UtcDateTime;
            List<ArcaServiceCheckResponse> checks = [];
            var passed = false;
            if (!expired)
            {
                // En modo delegación, la prueba es la detección: un servicio delegado cuyo ticket no incluye a la empresa queda
                // «sin delegar» (ADR 0027).
                var context = new ArcaServiceContext(tested.ToRef(catalog.DelegatedCodes), tickets);
                foreach (var (service, family) in catalog.Chosen(connection.EnabledServices))
                    checks.Add(await family.CheckAsync(service, context, cancellationToken));
                passed = checks.All(check => check.Status == ArcaServiceCheckStatus.Ready);
                if (renewal is not null && !passed) return new ArcaTestResponse(checks, await ResponseAsync(cancellationToken));
            }

            List<ArcaTicketKeyRow> discarded = [];
            var saved = await unitOfWork.ExecuteInTransactionAsync(token => expired ? recorder.ExpireAsync(tested, token)
                : recorder.RecordAsync(tested, connection.EnabledServices, renewal is not null, passed, discarded, token), CommitPolicy.OnSuccess, cancellationToken);
            if (saved.IsFailure) return saved.Error;
            if (discarded.Count > 0) await recorder.InvalidateTicketsAsync(discarded);
            return expired ? ArcaConnectionErrors.CertificateExpired : new ArcaTestResponse(checks, await ResponseAsync(cancellationToken));
        });

    private async Task<ArcaConnectionResponse> ResponseAsync(CancellationToken cancellationToken) =>
        policy.Describe(await reader.FindAsync(cancellationToken), timeProvider.GetUtcNow().UtcDateTime);
}
