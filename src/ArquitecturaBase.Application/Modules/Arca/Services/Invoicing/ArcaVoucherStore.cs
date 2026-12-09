using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Modules.Arca.Invoicing;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Invoicing;

/// <summary>
/// Cada paso de una emisión en su transacción corta, con el lock de la conexión (ADR 0028). Reservar toma la secuencia con un
/// fence nuevo; los demás pasos exigen esa reserva y la sueltan al terminar, salvo el que deja el comprobante listo para
/// mandarse (con su número guardado o para reenviarlo con el mismo).
/// </summary>
internal sealed class ArcaVoucherStore(IArcaConnectionRepository connections, IArcaConnectionReader connectionReader, IArcaVoucherRepository vouchers,
    IUnitOfWork unitOfWork, TimeProvider timeProvider) : IArcaVoucherStore
{
    private const string Wsfe = "wsfe";

    public async Task<ArcaVoucherWorkResponse?> ReserveAsync(ArcaVoucherSequenceRow sequence, Guid owner, TimeSpan lease, CancellationToken cancellationToken) =>
        (await unitOfWork.ExecuteInTransactionAsync(token => ReserveCoreAsync(sequence, owner, lease, token), CommitPolicy.OnSuccess, cancellationToken)).Value;

    public async Task<ArcaVoucherWorkResponse?> AssignNumberAsync(ArcaVoucherWorkResponse work, long lastAuthorized, CancellationToken cancellationToken) =>
        (await unitOfWork.ExecuteInTransactionAsync(token => AssignNumberCoreAsync(work, lastAuthorized, token), CommitPolicy.OnSuccess, cancellationToken)).Value;

    public async Task<ArcaVoucherReconciliationResponse> ReconcileAsync(ArcaVoucherWorkResponse work, ArcaIssuedVoucher? found, long lastAuthorized,
        DateOnly? lastIssuedOn, CancellationToken cancellationToken) =>
        (await unitOfWork.ExecuteInTransactionAsync(token => ReconcileCoreAsync(work, found, lastAuthorized, lastIssuedOn, token), CommitPolicy.OnSuccess,
            cancellationToken)).Value;

    public async Task<bool> CompleteAsync(ArcaVoucherWorkResponse work, ArcaAuthorization authorization, CancellationToken cancellationToken) =>
        (await unitOfWork.ExecuteInTransactionAsync(token => ChangeCoreAsync(work, (voucher, sequence, nowUtc) => Complete(voucher, sequence, authorization, nowUtc), token),
            CommitPolicy.OnSuccess, cancellationToken)).Value;

    public async Task<bool> PostponeAsync(ArcaVoucherWorkResponse work, string failureCode, CancellationToken cancellationToken) =>
        (await unitOfWork.ExecuteInTransactionAsync(token => ChangeCoreAsync(work, (voucher, _, nowUtc) => Wait(voucher, failureCode, nowUtc), token),
            CommitPolicy.OnSuccess, cancellationToken)).Value;

    // H2: the PDF of a voucher fixed by a version this one does not know waits for the one that knows it.
    public async Task<ArcaFiscalPdfWorkResponse?> FindPdfAsync(Guid voucherId, CancellationToken cancellationToken) =>
        await vouchers.GetVoucherAsync(voucherId, cancellationToken) is { State: ArcaVoucherState.Authorized, PdfStorageKey: null } voucher
            && ArcaVoucherRequestPolicy.Read(voucher.PayloadJson) is { } payload
            ? new ArcaFiscalPdfWorkResponse(voucher.Id, ArcaFiscalDocumentPolicy.StorageKey(voucher.Id), ArcaFiscalDocumentPolicy.Build(voucher, payload))
            : null;

    public async Task<bool> AttachPdfAsync(Guid voucherId, string storageKey, string sha256, long size, CancellationToken cancellationToken) =>
        (await unitOfWork.ExecuteInTransactionAsync(token => PdfCoreAsync(voucherId, voucher =>
        {
            voucher.AttachPdf(storageKey, sha256, size);
            vouchers.AddActionNotice(voucher.RequestKey);
        }, token), CommitPolicy.OnSuccess, cancellationToken)).Value;

    public async Task<bool> PostponePdfAsync(Guid voucherId, string failureCode, CancellationToken cancellationToken) =>
        (await unitOfWork.ExecuteInTransactionAsync(token => PdfCoreAsync(voucherId,
            voucher => voucher.PostponePdf(failureCode, timeProvider.GetUtcNow().UtcDateTime), token), CommitPolicy.OnSuccess, cancellationToken)).Value;

    private async Task<Result<bool>> PdfCoreAsync(Guid voucherId, Action<ArcaVoucher> change, CancellationToken cancellationToken)
    {
        await connections.LockConnectionAsync(cancellationToken);
        if (await vouchers.GetVoucherAsync(voucherId, cancellationToken) is not { State: ArcaVoucherState.Authorized, PdfStorageKey: null } voucher) return false;
        change(voucher);
        return true;
    }

    private async Task<Result<ArcaVoucherWorkResponse?>> ReserveCoreAsync(ArcaVoucherSequenceRow key, Guid owner, TimeSpan lease, CancellationToken cancellationToken)
    {
        await connections.LockConnectionAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var sequence = await vouchers.GetSequenceAsync(key, cancellationToken);
        if (sequence is null)
        {
            sequence = ArcaVoucherSequence.Create(key.Environment, key.Cuit, key.PointOfSale, key.VoucherType);
            vouchers.Add(sequence);
        }

        if (sequence.TryReserve(owner, nowUtc, lease) is not { } fence) return Result.Success<ArcaVoucherWorkResponse?>(null);
        var voucher = await vouchers.GetNextAsync(sequence, cancellationToken);
        // Un comprobante «enviando» con la secuencia libre quedó de un host que se cayó: se reconcilia.
        if (voucher is null || voucher.State == ArcaVoucherState.NeedsReview || (voucher.State != ArcaVoucherState.Sending && !voucher.IsDue(nowUtc)))
            return Nothing(sequence, owner, fence);

        // H2: fixed by a version this one does not know: it waits for the one that knows it, without being built again.
        if (ArcaVoucherRequestPolicy.Read(voucher.PayloadJson) is not { } payload)
        {
            Wait(voucher, ArcaInvoicingErrors.VersionUnknown.Code, nowUtc);
            return Nothing(sequence, owner, fence);
        }

        var certificate = await connectionReader.FindSigningCertificateAsync(ArcaCertificateRole.Active, cancellationToken);
        if (certificate is null || certificate.Environment != voucher.Environment || certificate.Cuit != voucher.Cuit)
        {
            Wait(voucher, ArcaConnectionErrors.NotConnected.Code, nowUtc);
            return Nothing(sequence, owner, fence);
        }

        // B4: with the certificate expired it waits for the connection, without calling ARCA.
        if (certificate.NotAfterUtc <= nowUtc)
        {
            Wait(voucher, ArcaConnectionErrors.CertificateExpired.Code, nowUtc);
            return Nothing(sequence, owner, fence);
        }

        if (voucher.Number is null && !ArcaIssueDateWindow.Admits(voucher.Concept, voucher.RequestedOn, ArcaIssueDateWindow.Today(nowUtc)))
        {
            voucher.RequireReview(ArcaVoucherReviewReason.DateOutOfRange, nowUtc);
            vouchers.AddActionNotice(voucher.RequestKey);
            return Nothing(sequence, owner, fence);
        }

        var request = ArcaVoucherRequestPolicy.Build(voucher, payload, voucher.Number ?? 0);
        return Result.Success<ArcaVoucherWorkResponse?>(new ArcaVoucherWorkResponse(voucher.Id, owner, fence, key,
            certificate.ToRef(new HashSet<string>(StringComparer.Ordinal) { Wsfe }), request, voucher.Number is not null, voucher.RequestKey));
    }

    private async Task<Result<ArcaVoucherWorkResponse?>> AssignNumberCoreAsync(ArcaVoucherWorkResponse work, long lastAuthorized, CancellationToken cancellationToken)
    {
        if (await OwnedAsync(work, cancellationToken) is not (var voucher, var sequence, var nowUtc)) return Result.Success<ArcaVoucherWorkResponse?>(null);
        // Una persona la canceló mientras tanto: no toma número.
        if (voucher.State != ArcaVoucherState.Queued || voucher.Number is not null)
        {
            sequence.Release(work.Owner, work.Fence);
            return Result.Success<ArcaVoucherWorkResponse?>(null);
        }

        // H3: ARCA has vouchers the base does not know (a restore, or another system on the point of sale): a person decides,
        // unless the base knows no number of the sequence or a person already went on from this same last one.
        if (await vouchers.FindLastNumberAsync(work.Sequence, cancellationToken) is { } known && lastAuthorized > known
            && voucher.ReviewedLastAuthorized != lastAuthorized)
        {
            voucher.RequireReview(ArcaVoucherReviewReason.ArcaAhead, nowUtc, lastAuthorized);
            vouchers.AddActionNotice(voucher.RequestKey);
            sequence.Release(work.Owner, work.Fence);
            return Result.Success<ArcaVoucherWorkResponse?>(null);
        }

        var request = work.Request with { Number = lastAuthorized + 1 };
        voucher.AssignNumber(request.Number, ArcaVoucherRequestPolicy.Fingerprint(request), sequence.LeaseUntilUtc ?? nowUtc);
        sequence.Hold(voucher.Id);
        return Result.Success<ArcaVoucherWorkResponse?>(work with { Request = request, HasNumber = true });
    }

    private async Task<Result<ArcaVoucherReconciliationResponse>> ReconcileCoreAsync(ArcaVoucherWorkResponse work, ArcaIssuedVoucher? found, long lastAuthorized,
        DateOnly? lastIssuedOn, CancellationToken cancellationToken)
    {
        if (await OwnedAsync(work, cancellationToken) is not (var voucher, var sequence, var nowUtc)) return new ArcaVoucherReconciliationResponse(null);
        var today = ArcaIssueDateWindow.Today(nowUtc);
        var releasedSequence = false;
        switch (ArcaReconciliationPolicy.Decide(work.Request, found, lastAuthorized, lastIssuedOn, today))
        {
            case ArcaReconciliation.NotIssued when ArcaVoucherRequestPolicy.Fingerprint(work.Request) != voucher.DataHash:
                // H2: what would go out again is not what was saved with the number; a person decides, with the number held.
                voucher.RequireReview(ArcaVoucherReviewReason.DataChanged, nowUtc, lastAuthorized);
                vouchers.AddActionNotice(voucher.RequestKey);
                break;
            case ArcaReconciliation.NotIssued:
                voucher.Resend(sequence.LeaseUntilUtc ?? nowUtc);
                return new ArcaVoucherReconciliationResponse(work);
            case ArcaReconciliation.DateRefused:
                // ADR 0031: a revisión sin el número, que queda libre para el siguiente; el motivo dice si salió de la ventana.
                voucher.RequireReview(ArcaIssueDateWindow.Admits(voucher.Concept, voucher.RequestedOn, today)
                    ? ArcaVoucherReviewReason.DateBeforeLastVoucher : ArcaVoucherReviewReason.DateOutOfRange, nowUtc);
                sequence.ReleasePending(voucher.Id);
                releasedSequence = true;
                vouchers.AddActionNotice(voucher.RequestKey);
                break;
            case ArcaReconciliation.Issued when found!.AuthorizationDueOn is { } due:
                voucher.Authorize(found.AuthorizationCode!, due, null, nowUtc);
                sequence.ReleasePending(voucher.Id);
                releasedSequence = true;
                break;
            case ArcaReconciliation.Issued:
                voucher.MarkUncertain(ArcaInvoicingErrors.AnswerIncomplete.Code, nowUtc);
                break;
            case ArcaReconciliation.Taken:
                // H3: what the review saw: ARCA has at least this number (the last one is only asked when it does not have it).
                voucher.RequireReview(ArcaVoucherReviewReason.NumberTaken, nowUtc, Math.Max(lastAuthorized, work.Request.Number));
                vouchers.AddActionNotice(voucher.RequestKey);
                break;
            default:
                voucher.RequireReview(ArcaVoucherReviewReason.NumberMissing, nowUtc, lastAuthorized);
                vouchers.AddActionNotice(voucher.RequestKey);
                break;
        }

        sequence.Release(work.Owner, work.Fence);
        return new ArcaVoucherReconciliationResponse(null, releasedSequence);
    }

    private async Task<Result<bool>> ChangeCoreAsync(ArcaVoucherWorkResponse work, Action<ArcaVoucher, ArcaVoucherSequence, DateTime> change,
        CancellationToken cancellationToken)
    {
        if (await OwnedAsync(work, cancellationToken) is not (var voucher, var sequence, var nowUtc)) return false;
        change(voucher, sequence, nowUtc);
        sequence.Release(work.Owner, work.Fence);
        return true;
    }

    private void Complete(ArcaVoucher voucher, ArcaVoucherSequence sequence, ArcaAuthorization authorization, DateTime nowUtc)
    {
        var messages = ArcaVoucherRowPolicy.Messages(authorization);
        switch (authorization)
        {
            case { Result: ArcaAuthorizationResult.Approved, Cae: { } cae, CaeDueOn: { } due }:
                voucher.Authorize(cae, due, messages, nowUtc);
                sequence.ReleasePending(voucher.Id);
                break;
            case { Result: ArcaAuthorizationResult.Rejected }:
                voucher.Reject(ArcaVoucherRowPolicy.FailureCode(authorization, ArcaInvoicingErrors.RejectedWithoutReason.Code), messages, nowUtc);
                sequence.ReleasePending(voucher.Id);
                vouchers.AddActionNotice(voucher.RequestKey);
                break;
            default:
                voucher.MarkUncertain(ArcaVoucherRowPolicy.FailureCode(authorization, ArcaInvoicingErrors.AnswerUnclear.Code), nowUtc);
                break;
        }
    }

    /// <summary>
    /// Con número, no se sabe si ARCA lo usó: queda incierto. Sin número, sólo espera. Si una persona lo canceló mientras la cola
    /// esperaba a ARCA, ya no espera nada: el paso sólo suelta la reserva (H16).
    /// </summary>
    private static void Wait(ArcaVoucher voucher, string failureCode, DateTime nowUtc)
    {
        if (voucher.State is not (ArcaVoucherState.Queued or ArcaVoucherState.Uncertain or ArcaVoucherState.Sending)) return;
        if (voucher.Number is not null) voucher.MarkUncertain(failureCode, nowUtc);
        else voucher.Postpone(failureCode, nowUtc);
    }

    private static Result<ArcaVoucherWorkResponse?> Nothing(ArcaVoucherSequence sequence, Guid owner, long fence)
    {
        sequence.Release(owner, fence);
        return Result.Success<ArcaVoucherWorkResponse?>(null);
    }

    private async Task<(ArcaVoucher Voucher, ArcaVoucherSequence Sequence, DateTime NowUtc)?> OwnedAsync(ArcaVoucherWorkResponse work, CancellationToken cancellationToken)
    {
        await connections.LockConnectionAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (await vouchers.GetSequenceAsync(work.Sequence, cancellationToken) is not { } sequence || !sequence.Owns(work.Owner, work.Fence, nowUtc)) return null;
        return await vouchers.GetVoucherAsync(work.VoucherId, cancellationToken) is { } voucher ? (voucher, sequence, nowUtc) : null;
    }
}
