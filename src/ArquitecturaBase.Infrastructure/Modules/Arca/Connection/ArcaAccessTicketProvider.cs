using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Security;
using ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Soap;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Connection;

/// <summary>
/// Coordina el ticket compartido como el coordinador del asistente de IA: cada paso guardado corre en un scope propio,
/// con su DbContext y su transacción, y el pedido al WSAA va entre uno y otro, sin transacción (ADR 0023). Quien no
/// consigue la reserva espera de a medio segundo, como mucho lo que dura una reserva, y vuelve a mirar. En modo
/// delegación, un ticket que no incluye a la empresa no se entrega: si el guardado no la incluye, se renueva una vez,
/// porque pudo pedirse antes de que llegara la delegación (ADR 0027).
/// </summary>
internal sealed partial class ArcaAccessTicketProvider(IServiceScopeFactory scopes, ArcaAuthClient auth, IArcaCredentialService credentials,
    IArcaAccessTicketCache cache, IOptions<ArcaOptions> options, TimeProvider timeProvider, ILogger<ArcaAccessTicketProvider> logger)
    : IArcaAccessTicketProvider
{
    private static readonly TimeSpan BusyPoll = TimeSpan.FromMilliseconds(500);

    public async Task<ArcaTicketOutcome> GetAsync(ArcaCertificateRef certificate, ArcaServiceCode service, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var owner = Guid.NewGuid();
        var deadline = timeProvider.GetUtcNow() + settings.TicketLease;
        var required = certificate.RequiredRelation(service);
        DateTime? stale = null;
        if (await cache.FindAsync(certificate.Id, service, cancellationToken) is { } ticket)
        {
            var stored = ArcaAccessTicket.ReadLease(ticket.ExpiresAtUtc, ticket.BlockedUntilUtc, timeProvider.GetUtcNow().UtcDateTime,
                settings.TicketMargin);
            if (stored == ArcaTicketLease.Blocked) return new ArcaTicketOutcome.Blocked(ticket.BlockedUntilUtc!.Value);
            if (stored == ArcaTicketLease.AlreadyValid
                && Stored(certificate, service, ticket.ProtectedCredentials, ticket.ExpiresAtUtc) is ArcaTicketOutcome.Ready ready
                && Represents(ready, required, service)) return ready;
        }

        while (true)
        {
            var lease = await InScopeAsync(store =>
                store.LeaseAsync(certificate.Id, service, owner, settings.TicketMargin, settings.TicketLease, stale, cancellationToken));
            if (lease.Lease == ArcaTicketLease.AlreadyValid)
            {
                var stored = Stored(certificate, service, lease.ProtectedCredentials, lease.ExpiresAtUtc);
                if (stored is not ArcaTicketOutcome.Ready ready || Represents(ready, required, service)) return stored;
                if (stale is not null) return new ArcaTicketOutcome.NotDelegated();
                stale = ready.ExpiresAtUtc;
                continue;
            }

            if (lease.Lease == ArcaTicketLease.Blocked) return new ArcaTicketOutcome.Blocked(lease.BlockedUntilUtc!.Value);
            if (lease.Lease == ArcaTicketLease.Busy)
            {
                if (timeProvider.GetUtcNow() >= deadline) return new ArcaTicketOutcome.Unavailable();
                await Task.Delay(BusyPoll, timeProvider, cancellationToken);
                continue;
            }

            var settled = false;
            try
            {
                // H8: the request to the WSAA keeps its own deadline (Arca:RequestTimeout), not the caller's nor the shutdown's:
                // cutting it would lose a ticket ARCA may have issued. Saving is not cancelled either.
                var outcome = await auth.LoginAsync(certificate, service, CancellationToken.None);
                await InScopeAsync(store => outcome switch
                {
                    ArcaTicketOutcome.Ready ready => store.StoreAsync(certificate.Id, service, owner,
                        credentials.ProtectTicket(certificate.ConnectionId, certificate.Id, service, ready.Token, ready.Sign), ready.ExpiresAtUtc,
                        CancellationToken.None),
                    ArcaTicketOutcome.Blocked blocked => store.BlockAsync(certificate.Id, service, owner, blocked.UntilUtc, CancellationToken.None),
                    _ => store.ReleaseAsync(certificate.Id, service, owner, CancellationToken.None),
                });
                settled = true;
                if (outcome is ArcaTicketOutcome.Ready fresh) return Represents(fresh, required, service) ? fresh : new ArcaTicketOutcome.NotDelegated();
                // H8: a renewal that did not come keeps handing out the stored ticket while it has not expired.
                return Usable(lease, stale)
                    && Stored(certificate, service, lease.ProtectedCredentials, lease.ExpiresAtUtc) is ArcaTicketOutcome.Ready kept
                    && Represents(kept, required, service)
                    ? kept : outcome;
            }
            finally
            {
                if (!settled) await InScopeAsync(store => store.ReleaseAsync(certificate.Id, service, owner, CancellationToken.None));
            }
        }
    }

    /// <summary>
    /// Si el ticket incluye a la empresa que tiene que representar. Un token que no se puede leer no frena: decide ARCA, que
    /// rechaza igual el servicio de una CUIT que no está en las relaciones.
    /// </summary>
    private bool Represents(ArcaTicketOutcome.Ready ticket, string? required, ArcaServiceCode service)
    {
        if (required is null) return true;
        if (ArcaTicketToken.ReadRelations(ticket.Token) is { } relations) return relations.Contains(required);
        LogUnreadableRelations(service.Value);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The ARCA ticket for {Service} has no readable relations; ARCA decides whether the company delegated it.")]
    private partial void LogUnreadableRelations(string service);

    private bool Usable(ArcaTicketLeaseResponse lease, DateTime? stale) =>
        lease.ProtectedCredentials is not null && lease.ExpiresAtUtc is { } expires && expires > timeProvider.GetUtcNow().UtcDateTime && expires != stale;

    private ArcaTicketOutcome Stored(ArcaCertificateRef certificate, ArcaServiceCode service, string? protectedCredentials, DateTime? expiresAtUtc) =>
        protectedCredentials is { } stored
        && credentials.UnprotectTicket(certificate.ConnectionId, certificate.Id, service, stored) is (var token, var sign)
            ? new ArcaTicketOutcome.Ready(token, sign, expiresAtUtc!.Value)
            : new ArcaTicketOutcome.Unavailable();

    private async Task<T> InScopeAsync<T>(Func<IArcaAccessTicketStore, Task<T>> step)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await step(scope.ServiceProvider.GetRequiredService<IArcaAccessTicketStore>());
    }
}
