using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Domain.Modules.Arca.Invoicing;

namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Invoicing;

/// <summary>La cola de emisión y sus secuencias (ADR 0028). Quien escribe toma antes el lock de la conexión.</summary>
public interface IArcaVoucherRepository
{
    Task<ArcaVoucher?> GetVoucherAsync(Guid id, CancellationToken cancellationToken);

    Task<ArcaVoucher?> GetVoucherByRequestAsync(Guid requestKey, CancellationToken cancellationToken);

    Task<ArcaVoucherSequence?> GetSequenceAsync(ArcaVoucherSequenceRow key, CancellationToken cancellationToken);

    /// <summary>
    /// El comprobante que le toca a la secuencia: su pendiente si tiene uno; si no, el más viejo en cola o incierto. Puede no
    /// estar vencido todavía: la secuencia avanza en orden y espera.
    /// </summary>
    Task<ArcaVoucher?> GetNextAsync(ArcaVoucherSequence sequence, CancellationToken cancellationToken);

    /// <summary>Si la factura ya tiene una nota de crédito que no se rechazó ni se canceló.</summary>
    Task<bool> ExistsCreditNoteAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>
    /// La fecha del último comprobante autorizado que la base conoce de la secuencia, o null si no conoce ninguno. ARCA no acepta
    /// una anterior (ADR 0031); un comprobante que emitió otro sistema no está acá.
    /// </summary>
    Task<DateOnly?> FindLastIssuedOnAsync(ArcaVoucherSequenceRow sequence, CancellationToken cancellationToken);

    /// <summary>
    /// El último número que la base conoce de la secuencia, de sus comprobantes con número (autorizados o pendientes), o null si
    /// no conoce ninguno. Si ARCA tiene uno mayor, hay comprobantes que la base no conoce (H3).
    /// </summary>
    Task<long?> FindLastNumberAsync(ArcaVoucherSequenceRow sequence, CancellationToken cancellationToken);

    void Add(ArcaVoucher voucher);

    void Add(ArcaVoucherSequence sequence);

    void AddPendingNotice();

    void AddActionNotice(Guid requestKey);
}
