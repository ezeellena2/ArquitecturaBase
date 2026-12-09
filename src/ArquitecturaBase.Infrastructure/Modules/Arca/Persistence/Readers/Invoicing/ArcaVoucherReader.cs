using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Domain.Modules.Arca.Invoicing;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Persistence.Readers.Invoicing;

internal sealed class ArcaVoucherReader(ApplicationDbContext dbContext) : IArcaVoucherReader
{
    public async Task<ArcaVoucherWorkloadCounts> CountWorkloadAsync(CancellationToken cancellationToken)
    {
        var vouchers = dbContext.Set<ArcaVoucher>().AsNoTracking();
        var pending = vouchers.Where(voucher => voucher.State == ArcaVoucherState.Queued || voucher.State == ArcaVoucherState.Sending
            || voucher.State == ArcaVoucherState.Uncertain);
        return new ArcaVoucherWorkloadCounts(await pending.CountAsync(cancellationToken),
            await vouchers.CountAsync(voucher => voucher.State == ArcaVoucherState.NeedsReview, cancellationToken),
            await pending.MinAsync(voucher => (DateTime?)voucher.CreatedAtUtc, cancellationToken));
    }

    public async Task<IReadOnlyList<ArcaVoucherSequenceRow>> ListDueSequencesAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken)
    {
        var sequences = dbContext.Set<ArcaVoucherSequence>().AsNoTracking();
        var vouchers = dbContext.Set<ArcaVoucher>().AsNoTracking();

        var due = await vouchers
            .Where(x => (x.State == ArcaVoucherState.Queued || x.State == ArcaVoucherState.Uncertain || x.State == ArcaVoucherState.Sending)
                && x.NextAttemptAtUtc <= nowUtc
                && !sequences.Any(s => s.Environment == x.Environment && s.Cuit == x.Cuit && s.PointOfSale == x.PointOfSale && s.VoucherType == x.VoucherType
                    && ((s.LeaseUntilUtc != null && s.LeaseUntilUtc > nowUtc)
                        || (s.PendingVoucherId != null && vouchers.Any(p => p.Id == s.PendingVoucherId && p.State == ArcaVoucherState.NeedsReview)))))
            .GroupBy(x => new { x.Environment, x.Cuit, x.PointOfSale, x.VoucherType })
            .Select(group => new { group.Key.Environment, group.Key.Cuit, group.Key.PointOfSale, group.Key.VoucherType, Oldest = group.Min(x => x.NextAttemptAtUtc) })
            .OrderBy(x => x.Oldest)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return [.. due.Select(x => new ArcaVoucherSequenceRow(x.Environment, x.Cuit, x.PointOfSale, x.VoucherType))];
    }

    public async Task<IReadOnlyList<Guid>> ListDuePdfsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
        await dbContext.Set<ArcaVoucher>().AsNoTracking()
            .Where(x => x.State == ArcaVoucherState.Authorized && x.PdfStorageKey == null && x.NextAttemptAtUtc <= nowUtc)
            .OrderBy(x => x.NextAttemptAtUtc)
            .Select(x => x.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ArcaVoucherRow>> ListByRequestsAsync(IReadOnlyCollection<Guid> requestKeys, CancellationToken cancellationToken) =>
        await dbContext.Set<ArcaVoucher>().AsNoTracking()
            .Where(x => requestKeys.Contains(x.RequestKey))
            .Select(x => new ArcaVoucherRow(x.Id, x.RequestKey, x.State, x.ReviewReason, x.Class, x.Kind, x.VoucherType, x.PointOfSale, x.Number, x.Cae,
                x.CaeDueOn, x.IssuedOn, x.RequestedOn, x.Total, x.FailureCode, x.WaitedForArca, x.NextAttemptAtUtc, x.Revision, x.PdfStorageKey,
                x.PdfSha256, x.PdfSize, x.PayloadJson, x.MessagesJson, x.Failures))
            .ToListAsync(cancellationToken);

    public async Task<DateTime?> FindNextDueAtAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        var sequences = dbContext.Set<ArcaVoucherSequence>().AsNoTracking();
        var vouchers = dbContext.Set<ArcaVoucher>().AsNoTracking();

        var dueVoucher = await vouchers
            .Where(v => (v.State == ArcaVoucherState.Queued || v.State == ArcaVoucherState.Sending || v.State == ArcaVoucherState.Uncertain)
                && !sequences.Any(s => s.Environment == v.Environment && s.Cuit == v.Cuit && s.PointOfSale == v.PointOfSale && s.VoucherType == v.VoucherType
                    && ((s.LeaseUntilUtc != null && s.LeaseUntilUtc > nowUtc)
                        || (s.PendingVoucherId != null && vouchers.Any(p => p.Id == s.PendingVoucherId && p.State == ArcaVoucherState.NeedsReview)))))
            .MinAsync(v => (DateTime?)v.NextAttemptAtUtc, cancellationToken);

        var dueLease = await sequences
            .Where(s => s.LeaseUntilUtc != null && s.LeaseUntilUtc > nowUtc
                && vouchers.Any(v => v.Environment == s.Environment && v.Cuit == s.Cuit && v.PointOfSale == s.PointOfSale && v.VoucherType == s.VoucherType
                    && (v.State == ArcaVoucherState.Queued || v.State == ArcaVoucherState.Sending || v.State == ArcaVoucherState.Uncertain)))
            .MinAsync(s => s.LeaseUntilUtc, cancellationToken);

        var duePdf = await vouchers
            .Where(v => v.State == ArcaVoucherState.Authorized && v.PdfStorageKey == null)
            .MinAsync(v => (DateTime?)v.NextAttemptAtUtc, cancellationToken);

        return Earliest(Earliest(dueVoucher, dueLease), duePdf);
    }

    private static DateTime? Earliest(DateTime? first, DateTime? second) =>
        first is null ? second : second is null || first <= second ? first : second;
}
