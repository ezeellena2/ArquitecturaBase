using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;

internal static class DispatchProbe
{
    // La secuencia distingue alarmas sucesivas, incluso si las dos vencen al minuto.
    internal static async Task<long> WaitForScheduledAsync(
        IServiceProvider services, string queue, TimeSpan timeout, CancellationToken ct, long afterSequence = 0)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            var sequence = await db.Database.SqlQuery<long>($"""
                SELECT COALESCE(MAX(sequence), 0) AS "Value" FROM dispatch.events
                WHERE queue = {queue} AND sequence > {afterSequence} AND attempt = 0
                    AND completed_at IS NULL AND published_at IS NOT NULL AND due_at > statement_timestamp()
                """).SingleAsync(ct);
            if (sequence > afterSequence) return sequence;
            Assert.True(TimeProvider.System.GetElapsedTime(started) < timeout, $"No scheduled delivery confirmed for {queue}.");
            await Task.Delay(50, ct);
        }
    }

    // En una base aislada y sin consumidor, simular que el aviso terminó pero el trabajo de negocio sigue pendiente.
    // Una reentrega del broker encontrará el recibo cerrado. Sólo el arranque puede despertar el trabajo.
    internal static async Task CompleteNoticesBeforeRestartAsync(IServiceProvider services, string queue, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var completed = await db.Database.ExecuteSqlAsync($"""
            UPDATE dispatch.events SET completed_at = statement_timestamp()
            WHERE queue = {queue} AND completed_at IS NULL AND owner_id IS NULL AND attempt = 0
            """, ct);
        Assert.True(completed > 0, $"No pending delivery for {queue} before restart.");
        Assert.False(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM dispatch.events WHERE queue = {queue} AND completed_at IS NULL) AS "Value"
            """).SingleAsync(ct));
    }

    // Una partición puede contener avisos de otros contactos de la colección.
    internal static async Task CompleteContactNoticesBeforeRestartAsync(
        IServiceProvider services, string queuePrefix, Guid contactId, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var completed = await db.Database.ExecuteSqlAsync($"""
            UPDATE dispatch.events SET completed_at = statement_timestamp()
            WHERE starts_with(queue, {queuePrefix}) AND payload ->> 'ContactId' = {contactId.ToString()}
                AND completed_at IS NULL AND owner_id IS NULL AND attempt = 0
            """, ct);
        Assert.True(completed > 0, $"No pending delivery for contact {contactId} in {queuePrefix} before restart.");
        Assert.False(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT FROM dispatch.events
                WHERE starts_with(queue, {queuePrefix}) AND payload ->> 'ContactId' = {contactId.ToString()}
                    AND completed_at IS NULL
            ) AS "Value"
            """).SingleAsync(ct));
    }
}
