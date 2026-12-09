namespace ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;

/// <summary>
/// Resultado de reconciliar un comprobante con número asignado: el trabajo listo para volver a pedir a ARCA si no se emitió, o si
/// la reconciliación cerró/destrabó el pendiente de la secuencia (<c>ReleasedSequence</c>) para que la ronda siga con el próximo.
/// </summary>
public sealed record ArcaVoucherReconciliationResponse(ArcaVoucherWorkResponse? ToSend, bool ReleasedSequence = false);
