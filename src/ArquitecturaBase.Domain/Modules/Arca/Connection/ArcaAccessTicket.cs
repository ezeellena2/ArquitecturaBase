using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.Modules.Arca.Connection;

/// <summary>
/// El ticket de acceso del WSAA para un certificado y un servicio, compartido por todos los hosts. Lo renueva uno solo
/// por vez, con una reserva (dueño y vencimiento) que se confirma con el mismo dueño: el pedido a ARCA va fuera de la
/// transacción (ADR 0023). Si ARCA dice que ya dio un ticket, queda bloqueado hasta que pase su ventana.
/// </summary>
public sealed class ArcaAccessTicket : Entity
{
    private ArcaAccessTicket() { }

    public Guid CertificateId { get; private set; }
    public string ServiceCode { get; private set; } = string.Empty;
    public string? ProtectedCredentials { get; private set; }
    public DateTime? ExpiresAtUtc { get; private set; }
    public Guid? LeaseOwner { get; private set; }
    public DateTime? LeaseUntilUtc { get; private set; }
    public DateTime? BlockedUntilUtc { get; private set; }

    public static ArcaAccessTicket Create(Guid certificateId, ArcaServiceCode service) =>
        new() { CertificateId = certificateId, ServiceCode = service.Value };

    /// <summary>
    /// Toma la reserva para pedir otro ticket. <paramref name="staleExpiresAtUtc"/> es el vencimiento de un ticket vigente que
    /// no sirvió (no incluía a la empresa representada): se renueva sólo si sigue siendo ese, y no uno que otro host ya
    /// renovó.
    /// </summary>
    public ArcaTicketLease TryLease(Guid owner, DateTime nowUtc, TimeSpan margin, TimeSpan leaseDuration, DateTime? staleExpiresAtUtc = null)
    {
        if (ReadLease(ExpiresAtUtc, BlockedUntilUtc, nowUtc, margin, staleExpiresAtUtc) is { } stored) return stored;
        if (LeaseOwner is { } current && current != owner && LeaseUntilUtc > nowUtc) return ArcaTicketLease.Busy;
        LeaseOwner = owner;
        LeaseUntilUtc = nowUtc + leaseDuration;
        return ArcaTicketLease.Acquired;
    }

    /// <summary>Evalúa el ticket guardado sin tomar ni consultar una reserva de renovación.</summary>
    public static ArcaTicketLease? ReadLease(DateTime? expiresAtUtc, DateTime? blockedUntilUtc, DateTime nowUtc, TimeSpan margin,
        DateTime? staleExpiresAtUtc = null)
    {
        var usable = expiresAtUtc > nowUtc && expiresAtUtc != staleExpiresAtUtc;
        if (usable && expiresAtUtc!.Value - nowUtc > margin) return ArcaTicketLease.AlreadyValid;
        // H8: a WSAA block does not prevent delivery of a stored ticket until it expires.
        if (blockedUntilUtc > nowUtc) return usable ? ArcaTicketLease.AlreadyValid : ArcaTicketLease.Blocked;
        return null;
    }

    public bool Store(Guid owner, string protectedCredentials, DateTime expiresAtUtc)
    {
        if (LeaseOwner != owner) return false;
        (ProtectedCredentials, ExpiresAtUtc, BlockedUntilUtc) = (protectedCredentials, expiresAtUtc, null);
        EndLease();
        return true;
    }

    /// <summary>ARCA no da otro ticket hasta <paramref name="untilUtc"/>; el guardado sigue, porque vale hasta que vence (H8).</summary>
    public bool Block(Guid owner, DateTime untilUtc)
    {
        if (LeaseOwner != owner) return false;
        BlockedUntilUtc = untilUtc;
        EndLease();
        return true;
    }

    /// <summary>Suelta la reserva sin guardar nada, por ejemplo si ARCA no respondió.</summary>
    public bool Release(Guid owner)
    {
        if (LeaseOwner != owner) return false;
        EndLease();
        return true;
    }

    public override string ToString() => $"ArcaAccessTicket {{ certificate: {CertificateId}, service: {ServiceCode}, credentials: [REDACTED] }}";

    private void EndLease() => (LeaseOwner, LeaseUntilUtc) = (null, null);
}
